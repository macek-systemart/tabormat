import type { Locator, Page, Route } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { applicationField, nextCampStep } from '../../support/campForm';
import { expect, test } from '../../support/fixtures';
import { waitForMail } from '../../support/mailpit';
import { horizontalOverflow } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { captureDownload, isoDate, toast } from '../../support/ui';

// Pořadatel přes UI: zásady OÚ, průvodce novým táborem
// (fotka, podmínky), úprava, povinné dokumenty, vlastní pole, e-mailové šablony, otevření registrace, plakát, profil.
// Každý test si seeduje vlastního pořadatele (data se mění), nic nesdílí s world.

/** Otevře aplikaci jako pořadatel a přejde na stránku přes postranní menu (SPA navigace, jako uživatel). */
async function openAsOrganizer(page: Page, org: api.OrganizerAccount, path = '/organizer/dashboard') {
  await useSession(page, org);
  await page.goto(path);
  await waitForAppReady(page);
}

/** Z přehledu přes menu „Tábory“ a klik na řádek tábora → detail tábora (SPA). */
async function openCampDetailViaList(page: Page, campName: string) {
  await page.getByRole('navigation', { name: 'Hlavní navigace' }).getByRole('link', { name: 'Tábory' }).click();
  await expect(page).toHaveURL(/\/organizer\/camps$/);
  await waitForAppReady(page);
  await page.locator('tr', { hasText: campName }).first().click();
  await expect(page).toHaveURL(/\/organizer\/camps\/[0-9a-f-]{36}$/);
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: campName })).toBeVisible();
}

/**
 * Projde krok průvodce Tabem od pole `first` až do lišty průvodce a u každého prvku, na který fokus přejde, ověří, že je celý vidět
 * v posuvné oblasti mezi stepperem (telefon, tablet) a lištou. Skrytý ovládací prvek (zaškrtávátko `sr-only`) se měří podle svého popisku.
 * Víceřádkové pole se měří celé, když se do výhledu vejde (mezi stepper a rezervu scroll-padding-bottom nad lištou, wwwroot/js/tabormat.js
 * ho tam posune); vyšší pole jen po první řádek, protože prohlížeč po Tabu odkryje řádek s kurzorem (na začátku textu).
 * Měří se až po doběhnutí posunu (scroll-smooth): uprostřed animace by kontrola prošla náhodou a další Tab by začínal z jiné polohy.
 */
async function expectTabKeepsFieldsVisible(page: Page, first: Locator, where: string) {
  await first.focus();
  let visited = 0;
  let reachedBar = false;
  for (; visited < 60; visited++) {
    reachedBar = await page.evaluate(() => !!document.activeElement?.closest('[data-wizard-actions]'));
    if (reachedBar) break;
    // scroll-smooth: posun po fokusu se rozjíždí postupně, takže se čeká na ustálenou hodnotu.
    await expect
      .poll(
        () =>
          page.evaluate(async () => {
            const scrollerEl = document.querySelector('[data-app-scroll]')!;
            const before = scrollerEl.scrollTop;
            await new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve)));
            if (scrollerEl.scrollTop !== before) return 'posun ještě běží';
            const el = document.activeElement as HTMLInputElement;
            const own = el.getBoundingClientRect();
            const box = own.width <= 1 && el.closest('label') ? el.closest('label')!.getBoundingClientRect() : own;
            const scroller = scrollerEl.getBoundingClientRect();
            const barTop = document.querySelector('[data-wizard-actions]')!.getBoundingClientRect().top;
            const stepper = document.querySelector('[data-wizard-stepper]');
            const top = stepper && stepper.getClientRects().length > 0 ? Math.max(scroller.top, stepper.getBoundingClientRect().bottom) : scroller.top;
            let field = { top: box.top, bottom: box.bottom };
            let part = '';
            if (el instanceof HTMLTextAreaElement) {
              const reserved = parseFloat(getComputedStyle(scrollerEl).scrollPaddingBottom) || 0;
              if (box.height > scroller.bottom - reserved - top) {
                const style = getComputedStyle(el);
                const line = parseFloat(style.lineHeight) || parseFloat(style.fontSize) * 1.5; // „normal“ nemá číslo
                const firstLine = box.top + parseFloat(style.borderTopWidth) + parseFloat(style.paddingTop) + line;
                field = { top: box.top, bottom: Math.min(box.bottom, firstLine) };
                part = ' (první řádek)';
              } else {
                part = ' (celé pole)';
              }
            }
            const hidden = Math.max(0, field.bottom - Math.min(barTop, scroller.bottom)) + Math.max(0, top - field.top);
            const name = el.labels?.[0]?.textContent?.trim() || el.getAttribute('aria-label') || el.outerHTML.slice(0, 60);
            return `${name}${part}: skryto ${Math.floor(hidden)} px`;
          }),
        { message: `${where}: fokusovaný prvek je celý vidět mezi stepperem a lištou` },
      )
      .toMatch(/: skryto 0 px$/);
    await page.keyboard.press('Tab');
  }
  expect(reachedBar, `${where}: Tab z polí kroku došel do lišty`).toBe(true);
  expect(visited, `${where}: Tab prošel pole kroku až k liště`).toBeGreaterThanOrEqual(4);
}

function campTab(page: Page, name: string) {
  return page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: new RegExp(name) });
}

// Nastavení akce mají vlastní řadu záložek pod záložkou „Nastavení“ (UX review W1).
async function openCampSettingsTab(page: Page, name: string) {
  await campTab(page, 'Nastavení').click();
  await page.getByRole('tablist', { name: 'Záložky nastavení' }).getByRole('tab', { name }).click();
}

function registrationSwitch(page: Page) {
  return page.getByRole('switch', { name: 'Registrace' });
}

/** Toggle je sr-only checkbox uvnitř labelu — kliká se na label (jako uživatel). */
async function clickRegistrationToggle(page: Page) {
  await page.locator('label').filter({ has: registrationSwitch(page) }).click();
}

