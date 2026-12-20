import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';

// Režim jedné akce: instance s jedinou akcí ukáže na úvodní stránce její kartu (nebo text pořadatele, dokud žádná akce není) místo katalogu.
// Režim platí jen v instanci s jedinou organizací; e2e stack má organizací víc (global-setup to zajistí), takže skutečný režim se tu nezapne.
// Obě podoby úvodní stránky proto test podstrčí odpovědí `GET api/system/catalog` (vzor značky instance, flows/branding); co server do odpovědi
// dá a podle jakého pravidla akci vybere, ověřují integrační testy SingleEventHomeTests a jednotkové SingleEventHomeServiceTests. Nastavení
// pořadatele (záložka „Úvodní stránka“ v profilu) se zkouší naostro: uložení a načtení přes skutečné API.

/** Generovaný klient píše cestu podle kontraktu (`api/System/catalog`), routování API velikost písmen nerozlišuje. */
const CATALOG_REQUEST = /\/api\/system\/catalog$/i;
const DEFAULT_TEXT = 'Teď není vypsaná žádná akce, sledujte naše stránky.';
const WEBSITE = 'https://orlici.example/';

interface Camp {
  id: string;
  name: string;
  isRegistrationOpen: boolean;
  registrationOpensAt?: string | null;
}

function campCard(camp: Partial<Camp> = {}): Record<string, unknown> {
  return {
    id: '00000000-0000-0000-0000-0000000000e3',
    name: 'Letní tábor Orlíků',
    description: 'Dva týdny u vody.',
    startDate: '2027-07-12T00:00:00Z',
    endDate: '2027-07-25T00:00:00Z',
    price: 4500,
    currency: 'CZK',
    location: 'Sázava',
    minAge: 8,
    maxAge: 14,
    organizerName: 'Orlíci Brno z.s.',
    photoUrl: null,
    isRegistrationOpen: true,
    isFull: false,
    allowWaitlist: false,
    capacity: null,
    currentApplicationCount: null,
    registrationOpensAt: null,
    ...camp,
  };
}

/** Úvodní stránka v režimu jedné akce: `camp` je karta akce, bez ní text pořadatele; `websiteUrl` je odkaz na web organizace. */
async function answerSingleEvent(page: Page, home: { camp?: Record<string, unknown> | null; text?: string; websiteUrl?: string | null }) {
  await page.route(CATALOG_REQUEST, async (route) => {
    const real = await route.fetch();
    const body = (await real.json()) as Record<string, unknown>;
    await route.fulfill({
      response: real,
      json: {
        ...body,
        singleEvent: { camp: home.camp ?? null, text: home.text ?? DEFAULT_TEXT, organizationName: 'Orlíci Brno z.s.', websiteUrl: home.websiteUrl ?? null },
      },
    });
  });
}

async function openHome(page: Page, path = '/') {
  await page.goto(path);
  await waitForAppReady(page);
  await expect(page.locator('[data-single-event]')).toBeVisible();
}