test.describe('zásady ochrany osobních údajů pořadatele', () => {
  test('vlastní text bez šablony, validace minimální délky, uložení nové verze a texty souhlasů', async ({ page, problems, request }) => {
    const org = await api.registerOrganizer(request);
    await openAsOrganizer(page, org);
    await page.getByRole('navigation', { name: 'Hlavní navigace' }).getByRole('link', { name: 'Ochrana údajů' }).click();
    await expect(page).toHaveURL(/\/organizer\/privacy-policy$/);
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: 'Ochrana osobních údajů' })).toBeVisible();

    // Tabormat žádné znění zásad nedodává (rozhodnutí z 2026-12-14): prázdný editor to řekne a žádnou šablonu nenabídne.
    await expect(page.locator('[data-policy-empty-hint]')).toContainText('Aplikace žádné znění zásad nedodává');
    await expect(page.getByRole('button', { name: /šablon/ })).toHaveCount(0);

    const editor = page.getByPlaceholder('Zadejte zásady ochrany osobních údajů...');
    await editor.fill('Krátký text.');
    await editor.press('Tab');
    await expect(page.locator('[data-policy-empty-hint]')).toHaveCount(0);
    await page.getByRole('button', { name: 'Uložit', exact: true }).click();
    await expect(page.getByRole('alert').filter({ hasText: 'Zásady ochrany osobních údajů musí mít alespoň 100 znaků.' })).toBeVisible();

    // Pořadatel vloží vlastní text (tady smyšlený, odstavce na samostatných řádcích); dlouhý odstavec se v náhledu zalomí podle šířky.
    const policy =
      `${api.E2E_LEGAL.privacyPolicy}\n` +
      'Druhý odstavec ukázkového textu je dlouhý, aby se v náhledu zalomil podle šířky obrazovky a nikdy nepřetekl vodorovně ani na úzkém telefonu.';
    await editor.fill(policy);
    await page.getByRole('button', { name: 'Uložit', exact: true }).click();
    await expect(toast(page, 'Zásady ochrany osobních údajů uloženy')).toBeVisible();
    await expect(page.getByText('Verze: 1')).toBeVisible();

    await page.getByRole('button', { name: 'Náhled' }).click();
    await expect(page.getByRole('heading', { name: 'Náhled zásad' })).toBeVisible();
    // Náhled ukáže text, jak ho pořadatel uložil; odstavce zalamuje šířka (i na mobilu bez vodorovného přetečení).
    const preview = page.locator('[data-policy-preview]');
    await expect(preview).toHaveText(policy);
    await expect(preview).toHaveCSS('white-space', 'pre-wrap');
    // Šířka telefonu (projekt mobile-dark flows nespouští): odstavce se zalomí podle ní a nic nepřeteče.
    const viewport = page.viewportSize()!;
    for (const width of [viewport.width, 390]) {
      await page.setViewportSize({ width, height: viewport.height });
      const overflow = await horizontalOverflow(page);
      expect(overflow.scrollWidth, `náhled zásad přetéká na šířce ${width} px (${overflow.offenders.join(', ')})`).toBeLessThanOrEqual(overflow.viewportWidth + 1);
    }
    await page.setViewportSize(viewport);

    const saved = await (await api.call(request, 'GET', `/api/organizers/${org.organizerId}/privacy-policy`, { session: org })).json();
    expect(saved.version).toBe(1);
    expect(saved.content).toBe(policy);

    // Texty souhlasů jsou prázdné, dokud je pořadatel nevloží; uložené dostanou verzi 1.
    const card = page.locator('[data-consent-texts-card]');
    await expect(card.getByRole('heading', { name: 'Texty souhlasů v přihlášce' })).toBeVisible();
    await expect(card.getByLabel('Souhlas se zpracováním osobních údajů')).toHaveValue('');
    await card.getByLabel('Souhlas se zpracováním osobních údajů').fill(api.E2E_LEGAL.dataProcessing);
    await card.getByLabel('Potvrzení zásad ochrany osobních údajů').fill(api.E2E_LEGAL.privacyPolicyConsent);
    await card.getByLabel('Souhlas se samostatným odjezdem dítěte').fill(api.E2E_LEGAL.selfDeparture);
    await card.locator('[data-consent-texts-save]').click();
    await expect(toast(page, 'Texty souhlasů byly uloženy.')).toBeVisible();
    const texts = await (await api.call(request, 'GET', `/api/organizers/${org.organizerId}/consent-texts`, { session: org })).json();
    expect(texts).toMatchObject({ dataProcessingText: api.E2E_LEGAL.dataProcessing, dataProcessingVersion: 1, selfDepartureVersion: 1 });

    const processing = card.getByLabel('Souhlas se zpracováním osobních údajů');
    await processing.fill('');
    await card.getByLabel('Potvrzení zásad ochrany osobních údajů').fill(`${api.E2E_LEGAL.privacyPolicyConsent} Nové znění.`);
    await card.locator('[data-consent-texts-save]').click();
    await expect(card.locator('[data-consent-text="privacy-policy"] [data-consent-text-version]')).toHaveText('Verze 2');
    await expect(processing).toHaveValue(api.E2E_LEGAL.dataProcessing);

    // Žádná výchozí šablona ani na API.
    await api.call(request, 'GET', `/api/organizers/${org.organizerId}/privacy-policy/default-template`, { session: org, expectStatus: 404 });
    problems.assertClean();
  });
});