test.describe('úvodní stránka v režimu jedné akce', () => {
  test('otevřená akce: karta akce bez katalogu, nenápadný odkaz na web, titulek je název akce', async ({ page, problems }) => {
    await answerSingleEvent(page, { camp: campCard(), websiteUrl: WEBSITE });
    await openHome(page);

    const card = page.locator('[data-single-event-card] [data-camp-id]');
    await expect(card).toHaveCount(1);
    await expect(card.getByRole('heading', { level: 2, name: 'Letní tábor Orlíků' })).toBeVisible();
    await expect(card.locator('[data-registration-status]')).toHaveText('Registrace otevřena');
    await expect(card.locator('[data-camp-apply]')).toBeVisible();

    // Bez katalogu: ani nadpis, ani vyhledávání a filtry. Jediný nadpis první úrovně je jen pro čtečku a jmenuje organizaci.
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Orlíci Brno z.s.');
    await expect(page.getByRole('heading', { level: 1 })).toHaveClass(/\bsr-only\b/);
    await expect(page.locator('[data-catalog-filters]')).toHaveCount(0);
    await expect(page.locator('input[type="date"]')).toHaveCount(0);
    await expect(page).toHaveTitle(/^Letní tábor Orlíků – /);

    const web = page.locator('a[data-single-event-website]');
    await expect(web).toHaveAttribute('href', WEBSITE);
    await expect(web).toHaveAttribute('target', '_blank');
    await expect(web).toHaveAttribute('rel', 'noopener noreferrer');
    await expect(web).toContainText('Web organizace');

    expect(await seriousA11yViolations(page), 'axe-core: úvodní stránka s kartou akce').toEqual([]);
    await expectNoHorizontalOverflow(page, 'úvodní stránka s kartou akce');
    problems.assertClean();
  });

  test('akce s plánovaným otevřením registrace: karta říká, kdy se otevře, a nenabízí přihlášku', async ({ page, problems }) => {
    await answerSingleEvent(page, { camp: campCard({ isRegistrationOpen: false, registrationOpensAt: '2027-03-01T07:00:00Z' }) });
    await openHome(page);

    const card = page.locator('[data-single-event-card]');
    await expect(card.locator('[data-registration-status][data-registration-opens]')).toHaveText('Registrace se otevře 01.03.2027 08:00');
    await expect(card.locator('[data-camp-unavailable][data-registration-opens]')).toContainText('Registrace se otevře 01.03.2027 08:00');
    await expect(card.locator('[data-camp-apply]')).toHaveCount(0);
    await expect(page.locator('a[data-single-event-website]')).toHaveCount(0);

    expect(await seriousA11yViolations(page), 'axe-core: karta s plánovaným otevřením').toEqual([]);
    problems.assertClean();
  });

  test('uzavřená akce zůstane na úvodní stránce jako uzavřená', async ({ page, problems }) => {
    await answerSingleEvent(page, { camp: campCard({ isRegistrationOpen: false }) });
    await openHome(page);

    const card = page.locator('[data-single-event-card]');
    await expect(card.locator('[data-registration-status]')).toHaveText('Registrace uzavřena');
    await expect(card.locator('[data-camp-unavailable]')).toContainText('Registrace uzavřena');
    problems.assertClean();
  });

  test('bez akce: text pořadatele se zalomením řádků a odkaz na web; titulek je „Úvodní stránka“', async ({ page, problems }) => {
    await answerSingleEvent(page, { text: 'Přihlášky na příští rok otevřeme v lednu.\nSledujte náš web.', websiteUrl: WEBSITE });
    await openHome(page);

    const text = page.locator('[data-single-event-text]');
    await expect(text).toHaveText('Přihlášky na příští rok otevřeme v lednu.\nSledujte náš web.');
    // Řádky, které pořadatel napsal, zůstanou řádky.
    expect(await text.evaluate((el) => getComputedStyle(el).whiteSpace)).toBe('pre-line');
    const web = page.locator('a[data-single-event-website]');
    await expect(web).toHaveAttribute('href', WEBSITE);
    await expect(web).toContainText('Web organizace');
    await expect(page.locator('[data-camp-id]')).toHaveCount(0);
    await expect(page.locator('[data-catalog-filters]')).toHaveCount(0);
    await expect(page).toHaveTitle(/^Úvodní stránka – /);

    expect(await seriousA11yViolations(page), 'axe-core: úvodní stránka s textem').toEqual([]);
    await expectNoHorizontalOverflow(page, 'úvodní stránka s textem');
    problems.assertClean();
  });

  test('bez akce a bez webu: jen výchozí text, žádný odkaz', async ({ page, problems }) => {
    await answerSingleEvent(page, {});
    await openHome(page);

    await expect(page.locator('[data-single-event-text]')).toHaveText(DEFAULT_TEXT);
    await expect(page.locator('a[data-single-event-website]')).toHaveCount(0);
    problems.assertClean();
  });

  // Režim je živá data (registrace se otevře, akce se naplní, pořadatel režim zapne), ale aplikace se ho dozví při startu: úvodní stránka se ho při návratu
  // v aplikaci zeptá znovu, takže karta neukazuje stav z doby, kdy se záložka otevřela. Počet dotazů se tu nepočítá (hlídá ho test komponent se skutečným storem).
  test('návrat na úvodní stránku v aplikaci načte režim znovu: karta ukáže novou odpověď', async ({ page, problems }) => {
    let registrationOpen = false;
    await page.route(CATALOG_REQUEST, async (route) => {
      const real = await route.fetch();
      const body = (await real.json()) as Record<string, unknown>;
      await route.fulfill({
        response: real,
        json: {
          ...body,
          singleEvent: { camp: campCard({ isRegistrationOpen: registrationOpen }), text: DEFAULT_TEXT, organizationName: 'Orlíci Brno z.s.', websiteUrl: null },
        },
      });
    });
    await openHome(page);
    const status = page.locator('[data-single-event-card] [data-registration-status]');
    await expect(status).toHaveText('Registrace uzavřena');

    // Registrace se otevře, zatímco je záložka otevřená. Pryč a zpátky bez načtení stránky (Zpět vrací v aplikaci): karta ukáže novou odpověď.
    registrationOpen = true;
    await page.locator('[data-login-link]').click();
    await expect(page).toHaveURL(/\/auth\/login/);
    await page.goBack();
    await expect(page).toHaveURL(/\/$/);
    await expect(status).toHaveText('Registrace otevřena');
    problems.assertClean();
  });

  test('katalog rodiče ukáže totéž a karta vede na detail akce', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    await answerSingleEvent(page, { camp: campCard({ id: camp.campId, name: camp.name }), websiteUrl: WEBSITE });
    await useSession(page, await api.registerParent(request));

    await openHome(page, '/parent/camps');
    await expect(page.locator('[data-single-event-card] [data-camp-id]')).toHaveCount(1);
    await expect(page.locator('[data-catalog-filters]')).toHaveCount(0);

    await page.locator('[data-single-event-card] a', { hasText: 'Zobrazit detail' }).click();
    await expect(page).toHaveURL(new RegExp(`/parent/camps/${camp.campId}$`));
    problems.assertClean();
  });
});