test.describe('tábory', () => {
  test('veřejná galerie: titulní fotka, výměna náhledu, plakát a odebrání poslední fotky', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const { campId } = await api.createCamp(request, org);
    const edit = `/organizer/camps/${campId}/edit`;
    const detail = `/parent/camps/${campId}`;
    const png = { name: 'les.png', mimeType: 'image/png', buffer: api.tinyPng() };
    const jpg = { name: 'vylet.jpg', mimeType: 'image/jpeg', buffer: api.exifJpeg() };
    const photos = page.locator('[data-gallery-photo]');
    const save = async () => {
      await page.locator('[data-save-any-step]').click();
      await expect(page).toHaveURL(new RegExp(`/organizer/camps/${campId}$`));
      await waitForAppReady(page);
    };
    await openAsOrganizer(page, org, edit);
    await page.locator('#camp-photos').setInputFiles([png, jpg]);
    await expect(photos).toHaveCount(2);
    await photos.last().getByRole('button', { name: 'Nastavit jako titulní' }).click();
    await expect(photos.last().locator('[data-cover]')).toBeFocused();
    await page.locator('#camp-poster').setInputFiles({ name: 'plakat.pdf', mimeType: 'application/pdf', buffer: api.minimalPdf('Akce') });
    await expect(page.locator('[data-custom-poster]')).toContainText('plakat.pdf');
    await save();
    const saved = await (await api.call(request, 'GET', `/api/camps/${campId}`, { session: org })).json();
    expect(saved.media.photos).toHaveLength(2);
    expect(saved.media.photos[1].isCover).toBe(true);
    await page.goto(edit);
    await waitForAppReady(page);
    await expect(photos).toHaveCount(2);
    await page.reload();
    await waitForAppReady(page);
    await expect(photos).toHaveCount(2);
    await expect(photos.last().locator('[data-cover]')).toBeVisible();
    await page.goto(detail);
    await expect(page.locator('[data-gallery] img')).toHaveCount(2);
    await page.getByRole('button', { name: 'Zobrazit PDF' }).click();
    await expect(page.locator('[data-public-poster] iframe')).toHaveAttribute('src', /^data:application\/pdf;base64,/);
    await expect(page.getByRole('link', { name: 'Stáhnout plakát' })).toHaveAttribute('href', /download=true/);
    await page.goto(edit);
    await photos.last().locator('input[type=file]').setInputFiles(png);
    await expect(photos.last().locator('img')).toHaveAttribute('src', /^data:image\/png/);
    await page.locator('#camp-poster').setInputFiles(jpg);
    await expect(page.locator('[data-custom-poster] img')).toBeVisible();
    await save();
    await page.goto(detail);
    await expect(page.locator('[data-public-poster] img')).toBeVisible();
    await expect(page.getByRole('button', { name: 'Zobrazit PDF' })).toHaveCount(0);
    const served = await api.call(request, 'GET', `/api/camps/${campId}/photo`);
    expect(served.headers()['content-type']).toContain('image/png');
    await page.goto(edit);
    await photos.last().getByRole('button', { name: 'Odebrat' }).click();
    await expect(photos.first().locator('[data-cover]')).toBeVisible();
    await expect(photos.first().locator('[data-cover]')).toBeFocused();
    await photos.first().getByRole('button', { name: 'Odebrat' }).click();
    await expect(page.locator('#camp-photos')).toBeFocused();
    await page.getByRole('button', { name: 'Odebrat plakát' }).click();
    await save();
    const camp = await (await api.call(request, 'GET', `/api/camps/${campId}`)).json();
    expect(camp.media.photos).toHaveLength(0);
    expect(camp.photoUrl ?? null).toBeNull();
    expect(camp.media.customPosterUrl ?? null).toBeNull();
    problems.assertClean();
  });

  test('nový tábor průvodcem s fotkou a podmínkami, otevření registrace a plakát v PDF', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const name = api.e2eName('Průvodce tábor');
    const start = new Date(Date.now() + 70 * 864e5);
    const end = new Date(Date.now() + 77 * 864e5);

    await openAsOrganizer(page, org);
    await page.getByRole('navigation', { name: 'Hlavní navigace' }).getByRole('link', { name: 'Tábory' }).click();
    await waitForAppReady(page);
    await page.getByRole('link', { name: /Vytvořit nový tábor/ }).click();
    await expect(page).toHaveURL(/\/organizer\/camps\/create$/);
    await waitForAppReady(page);
    await expect.soft(page.getByRole('heading', { level: 1 }).first(), 'průvodce má nadpis h1').toBeVisible();

    // Základní informace (nejdřív validace prázdného názvu).
    await expect(page.getByRole('heading', { name: 'Základní informace' })).toBeVisible();
    await page.getByRole('button', { name: 'Další' }).click();
    await expect(page.getByText('Název tábora je povinný')).toBeVisible();
    await page.getByLabel(/^Název tábora/).fill(name);
    await page.getByLabel(/^Popis/).fill('Týden v přírodě: hry, táboráky a výlety. Vytvořeno e2e testem.');
    await page.locator('#camp-photos').setInputFiles([
      { name: 'tabor.png', mimeType: 'image/png', buffer: api.tinyPng() },
      { name: 'vylet.jpg', mimeType: 'image/jpeg', buffer: api.exifJpeg() },
    ]);
    await expect(page.locator('[data-gallery-photo] img')).toHaveCount(2);
    await expect(page.getByAltText('tabor.png')).toBeVisible();
    await nextCampStep(page, 'Termíny a logistika');
    await page.getByLabel(/^Datum zahájení/).fill(isoDate(start));
    await page.getByLabel(/^Datum ukončení/).fill(isoDate(end));
    await page.getByLabel(/^Místo konání/).fill('Sázava, Středočeský kraj');
    await nextCampStep(page, 'Publikum a kapacita');
    await page.getByLabel(/^Kapacita/).fill('30');
    await page.getByLabel(/^Kapacita/).press('Tab');
    await page.getByLabel(/^Minimální věk/).fill('6');
    await page.getByLabel(/^Minimální věk/).press('Tab');
    await page.getByLabel(/^Maximální věk/).fill('15');
    await page.getByLabel(/^Maximální věk/).press('Tab');

    // Přihláška ve výchozím nastavení: to, co se ptala verze 1.0.0.
    await nextCampStep(page, 'Přihláška');
    await page.locator('[data-consent-mode="terms"]').getByText('Povinné', { exact: true }).click();
    await page.getByLabel(/^Text podmínek/).fill('Dítě musí mít s sebou kartičku pojišťovny a pevnou obuv.');
    await expect(applicationField(page, 'child.birthNumber').getByRole('radio', { name: 'Povinné', exact: true })).toBeChecked();

    // Cena (B-027: nic nepublikuje). Pořadatel se zásadami splňuje všechny podmínky otevření registrace,
    // takže krok žádný box „Než otevřete registraci“ neukáže.
    await nextCampStep(page, 'Cena');
    await expect(page.locator('[data-before-opening]')).toHaveCount(0);
    await page.getByLabel(/^Cena/).fill('4500');
    await page.getByLabel(/^Cena/).press('Tab');
    await page.getByRole('button', { name: 'Vytvořit tábor', exact: true }).click();

    await expect(page).toHaveURL(/\/organizer\/camps\/[0-9a-f-]{36}$/);
    await expect(toast(page, 'Tábor vytvořen')).toBeVisible();
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name })).toBeVisible();
    const campId = page.url().split('/').pop()!;

    // Uložená data odpovídají průvodci, fotka se nahrála a zobrazuje.
    const camp = await (await api.call(request, 'GET', `/api/camps/${campId}`, { session: org })).json();
    expect(camp).toMatchObject({ name, capacity: 30, price: 4500, location: 'Sázava, Středočeský kraj', minAge: 6, maxAge: 15, termsEnabled: true });
    expect(camp.media.photos).toHaveLength(2);
    const photo = page.getByRole('img', { name });
    await expect(photo).toBeVisible();
    await expect.poll(() => photo.evaluate((img: HTMLImageElement) => img.naturalWidth)).toBeGreaterThan(0);

    // Otevření registrace přepínačem.
    await expect(registrationSwitch(page)).not.toBeChecked();
    await clickRegistrationToggle(page);
    await expect(toast(page, 'Registrace otevřena')).toBeVisible();
    await expect(registrationSwitch(page)).toBeChecked();
    expect((await (await api.call(request, 'GET', `/api/camps/${campId}`, { session: org })).json()).isRegistrationOpen).toBe(true);

    // Plakát v PDF.
    const poster = await captureDownload(page, `/api/camps/${campId}/poster`, () => page.getByRole('button', { name: /Stáhnout plakát/ }).click());
    expect(poster.contentType).toContain('application/pdf');
    expect(poster.body.subarray(0, 5).toString('latin1')).toBe('%PDF-');
    await expect(toast(page, 'Plakát byl stažen.')).toBeVisible();
    problems.assertClean();
  });

  test('úprava tábora: změněné údaje se uloží a promítnou do detailu', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.createCamp(request, org);
    const newName = api.e2eName('Upravený tábor');

    await openAsOrganizer(page, org);
    await openCampDetailViaList(page, camp.name);
    await page.getByRole('link', { name: /Upravit/ }).click();
    await expect(page).toHaveURL(new RegExp(`/organizer/camps/${camp.campId}/edit$`));
    await waitForAppReady(page);
    await expect.soft(page.getByRole('heading', { level: 1 }).first(), 'úprava tábora má nadpis h1').toBeVisible();

    await expect(page.getByLabel(/^Název tábora/)).toHaveValue(camp.name);
    await page.getByLabel(/^Název tábora/).fill(newName);
    await nextCampStep(page, 'Termíny a logistika');
    await expect(page.getByLabel(/^Místo konání/)).toHaveValue('Sázava, Středočeský kraj');
    await page.getByLabel(/^Místo konání/).fill('Lipno nad Vltavou');
    await nextCampStep(page, 'Publikum a kapacita');
    await expect(page.getByLabel(/^Kapacita/)).toHaveValue('1000');
    await nextCampStep(page, 'Přihláška');
    await nextCampStep(page, 'Cena');
    await page.getByLabel(/^Cena/).fill('5200');
    await page.getByLabel(/^Cena/).press('Tab');
    await page.getByRole('button', { name: 'Uložit změny', exact: true }).click();

    await expect(page).toHaveURL(new RegExp(`/organizer/camps/${camp.campId}$`));
    await expect(toast(page, 'Tábor aktualizován')).toBeVisible();
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: newName })).toBeVisible();
    await expect(page.getByText('Lipno nad Vltavou').first()).toBeVisible();
    const saved = await (await api.call(request, 'GET', `/api/camps/${camp.campId}`, { session: org })).json();
    expect(saved).toMatchObject({ name: newName, location: 'Lipno nad Vltavou', price: 5200 });
    problems.assertClean();
  });

  // Lišta průvodce (Zpět / Další / Uložit změny) je přilepená ke spodnímu okraji posuvné oblasti, na telefonu a tabletu je nahoře
  // přilepený i stepper kroků. Pole, na které pořadatel přejde Tabem, pod nimi nesmí zůstat schované (WCAG 2.2 2.4.11), ani když
  // chybový souhrn lištu zvětší; axe ani matice obrazovek (fotí výchozí stav) to nepoznají.
  test('úprava tábora: Tab nenechá pole schované pod lištou průvodce ani pod stepperem', async ({ page, problems, request }) => {
    test.slow(); // tři šířky obrazovky, v každé tři kroky formuláře a krok s chybou
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.createCamp(request, org);
    await useSession(page, org);
    for (const viewport of [
      { width: 1440, height: 900 },
      { width: 700, height: 900 },
      { width: 390, height: 844 },
    ]) {
      const size = `${viewport.width}×${viewport.height}`;
      await page.setViewportSize(viewport);
      await page.goto(`/organizer/camps/${camp.campId}/edit`);
      await waitForAppReady(page);
      await expect(page.getByLabel(/^Název tábora/)).toHaveValue(camp.name);

      await expectTabKeepsFieldsVisible(page, page.getByLabel(/^Název tábora/), `Základní informace ${size}`);

      await page.getByRole('button', { name: 'Další' }).click();
      await expect(page.getByRole('heading', { level: 1, name: 'Termíny a logistika' })).toBeVisible();
      await expectTabKeepsFieldsVisible(page, page.getByLabel(/^Datum zahájení/), `Termíny a logistika ${size}`);

      // Odmítnutý krok: lišta ukáže, kolik polí opravit, a je vyšší.
      await page.getByLabel(/^Místo konání/).fill('');
      await page.getByRole('button', { name: 'Další' }).click();
      await expect(page.locator('[data-wizard-invalid-summary]')).toBeVisible();
      await expectTabKeepsFieldsVisible(page, page.getByLabel(/^Datum zahájení/), `Termíny a logistika s chybou ${size}`);

      // Krok Přihláška: volby polí jsou sr-only přepínače, fokus je na popisku vybrané volby.
      await page.getByLabel(/^Místo konání/).fill('Sázava');
      await nextCampStep(page, 'Publikum a kapacita');
      await nextCampStep(page, 'Přihláška');
      // Podmínky zapnuté: krok má i jejich text, takže je delší než obrazovka.
      await page.locator('[data-consent-mode="terms"]').getByText('Povinné', { exact: true }).click();
      await expect(page.getByLabel(/^Text podmínek/)).toBeVisible();
      // Pořadatel si pole podmínek roztáhl (resize: vertical) na 560 px: do výhledu se vejde ve všech třech šířkách, ale prohlížeč by po Tabu
      // odkryl jen řádek s kurzorem a spodek pole nechal pod lištou (o 126–289 px); celé ho ukáže až wwwroot/js/tabormat.js.
      await page.getByLabel(/^Text podmínek/).evaluate((el) => {
        (el as HTMLTextAreaElement).style.height = '560px';
      });
      await expectTabKeepsFieldsVisible(page, applicationField(page, 'child.dateOfBirth').getByRole('radio', { checked: true }), `Přihláška ${size}`);
    }
    problems.assertClean();
  });

  // B-014: „Otevřít registraci od / do“ v kroku Termíny (český čas); minulé otevření průvodce odmítne u pole, platný plán
  // se uloží a hlavička detailu ho ukáže.
  test('úprava tábora: plán registrace v českém čase se uloží a ukáže v hlavičce detailu', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.createCamp(request, org);
    const pragueDay = (days: number) =>
      new Intl.DateTimeFormat('sv-SE', { timeZone: 'Europe/Prague', year: 'numeric', month: '2-digit', day: '2-digit' }).format(
        new Date(Date.now() + days * 864e5),
      );
    const czech = (isoDay: string) => isoDay.split('-').reverse().join('.');
    const opens = pragueDay(2);
    const closes = pragueDay(30);

    await openAsOrganizer(page, org, `/organizer/camps/${camp.campId}/edit`);
    await expect(page.getByLabel(/^Název tábora/)).toHaveValue(camp.name);
    await page.getByRole('button', { name: 'Další' }).click();
    await expect(page.getByRole('heading', { level: 3, name: 'Plán registrace' })).toBeVisible();

    // Otevření v minulosti: chyba u pole, krok zůstane.
    await page.getByLabel(/^Otevřít registraci od/).fill(`${pragueDay(-1)}T08:00`);
    await page.getByRole('button', { name: 'Další' }).click();
    await expect(page.getByText('Otevření registrace nesmí být v minulosti.')).toBeVisible();
    await expect(page.getByRole('heading', { level: 1, name: 'Termíny a logistika' })).toBeVisible();

    await page.getByLabel(/^Otevřít registraci od/).fill(`${opens}T08:00`);
    await page.getByLabel(/^Otevřít registraci do/).fill(`${closes}T20:00`);
    await page.getByRole('button', { name: 'Další' }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Publikum a kapacita' })).toBeVisible();
    await nextCampStep(page, 'Přihláška');
    await nextCampStep(page, 'Cena');
    await page.getByRole('button', { name: 'Uložit změny', exact: true }).click();

    await expect(page).toHaveURL(new RegExp(`/organizer/camps/${camp.campId}$`));
    await expect(toast(page, 'Tábor aktualizován')).toBeVisible();
    await waitForAppReady(page);
    await expect(page.locator('[data-registration-schedule-text]')).toHaveText(
      `Plán registrace: od ${czech(opens)} 08:00 do ${czech(closes)} 20:00`,
    );
    const saved = await (await api.call(request, 'GET', `/api/camps/${camp.campId}`, { session: org })).json();
    // API ukládá UTC; v pražském čase je to přesně zadaný čas (převod nezávislý na časovém pásmu prohlížeče).
    const inPrague = (iso: string) =>
      new Intl.DateTimeFormat('sv-SE', {
        timeZone: 'Europe/Prague',
        year: 'numeric',
        month: '2-digit',
        day: '2-digit',
        hour: '2-digit',
        minute: '2-digit',
        hour12: false,
      }).format(new Date(iso));
    expect(inPrague(saved.registrationOpenFrom)).toBe(`${opens} 08:00`);
    expect(inPrague(saved.registrationOpenTo)).toBe(`${closes} 20:00`);

    // Úprava beze změny plánu ho pošle zpět beze změny a uloží se.
    await page.getByRole('link', { name: /Upravit/ }).click();
    await waitForAppReady(page);
    await page.getByRole('button', { name: /^Cena/ }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Cena', exact: true })).toBeVisible();
    await page.getByRole('button', { name: 'Uložit změny', exact: true }).click();
    await expect(page).toHaveURL(new RegExp(`/organizer/camps/${camp.campId}$`));
    await expect(toast(page, 'Tábor aktualizován').last()).toBeVisible();
    const again = await (await api.call(request, 'GET', `/api/camps/${camp.campId}`, { session: org })).json();
    expect(again.registrationOpenFrom).toBe(saved.registrationOpenFrom);
    expect(again.registrationOpenTo).toBe(saved.registrationOpenTo);
    problems.assertClean();
  });

  test('úprava tábora: odmítnutý krok dá fokus prvnímu chybnému poli (klik na krok i „Uložit změny“)', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.createCamp(request, org);
    // Desktop: krok v postranním panelu, mobil: krok ve stepperu (skrytá varianta se nematchuje).
    const priceStep = page.getByRole('button', { name: /^Cena/ });

    await openAsOrganizer(page, org, `/organizer/camps/${camp.campId}/edit`);
    await expect(page.getByLabel(/^Název tábora/)).toHaveValue(camp.name);

    // Klik na pozdější krok při neplatném aktuálním kroku: zůstane na něm a fokus je v chybném poli.
    await page.getByLabel(/^Název tábora/).fill('');
    await priceStep.click();
    await expect(page.getByText('Název tábora je povinný')).toBeVisible();
    await expect(page.getByRole('heading', { level: 1, name: 'Základní informace' })).toBeVisible();
    await expect(page.getByLabel(/^Název tábora/)).toBeFocused();

    // „Uložit změny“ otevře dřívější neplatný krok (Zpět ani skok vpřed z kroku 1 ho nekontrolují) a fokus je v něm.
    await page.getByLabel(/^Název tábora/).fill(camp.name);
    await page.getByRole('button', { name: 'Další' }).click();
    await page.getByLabel(/^Místo konání/).fill('');
    await page.getByRole('button', { name: 'Zpět' }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Základní informace' })).toBeVisible();
    await priceStep.click();
    await expect(page.getByRole('heading', { level: 1, name: 'Cena', exact: true })).toBeVisible();
    await page.getByRole('button', { name: 'Uložit změny', exact: true }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Termíny a logistika' })).toBeVisible();
    await expect(page.getByText('Místo konání je povinné')).toBeVisible();
    await expect(page.getByLabel(/^Místo konání/)).toBeFocused();
    problems.assertClean();
  });

  test('úprava tábora: když se tábor nenačte, je místo prázdného formuláře chyba a „Zkusit znovu“', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.createCamp(request, org);
    // Jen GET samotného tábora (ne /applications, /documents…) vrátí 500, dokud se route neodebere.
    const campUrl = new RegExp(`/api/camps/${camp.campId}(\\?.*)?$`, 'i');
    const failCampGet = (route: Route) =>
      route.request().method() === 'GET' ? route.fulfill({ status: 500, contentType: 'application/json', body: '{}' }) : route.fallback();
    // Chyba serveru je tu záměrně vyvolaná (page.route výše).
    problems.allowStatus(`/api/camps/${camp.campId}`, 500);
    await page.route(campUrl, failCampGet);

    await openAsOrganizer(page, org, `/organizer/camps/${camp.campId}/edit`);
    const error = page.locator('[data-error-state]');
    await expect(error).toContainText('Nepodařilo se načíst tábor.');
    await expect(page.getByLabel(/^Název tábora/)).toHaveCount(0);
    await expect(page.getByRole('button', { name: /Smazat tábor/ })).toHaveCount(0);

    await page.unroute(campUrl, failCampGet);
    await error.getByRole('button', { name: 'Zkusit znovu' }).click();
    await waitForAppReady(page);
    await expect(page.getByLabel(/^Název tábora/)).toHaveValue(camp.name);
    await expect(page.locator('[data-error-state]')).toHaveCount(0);
    problems.assertClean();
  });

  test('povinné dokumenty: přidání, úprava a smazání', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.createCamp(request, org);
    await openAsOrganizer(page, org);
    await openCampDetailViaList(page, camp.name);
    await campTab(page, 'Dokumenty').click();

    const modal = page.locator('[data-document-modal]');
    await page.locator('[data-add-document]').click();
    await expect(modal).toBeVisible();
    await modal.locator('[data-save-document]').click();
    await expect(modal.getByText('Název dokumentu je povinný.')).toBeVisible();
    await modal.getByLabel(/^Název dokumentu/).fill('Posudek o zdravotní způsobilosti');
    await modal.getByLabel(/^Popis/).fill('Potvrzení od praktického lékaře, ne starší 2 let.');
    await modal.locator('[data-doc-type-select]').selectOption('ZdravotniPosudek');
    await modal.locator('[data-save-document]').click();
    await expect(toast(page, 'Dokument byl vytvořen.')).toBeVisible();
    const row = page.locator('[data-documents-table] tr', { hasText: 'Posudek o zdravotní způsobilosti' });
    await expect(row).toBeVisible();
    await expect(row.locator('[data-document-type="ZdravotniPosudek"]')).toBeVisible();

    await row.locator('[data-edit-document]').click();
    await expect(modal.getByLabel(/^Název dokumentu/)).toHaveValue('Posudek o zdravotní způsobilosti');
    await modal.getByLabel(/^Název dokumentu/).fill('Lékařský posudek');
    await modal.locator('[data-save-document]').click();
    await expect(toast(page, 'Dokument byl aktualizován.')).toBeVisible();
    const renamed = page.locator('[data-documents-table] tr', { hasText: 'Lékařský posudek' });
    await expect(renamed).toBeVisible();

    const docs = await (await api.call(request, 'GET', `/api/camps/${camp.campId}/required-documents`, { session: org })).json();
    expect(docs.map((d: { name: string }) => d.name)).toEqual(['Lékařský posudek']);

    await renamed.locator('[data-delete-document]').click();
    const confirm = page.getByRole('dialog', { name: 'Smazat dokument' });
    await expect(confirm).toContainText('Opravdu chcete smazat dokument "Lékařský posudek"?');
    await confirm.getByRole('button', { name: 'Smazat' }).click();
    await expect(toast(page, 'Dokument byl smazán.')).toBeVisible();
    await expect(renamed).toHaveCount(0);
    problems.assertClean();
  });

  test('vlastní pole: výběr s možnostmi, krátký text, smazání', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.createCamp(request, org);
    await openAsOrganizer(page, org);
    await openCampDetailViaList(page, camp.name);
    await openCampSettingsTab(page, 'Vlastní pole');

    const modal = page.locator('[data-field-modal]');
    await page.locator('[data-add-field]').click();
    await modal.locator('[data-field-type-select]').selectOption('Select');
    await modal.getByLabel(/^Název pole/).fill('Velikost trička');
    await modal.getByLabel(/^Nápověda/).fill('Vyberte velikost táborového trička.');
    // Přepínač je sr-only checkbox uvnitř labelu → klik na label.
    await modal.getByText('Povinné pole', { exact: true }).click();
    await expect(modal.locator('[data-required-toggle]')).toBeChecked();
    for (const option of ['S', 'M', 'L']) {
      await modal.locator('[data-add-option]').click();
      await modal.getByPlaceholder('Hodnota...').last().fill(option);
    }
    await modal.locator('[data-save-field]').click();
    await expect(toast(page, 'Pole bylo vytvořeno.')).toBeVisible();
    await expect(page.locator('[data-fields-table] tr', { hasText: 'Velikost trička' }).locator('[data-field-type="Select"]')).toBeVisible();

    await page.locator('[data-add-field]').click();
    await modal.locator('[data-field-type-select]').selectOption('ShortText');
    await modal.getByLabel(/^Název pole/).fill('Umí plavat?');
    await modal.locator('[data-save-field]').click();
    await expect(toast(page, 'Pole bylo vytvořeno.').last()).toBeVisible();
    const shortRow = page.locator('[data-fields-table] tr', { hasText: 'Umí plavat?' });
    await expect(shortRow).toBeVisible();

    const fields = await (await api.call(request, 'GET', `/api/camps/${camp.campId}/custom-fields`, { session: org })).json();
    const select = fields.find((f: api.CustomField) => f.label === 'Velikost trička');
    expect(select).toMatchObject({ fieldType: 'Select', isRequired: true });
    expect(select.options.map((o: { label: string }) => o.label)).toEqual(['S', 'M', 'L']);

    await shortRow.locator('[data-delete-field]').click();
    const confirm = page.getByRole('dialog', { name: 'Smazat pole' });
    await confirm.getByRole('button', { name: 'Smazat' }).click();
    await expect(toast(page, 'Pole bylo smazáno.')).toBeVisible();
    await expect(shortRow).toHaveCount(0);
    problems.assertClean();
  });

  test('vlastní pole: citlivý údaj se předvyplní podle názvu, jde změnit, uloží se a je vidět v tabulce (D-108)', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.createCamp(request, org);
    await openAsOrganizer(page, org);
    await openCampDetailViaList(page, camp.name);
    await openCampSettingsTab(page, 'Vlastní pole');

    const modal = page.locator('[data-field-modal]');
    const sensitive = modal.locator('[data-sensitive-toggle]');
    await page.locator('[data-add-field]').click();
    await modal.locator('[data-field-type-select]').selectOption('ShortText');
    await expect(modal.getByText('Citlivý údaj – skrýt odpověď před AI asistenty', { exact: true })).toBeVisible();
    await expect(modal.locator('[data-sensitive-help]')).toContainText('AI asistent je aplikace jako Claude nebo ChatGPT');
    await expect(sensitive).not.toBeChecked();
    const presetNote = modal.locator('[data-sensitive-preset]');
    await expect(presetNote).toHaveText('');

    // Název o alergii přepínač předvyplní a řekne proč; pořadatel ho může vypnout.
    await modal.getByLabel(/^Název pole/).fill('Alergie');
    await expect(sensitive).toBeChecked();
    await expect(presetNote).toHaveText('Zapnuto podle názvu pole – můžete vypnout.');
    await modal.locator('[data-save-field]').click();
    await expect(toast(page, 'Pole bylo vytvořeno.')).toBeVisible();
    const allergyRow = page.locator('[data-fields-table] tr', { hasText: 'Alergie' });
    await expect(allergyRow.locator('[data-sensitive]')).toContainText('Citlivý údaj');

    await page.locator('[data-add-field]').click();
    await modal.locator('[data-field-type-select]').selectOption('ShortText');
    await modal.getByLabel(/^Název pole/).fill('Přezdívka');
    await expect(sensitive).not.toBeChecked();
    await expect(presetNote).toHaveText('');
    await modal.getByText('Citlivý údaj – skrýt odpověď před AI asistenty', { exact: true }).click();
    await expect(sensitive).toBeChecked();
    await modal.locator('[data-save-field]').click();
    await expect(toast(page, 'Pole bylo vytvořeno.').last()).toBeVisible();

    // Úprava: uložená volba se načte a jde změnit.
    const nicknameRow = page.locator('[data-fields-table] tr', { hasText: 'Přezdívka' });
    await expect(nicknameRow.locator('[data-sensitive]')).toBeVisible();
    await nicknameRow.locator('[data-edit-field]').click();
    await expect(sensitive).toBeChecked();
    await modal.getByText('Citlivý údaj – skrýt odpověď před AI asistenty', { exact: true }).click();
    await expect(sensitive).not.toBeChecked();
    await modal.locator('[data-save-field]').click();
    await expect(toast(page, 'Pole bylo aktualizováno.')).toBeVisible();
    await expect(nicknameRow.locator('[data-sensitive]')).toHaveCount(0);

    const fields = await (await api.call(request, 'GET', `/api/camps/${camp.campId}/custom-fields`, { session: org })).json();
    expect(fields.find((f: api.CustomField) => f.label === 'Alergie')).toMatchObject({ isSensitive: true });
    expect(fields.find((f: api.CustomField) => f.label === 'Přezdívka')).toMatchObject({ isSensitive: false });
    problems.assertClean();
  });

  test('e-mailové šablony: úprava, náhled, vlastní předmět dorazí rodiči, obnovení výchozí', async ({ page, problems, request }) => {
    // Náhled je sandboxovaný iframe (srcdoc bez allow-scripts). Playwright do něj vkládá init skript session
    // (support/auth.ts) a Chromium jeho zablokování zaloguje — to je očekávané chování sandboxu, ne chyba aplikace.
    problems.allowConsole(/Blocked script execution in 'about:srcdoc'/);
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const subject = `e2e vlastní potvrzení ${api.uid()}`;
    await openAsOrganizer(page, org);
    await openCampDetailViaList(page, camp.name);
    await openCampSettingsTab(page, 'E-mailové šablony');

    await page.locator('[data-template-code="application_confirmed"]').click();
    const editor = page.locator('[data-editor]');
    await expect(editor.getByRole('heading', { name: 'Potvrzení přijetí přihlášky' })).toBeVisible();
    await editor.getByLabel(/^Předmět/).fill(subject);
    await editor.getByRole('button', { name: 'Uložit' }).click();
    await expect(toast(page, 'Šablona byla uložena.')).toBeVisible();
    await expect(editor.getByText('Vlastní verze')).toBeVisible();

    // Náhled vykreslí uloženou šablonu (soft: i bez náhledu ověříme, že se šablona použije v reálném e-mailu).
    await editor.getByRole('button', { name: 'Náhled' }).click();
    const preview = page.getByRole('dialog').filter({ has: page.locator('[data-preview-subject]') });
    await expect.soft(preview.locator('[data-preview-subject]'), 'náhled e-mailové šablony').toHaveText(subject);
    // Otevřený náhled překrývá stránku — zavřít, jen pokud se opravdu otevřel (selhání už zaznamenal soft expect).
    // Dialog má „Zavřít“ dvakrát (křížek v hlavičce a tlačítko v patičce); klikne se na patičku.
    if (await preview.isVisible()) await preview.getByRole('button', { name: 'Zavřít' }).last().click();
    await expect(preview).toHaveCount(0);

    // Vlastní šablona se použije v reálném e-mailu po odeslání přihlášky.
    const application = await api.seedSubmittedApplication(request, camp);
    const mail = await waitForMail(request, application.parent.email);
    expect(mail.Subject).toBe(subject);

    // Obnovení výchozí šablony smaže vlastní verzi nevratně → nejdřív potvrzovací dialog.
    await editor.getByRole('button', { name: 'Obnovit výchozí' }).click();
    const confirmReset = page.getByRole('dialog', { name: 'Obnovit výchozí šablonu?' });
    await expect(confirmReset).toContainText('Vaše vlastní verze této šablony bude nevratně smazána a nahrazena výchozím textem.');
    await confirmReset.getByRole('button', { name: 'Obnovit výchozí' }).click();
    await expect(toast(page, 'Šablona byla obnovena na výchozí.')).toBeVisible();
    await expect(confirmReset).toHaveCount(0);
    await expect(editor.getByText('Vlastní verze')).toHaveCount(0);
    const restored = await (await api.call(request, 'GET', `/api/camps/${camp.campId}/email-templates/application_confirmed`, { session: org })).json();
    expect(restored.subject, 'po obnovení platí výchozí předmět').not.toBe(subject);
    problems.assertClean();
  });

  // B-027: detail u přepínače vypíše jen nesplněné podmínky otevření s odkazem, kde je splnit; odmítnuté otevření je
  // ohlásí (role=alert) místo jednoho toastu s první z nich. Tabormat žádné právní znění nedodává: chybí zásady i texty souhlasů.
  test('otevření registrace bez zásad OÚ a textů souhlasů: box „Než otevřete registraci“ a stránka tábora zůstane použitelná', async ({ page, problems, request }) => {
    const org = await api.registerOrganizer(request);
    const camp = await api.createCamp(request, org);

    problems.allowStatus(`/api/camps/${camp.campId}/registration`, 400); // záměrně: pořadatel nemá zásady OÚ ani texty souhlasů
    await openAsOrganizer(page, org);
    await openCampDetailViaList(page, camp.name);
    const box = page.locator('[data-before-opening]');
    await expect(box).toContainText('Než otevřete registraci');
    await expect(box.locator('li')).toHaveCount(2);
    await expect(box.locator('[data-readiness-condition="PrivacyPolicy"]')).toContainText('Vyplňte zásady ochrany osobních údajů');
    await expect(box.getByRole('link', { name: 'Vyplnit zásady' })).toHaveAttribute('href', '/organizer/privacy-policy');
    await expect(box.locator('[data-readiness-condition="ConsentTexts"]')).toContainText('Vyplňte znění všech zapnutých souhlasů v přihlášce.');
    await expect(box.getByRole('link', { name: 'Vyplnit texty souhlasů' })).toHaveAttribute('href', '/organizer/privacy-policy#consent-texts');

    await clickRegistrationToggle(page);
    await expect(page.locator('[data-before-opening][role="alert"]')).toContainText('Vyplňte zásady ochrany osobních údajů');
    await expect(page.locator('[data-toast][data-toast-level="error"]')).toHaveCount(0);
    await expect(page.getByRole('heading', { level: 1, name: camp.name })).toBeVisible();
    await expect(registrationSwitch(page)).not.toBeChecked();
    await expect(campTab(page, 'Přehled')).toBeVisible();

    // Se zásadami, ale bez textů souhlasů zbývá jen jedna podmínka; odkaz vede rovnou na kartu textů souhlasů.
    await api.setPrivacyPolicy(request, org);
    await page.reload();
    await waitForAppReady(page);
    await expect(box.locator('li')).toHaveCount(1);
    await expect(box.locator('[data-readiness-condition="ConsentTexts"]')).toBeVisible();
    await box.getByRole('link', { name: 'Vyplnit texty souhlasů' }).click();
    await expect(page).toHaveURL(/\/organizer\/privacy-policy#consent-texts$/);
    await waitForAppReady(page);
    await expect(page.locator('[data-consent-texts-card]')).toBeVisible();
    problems.assertClean();
  });

  test('po obnovení stránky (F5) detailu tábora jde registrace otevřít', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.createCamp(request, org);
    await openAsOrganizer(page, org, `/organizer/camps/${camp.campId}`);
    await expect(page.getByRole('heading', { level: 1, name: camp.name })).toBeVisible();
    await clickRegistrationToggle(page);
    await expect(toast(page, 'Registrace otevřena')).toBeVisible();
    await expect(registrationSwitch(page)).toBeChecked();
    problems.assertClean();
  });
});