test('záložka Úvodní stránka v profilu: nastavení se uloží, načte a ukáže nápovědu k webu', async ({ page, problems, request }) => {
  const org = await api.registerOrganizer(request);
  await useSession(page, org);
  await page.goto('/organizer/profile');
  await waitForAppReady(page);

  await page.getByRole('tab', { name: 'Úvodní stránka' }).click();
  const tab = page.locator('[data-home-page-tab]');
  const mode = tab.getByRole('switch', { name: 'Režim jedné akce' });
  const text = tab.getByLabel('Text, když není vypsaná žádná akce');

  await test.step('výchozí stav: režim vypnutý, text prázdný s výchozí větou jako nápovědou, odkaz na web čeká na Web v profilu', async () => {
    await expect(tab.getByRole('heading', { level: 2, name: 'Úvodní stránka' })).toBeVisible();
    await expect(mode).not.toBeChecked();
    await expect(text).toHaveValue('');
    await expect(text).toHaveAttribute('placeholder', DEFAULT_TEXT);
    await expect(text).toHaveAttribute('maxlength', '2000');
    await expect(tab.locator('[data-home-page-website-hint]')).toHaveText('Odkaz na web se ukáže, až vyplníte Web v Základních údajích.');
    expect(await seriousA11yViolations(page), 'axe-core: záložka Úvodní stránka').toEqual([]);
  });

  await test.step('uložení: zapnutý režim a vlastní text, který naostro vrátí API', async () => {
    // Přepínač je skrytý `sr-only` input, proto se klikne na jeho štítek (jako u přepínače Registrace). `has` se vyhodnocuje uvnitř štítku,
    // proto lokátor přepínače nesmí začínat od karty.
    await tab.locator('label').filter({ has: page.getByRole('switch', { name: 'Režim jedné akce' }) }).click();
    await expect(mode).toBeChecked();
    await text.fill('  Přihlášky otevřeme v lednu.\n\nSledujte web.  ');
    await tab.locator('[data-save-home-page]').click();
    await expect(toast(page, 'Nastavení úvodní stránky bylo uloženo.', 'success')).toBeVisible();

    const saved = await (await api.call(request, 'GET', `/api/organizers/${org.organizerId}/home-page`, { session: org })).json();
    expect(saved).toMatchObject({ singleEventMode: true, noEventText: 'Přihlášky otevřeme v lednu.\n\nSledujte web.' });
    // Pole ukazuje, co server uložil (text bez okolních mezer).
    await expect(text).toHaveValue('Přihlášky otevřeme v lednu.\n\nSledujte web.');
  });

  await test.step('po novém načtení stránky je nastavení tam; text se dá vymazat', async () => {
    await page.reload();
    await waitForAppReady(page);
    await page.getByRole('tab', { name: 'Úvodní stránka' }).click();
    await expect(mode).toBeChecked();
    await expect(text).toHaveValue('Přihlášky otevřeme v lednu.\n\nSledujte web.');

    await text.fill('');
    await tab.locator('[data-save-home-page]').click();
    // Toast předchozího uložení může ještě viset, proto se čeká na to, co je uložené.
    await expect
      .poll(async () => (await (await api.call(request, 'GET', `/api/organizers/${org.organizerId}/home-page`, { session: org })).json()).noEventText)
      .toBeNull();
    expect(await (await api.call(request, 'GET', `/api/organizers/${org.organizerId}/home-page`, { session: org })).json()).toMatchObject({ singleEventMode: true });
  });

  await test.step('záložka nic neuloží do profilu: uložený Web hint zmizí až po uložení profilu a rozepsaný text zůstane', async () => {
    // Rozepsaný, neuložený text: po uložení profilu se profil načte znovu a záložka o text nepřijde (nápověda k webu posílá pořadatele do jiné záložky).
    await text.fill('Rozepsaný text, který se neuložil.');
    await page.getByRole('tab', { name: 'Základní údaje' }).click();
    await page.getByLabel('Web', { exact: true }).fill(WEBSITE);
    await page.locator('[data-save-profile]').click();
    await expect(toast(page, 'Profil byl úspěšně uložen.', 'success')).toBeVisible();
    await page.getByRole('tab', { name: 'Úvodní stránka' }).click();
    await expect(tab.locator('[data-home-page-website-hint]')).toHaveCount(0);
    await expect(tab.locator('[data-home-page-website-info]')).toBeVisible();
    await expect(text).toHaveValue('Rozepsaný text, který se neuložil.');
  });

  problems.assertClean();
});