test.describe('profil pořadatele', () => {
  test('úprava profilu a fakturačních údajů', async ({ page, problems, request }) => {
    const org = await api.registerOrganizer(request);
    const newName = api.e2eName('Přejmenovaný spolek');
    await openAsOrganizer(page, org);
    await page.getByRole('navigation', { name: 'Hlavní navigace' }).getByRole('link', { name: 'Profil' }).click();
    await expect(page).toHaveURL(/\/organizer\/profile$/);
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: 'Profil organizace' })).toBeVisible();

    await expect(page.getByLabel(/^Název organizace/)).toHaveValue(org.organizationName);
    await page.getByLabel(/^Název organizace/).fill(newName);
    await page.getByLabel(/^Kontaktní telefon/).fill('+420 602 123 456');
    await page.locator('[data-save-profile]').click();
    await expect(toast(page, 'Profil byl úspěšně uložen.')).toBeVisible();

    await page.getByRole('tab', { name: /Fakturační údaje/ }).click();
    await page.getByLabel(/^Ulice/).fill('Nová 7');
    await page.getByLabel(/^Město/).fill('Brno');
    await page.getByLabel(/^PSČ/).fill('60200');
    await page.locator('[data-save-billing]').click();
    await expect(toast(page, 'Fakturační údaje byly úspěšně uloženy.')).toBeVisible();

    const profile = await (await api.call(request, 'GET', `/api/organizers/${org.organizerId}`, { session: org })).json();
    expect(profile).toMatchObject({ organizationName: newName, contactPhone: '+420 602 123 456' });
    expect(profile.billingInfo).toMatchObject({ street: 'Nová 7', city: 'Brno', postalCode: '60200' });
    problems.assertClean();
  });
});
