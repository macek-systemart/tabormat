import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { apiLogin, type Session } from '../../support/auth';
import { newContextLikeProject } from '../../support/contexts';
import { E2E, uniqueEmail } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { scaled } from '../../support/timeouts';
import { countMails, mailAttachment, waitForMail, waitForNewMail, waitForVerificationCode } from '../../support/mailpit';
import { watchForProblems } from '../../support/problems';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { captureDownload, closeInvoiceMenu, enterVerificationCode, invoiceRowActions, isoDate, loginViaForm, openInvoiceMenu, openMenuLink, toast } from '../../support/ui';
import { checkAllConsents, fillChild, fillGuardian, next, submitWizard } from '../../support/wizard';

// Celá cesta jedním testem, výhradně přes UI (API jen čte stav k ověření a zakládá účet pořadatele, který na instanci
// vzniká při prvním spuštění): pořadatel se přihlásí, doplní fakturační údaje a zásady OÚ, založí tábor průvodcem, přidá dokument a vlastní pole všech 8 typů,
// otevře registraci → rodič v novém prohlížeči se zaregistruje přímo v průvodci přihláškou, vyplní všechny kroky vč. druhého
// zástupce, dokumentu a souboru ve vlastním poli, odešle → pořadatel vyžádá doplnění, schválí, vystaví fakturu v záložce
// Faktury a odešle ji → rodič vidí fakturu, blok „Jak zaplatit“ s QR a stáhne PDF → pořadatel zaznamená zálohu (rodič vidí
// zbývající částku) a pak doplatek a doplatek vrátí (D-053).
// Běží v projektu mobile-dark (390 px, tmavé téma).

const FIELDS = {
  shortText: 'Přezdívka dítěte',
  longText: 'Co dítě baví',
  number: 'Počet sourozenců',
  date: 'Datum poslední prohlídky',
  select: 'Strava',
  multi: 'Zájmy',
  checkbox: 'Umí plavat',
  file: 'Očkovací průkaz',
};
const DOCUMENT = 'Potvrzení o bezinfekčnosti';
const JOURNEY_TIMEOUT = scaled(600_000);

// Akce bez časového limitu by při změně UI nechaly dlouhý test viset do konce celkového limitu.
test.use({ actionTimeout: scaled(30_000) });

const campTab = (page: Page, name: string) => page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: new RegExp(name) });
const registrationSwitch = (page: Page) => page.getByRole('switch', { name: 'Registrace' });

test('pořadatel → tábor → rodič v průvodci → přihláška → faktura → platba → vrácení platby', async ({ page, problems, request, browser }, testInfo) => {
  test.setTimeout(JOURNEY_TIMEOUT);
  const org = page;
  const orgEmail = uniqueEmail('organizer');
  const orgName = api.e2eName('Spolek');
  const campName = api.e2eName('Cesta tábor');
  const parentSession = { email: uniqueEmail('parent'), password: E2E.password } as Session;
  const child = api.newChild();
  const start = new Date(Date.now() + 70 * 864e5);
  const end = new Date(Date.now() + 77 * 864e5);
  const pdfUpload = api.minimalPdf(`Bezinfekcnost ${api.uid()}`);
  const vaccination = api.minimalPdf(`Ockovaci prukaz ${api.uid()}`);
  // Se stavem zjištěným z UI: id tábora, přihlášky a faktury.
  let campId = '';
  let applicationId = '';
  let invoiceNumber = '';

  const parentContext = await newContextLikeProject(browser, testInfo);
  const parent = await parentContext.newPage();
  const parentProblems = watchForProblems(parent);

  // ---------------------------------------------------------------------------------------------------------------
  // Pořadatel
  await test.step('pořadatel (účet zakládá první spuštění instance, tady přes API) se přihlásí formulářem', async () => {
    await api.registerOrganizer(request, { email: orgEmail, organizationName: orgName });
    await loginViaForm(org, orgEmail, E2E.password, /\/organizer\/dashboard$/);
    await expect(org.getByRole('heading', { level: 1, name: 'Přehled' })).toBeVisible();
  });

  await test.step('profil: fakturační údaje doplní IČO a bankovní účet', async () => {
    await openMenuLink(org, 'Profil');
    await expect(org).toHaveURL(/\/organizer\/profile$/);
    await waitForAppReady(org);

    await org.getByRole('tab', { name: /Fakturační údaje/ }).click();
    await expect(org.getByLabel(/^Fakturační název/)).toHaveValue(`${orgName} z.s.`);
    await org.getByLabel(/^IČO/).fill('12345678');
    await org.getByLabel(/^Bankovní účet/).fill('123456789/0100');
    // Bez IBAN rodič nedostane QR kód k platbě (QR se skládá z IBAN).
    await org.getByLabel(/^IBAN/).fill('CZ6508000000192000145399');
    await org.locator('[data-save-billing]').click();
    await expect(toast(org, 'Fakturační údaje byly úspěšně uloženy.', 'success')).toBeVisible();
    const session = await apiLogin(request, orgEmail, E2E.password);
    const billing = (await (await api.call(request, 'GET', `/api/organizers/${session.organizerId}`, { session })).json()).billingInfo;
    expect(billing).toMatchObject({ ico: '12345678', bankAccountIBAN: 'CZ6508000000192000145399' });
  });

  await test.step('zásady ochrany osobních údajů a texty souhlasů pořadatele: vloží vlastní znění a uloží', async () => {
    await openMenuLink(org, 'Ochrana údajů');
    await expect(org).toHaveURL(/\/organizer\/privacy-policy$/);
    await waitForAppReady(org);
    // Tabormat žádné znění nedodává: pořadatel vloží svoje (tady smyšlené ukázkové texty, žádný právní vzor).
    await org.getByPlaceholder('Zadejte zásady ochrany osobních údajů...').fill(api.E2E_LEGAL.privacyPolicy);
    await org.getByRole('button', { name: 'Uložit', exact: true }).click();
    await expect(toast(org, 'Zásady ochrany osobních údajů uloženy')).toBeVisible();
    await expect(org.getByText('Verze: 1')).toBeVisible();

    const card = org.locator('[data-consent-texts-card]');
    await card.getByLabel('Souhlas se zpracováním osobních údajů').fill(api.E2E_LEGAL.dataProcessing);
    await card.getByLabel('Potvrzení zásad ochrany osobních údajů').fill(api.E2E_LEGAL.privacyPolicyConsent);
    await card.getByLabel('Souhlas se samostatným odjezdem dítěte').fill(api.E2E_LEGAL.selfDeparture);
    await card.locator('[data-consent-texts-save]').click();
    await expect(toast(org, 'Texty souhlasů byly uloženy.')).toBeVisible();
  });

  await test.step('nový tábor průvodcem o čtyřech krocích (s podmínkami tábora)', async () => {
    await openMenuLink(org, 'Tábory');
    await waitForAppReady(org);
    await org.getByRole('link', { name: /Vytvořit nový tábor/ }).click();
    await expect(org).toHaveURL(/\/organizer\/camps\/create$/);
    await waitForAppReady(org);

    await expect(org.getByRole('heading', { name: 'Základní informace' })).toBeVisible();
    await org.getByLabel(/^Název tábora/).fill(campName);
    await org.getByLabel(/^Popis/).fill('Týden v přírodě: hry, táboráky a výlety. Vytvořeno e2e testem.');
    await org.getByLabel(/^Vyžadovat souhlas s podmínkami tábora/).check();
    await org.getByLabel(/^Text podmínek/).fill('Dítě musí mít s sebou kartičku pojišťovny a pevnou obuv.');
    await org.getByRole('button', { name: 'Další' }).click();

    await expect(org.getByRole('heading', { name: 'Termíny a logistika' })).toBeVisible();
    await org.getByLabel(/^Datum zahájení/).fill(isoDate(start));
    await org.getByLabel(/^Datum ukončení/).fill(isoDate(end));
    await org.getByLabel(/^Místo konání/).fill('Sázava, Středočeský kraj');
    await org.getByRole('button', { name: 'Další' }).click();

    await expect(org.getByRole('heading', { name: 'Publikum a kapacita' })).toBeVisible();
    for (const [label, value] of [[/^Kapacita/, '30'], [/^Minimální věk/, '6'], [/^Maximální věk/, '15']] as const) {
      await org.getByLabel(label).fill(value);
      await org.getByLabel(label).press('Tab');
    }
    await org.getByRole('button', { name: 'Další' }).click();

    await expect(org.getByRole('heading', { level: 1, name: 'Cena', exact: true })).toBeVisible();
    await org.getByLabel(/^Cena/).fill('4500');
    await org.getByLabel(/^Cena/).press('Tab');
    await org.getByRole('button', { name: 'Vytvořit tábor', exact: true }).click();
    await expect(org).toHaveURL(/\/organizer\/camps\/[0-9a-f-]{36}$/);
    await expect(toast(org, 'Tábor vytvořen')).toBeVisible();
    await waitForAppReady(org);
    await expect(org.getByRole('heading', { level: 1, name: campName })).toBeVisible();
    campId = org.url().split('/').pop()!;
  });

  await test.step('povinný dokument tábora (povinný k odeslání přihlášky)', async () => {
    await campTab(org, 'Dokumenty').click();
    await org.locator('[data-add-document]').click();
    const modal = org.locator('[data-document-modal]');
    await modal.getByLabel(/^Název dokumentu/).fill(DOCUMENT);
    await modal.getByLabel(/^Popis/).fill('Podepsané prohlášení rodiče, ne starší než 1 den před odjezdem.');
    await expect(modal.locator('[data-doc-submission-required-toggle]')).toBeChecked();
    await modal.locator('[data-doc-file-types-input]').fill('.pdf, .jpg, .png');
    await modal.locator('[data-save-document]').click();
    await expect(toast(org, 'Dokument byl vytvořen.')).toBeVisible();
    await expect(org.locator('[data-documents-table] tr', { hasText: DOCUMENT })).toBeVisible();
  });

  await test.step('vlastní pole všech osmi typů', async () => {
    // Vlastní pole je pod záložkou Nastavení, ve vlastní řadě (UX review W1).
    await campTab(org, 'Nastavení').click();
    await org.getByRole('tablist', { name: 'Záložky nastavení' }).getByRole('tab', { name: 'Vlastní pole' }).click();
    const modal = org.locator('[data-field-modal]');
    const addField = async (type: string, label: string, configure?: () => Promise<void>) => {
      await org.locator('[data-add-field]').first().click();
      await modal.locator('[data-field-type-select]').selectOption(type);
      await modal.getByLabel(/^Název pole/).fill(label);
      // Přepínač je sr-only checkbox uvnitř labelu → klik na text. Všechna pole kromě dlouhého textu jsou povinná.
      if (type !== 'LongText') await modal.getByText('Povinné pole', { exact: true }).click();
      await configure?.();
      await modal.locator('[data-save-field]').click();
      await expect(toast(org, 'Pole bylo vytvořeno.').last()).toBeVisible();
      await expect(modal).toHaveCount(0);
      // Sloupec s typem je na mobilu skrytý (typ je pod názvem), proto se hlídá jen jeho přítomnost v řádku.
      await expect(org.locator('[data-fields-table] tr', { hasText: label }).locator(`[data-field-type="${type}"]`)).toHaveCount(1);
    };
    const addOptions = async (...labels: string[]) => {
      for (const label of labels) {
        await modal.locator('[data-add-option]').click();
        await modal.getByPlaceholder('Hodnota...').last().fill(label);
      }
    };
    await addField('ShortText', FIELDS.shortText, () => modal.getByLabel('Min. délka').fill('2'));
    await addField('LongText', FIELDS.longText);
    await addField('Number', FIELDS.number, async () => {
      await modal.getByLabel('Min. hodnota').fill('0');
      await modal.getByLabel('Max. hodnota').fill('10');
    });
    await addField('Date', FIELDS.date);
    await addField('Select', FIELDS.select, () => addOptions('Běžná', 'Vegetariánská', 'Bezlepková'));
    await addField('MultiSelect', FIELDS.multi, async () => {
      await addOptions('Sport', 'Hudba', 'Příroda');
      await modal.getByLabel('Max. počet výběrů').fill('2');
    });
    await addField('Checkbox', FIELDS.checkbox);
    await addField('File', FIELDS.file, async () => {
      // Typy tak, jak je navádí UI (s tečkou).
      await modal.getByPlaceholder('.pdf, .jpg, .png').fill('.pdf, .png');
      await modal.getByLabel('Max. velikost (MB)').fill('5');
    });
    await expect(org.locator('[data-fields-table] tbody tr')).toHaveCount(8);
    const session = await apiLogin(request, orgEmail, E2E.password);
    const stored = (await (await api.call(request, 'GET', `/api/camps/${campId}/custom-fields`, { session })).json()) as Array<{ fieldType: string }>;
    expect(stored.map((f) => f.fieldType).sort()).toEqual(['Checkbox', 'Date', 'File', 'LongText', 'MultiSelect', 'Number', 'Select', 'ShortText']);
  });

  await test.step('otevření registrace přepínačem', async () => {
    await campTab(org, 'Přehled').click();
    await expect(registrationSwitch(org)).not.toBeChecked();
    await org.locator('label').filter({ has: registrationSwitch(org) }).click();
    await expect(toast(org, 'Registrace otevřena')).toBeVisible();
    await expect(registrationSwitch(org)).toBeChecked();
  });

  // ---------------------------------------------------------------------------------------------------------------
  // Rodič v novém prohlížeči
  await test.step('rodič najde tábor v katalogu a v průvodci se zaregistruje', async () => {
    await parent.goto('/');
    await waitForAppReady(parent);
    await parent.getByRole('textbox', { name: /^Hledat .+\.\.\.$/ }).fill(campName);
    const card = parent.locator(`[data-camp-id="${campId}"]`);
    await expect(card).toBeVisible();
    await card.getByRole('link', { name: /Zobrazit detail/ }).click();
    await expect(parent).toHaveURL(new RegExp(`/parent/camps/${campId}$`));
    await waitForAppReady(parent);
    await expect(parent.getByRole('heading', { level: 1, name: campName })).toBeVisible();
    await parent.locator('[data-apply-link]').click();
    await expect(parent).toHaveURL(new RegExp(`/parent/camps/${campId}/apply$`));
    await waitForAppReady(parent);

    await expect(parent.locator('[data-step="auth"]')).toBeVisible();
    await parent.locator('[data-auth-tab-register]').click();
    await parent.getByLabel(/^E-mail/).fill(parentSession.email);
    await parent.getByLabel(/^Heslo/).fill(E2E.password);
    await parent.getByLabel(/^Potvrzení hesla/).fill(E2E.password);
    // Rodič při registraci nepotvrzuje nic (zásady má jen pořadatel, ty potvrdí až v kroku Souhlasy): formulář nemá žádný souhlas.
    await expect(parent.locator('[data-step="auth"]').getByRole('checkbox')).toHaveCount(0);
    await parent.locator('[data-register-submit]').click();
    // D-059: kód z e-mailu se zadá přímo v kroku průvodce (bez odchodu ze stránky přihlášky); ověří účet a přihlásí,
    // průvodce rovnou pokračuje prvním krokem přihlášky s potvrzením registrace nad ním (B-081, bez mezistránky).
    const verification = parent.locator('[data-wizard-verification]');
    await expect(verification).toContainText(parentSession.email);
    await expect(parent).toHaveURL(new RegExp(`/parent/camps/${campId}/apply$`));
    await enterVerificationCode(parent, await waitForVerificationCode(request, parentSession.email), verification);
    await expect(parent.locator('[data-step="child-info"]')).toBeVisible();
    await expect(parent.locator('[data-registration-success]')).toContainText('Registrace byla úspěšná');
    await expect(parent.locator('[data-registration-success]')).toContainText(parentSession.email);
  });

  await test.step('rodič vyplní dítě, oba zástupce, doplňující údaje, souhlasy a dokumenty', async () => {
    await fillChild(parent, child);
    await next(parent);

    await fillGuardian(parent, parentSession);
    await parent.getByLabel('Přidat druhého zákonného zástupce').check();
    const second = parent.locator('[data-secondary-guardian]');
    await second.getByLabel(/^Jméno/).fill('Petr');
    await second.getByLabel(/^Příjmení/).fill('Novák');
    await second.getByLabel(/^Vztah k dítěti/).selectOption('Father');
    await second.getByLabel(/^E-mail/).fill(uniqueEmail('guardian'));
    await second.getByLabel(/^Telefon/).fill('777888999');
    await second.getByLabel(/^Adresa/).fill('Nádražní 25, Brno');
    await next(parent);

    await expect(parent.getByRole('heading', { level: 1, name: 'Doplňující údaje' })).toBeVisible();
    await expect(parent.locator('article[data-custom-field-id]')).toHaveCount(8);
    const field = (label: string) => parent.locator('article[data-custom-field-id]').filter({ hasText: label }).first();
    await field(FIELDS.shortText).getByLabel(/^Přezdívka dítěte/).fill('Tomík');
    await field(FIELDS.longText).getByLabel(/^Co dítě baví/).fill('Lego, fotbal a hledání brouků.');
    await field(FIELDS.number).getByLabel(/^Počet sourozenců/).fill('2');
    await field(FIELDS.number).getByLabel(/^Počet sourozenců/).press('Tab');
    await field(FIELDS.date).getByLabel(/^Datum poslední prohlídky/).fill('2026-03-01');
    await field(FIELDS.select).getByLabel(/^Strava/).selectOption({ label: 'Vegetariánská' });
    await field(FIELDS.multi).getByRole('checkbox', { name: 'Sport' }).check();
    await field(FIELDS.multi).getByRole('checkbox', { name: 'Příroda' }).check();
    await field(FIELDS.checkbox).getByLabel(/^Umí plavat/).check();
    await field(FIELDS.file).locator('input[type=file]').setInputFiles({ name: 'ockovani.pdf', mimeType: 'application/pdf', buffer: vaccination });
    await expect(field(FIELDS.file).locator('[data-custom-field-file]')).toContainText('ockovani.pdf');
    await next(parent);

    await checkAllConsents(parent);
    await next(parent);

    await expect(parent.getByRole('heading', { level: 1, name: 'Dokumenty' })).toBeVisible();
    await parent
      .locator('article[data-required-document-id]')
      .filter({ hasText: DOCUMENT })
      .locator('input[type=file]')
      .setInputFiles({ name: 'bezinfekcnost.pdf', mimeType: 'application/pdf', buffer: pdfUpload });
    await expect(parent.locator('[data-uploaded-document]')).toContainText('bezinfekcnost.pdf');
    await next(parent);
  });

  await test.step('kontrola a odeslání přihlášky; rodič dostane potvrzující e-mail', async () => {
    await expect(parent.locator('[data-review-section="guardians"]')).toContainText('Jana Nováková');
    await expect(parent.locator('[data-review-section="guardians"]')).toContainText('Petr Novák');
    await expect(parent.locator('[data-review-section="custom-fields"]')).toContainText(/vegetariánská/i);
    await expectNoHorizontalOverflow(parent, 'krok Kontrola a odeslání');
    applicationId = await submitWizard(parent);
    const mail = await waitForMail(request, parentSession.email, 'Přihláška přijata ke zpracování');
    expect(mail.Subject).toBe(`Přihláška přijata ke zpracování – ${campName}`);
  });

  // ---------------------------------------------------------------------------------------------------------------
  // Pořadatel zpracovává přihlášku
  const statusSelect = org.locator('select').filter({ has: org.locator('option', { hasText: 'Změnit stav...' }) });
  await test.step('pořadatel otevře přihlášku v záložce Účastníci a zkontroluje vše, co rodič vyplnil', async () => {
    await org.goto(`/organizer/camps/${campId}`);
    await waitForAppReady(org);
    await campTab(org, 'Účastníci').click();
    await org.locator('[data-participants-table] tbody tr', { hasText: child.lastName }).click();
    await expect(org).toHaveURL(new RegExp(`/organizer/camps/${campId}/participants/${applicationId}$`));
    await waitForAppReady(org);
    await expect(org.getByRole('heading', { level: 1, name: `${child.firstName} ${child.lastName}` })).toBeVisible();

    const detailTab = (name: string) => org.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: new RegExp(name) });
    await expect(org.getByText(child.birthNumber)).toBeVisible();
    await detailTab('Zákonní zástupci').click();
    await expect(org.getByRole('heading', { name: 'Zákonný zástupce 1' })).toBeVisible();
    await expect(org.getByRole('heading', { name: 'Zákonný zástupce 2' })).toBeVisible();
    await detailTab('Dokumenty').click();
    await expect(org.locator('[data-document-id]')).toContainText('bezinfekcnost.pdf');
    await detailTab('Vlastní pole').click();
    for (const value of ['Tomík', 'Lego, fotbal a hledání brouků.', '2', '01.03.2026', /^vegetariánská$/i, /^sport, příroda$/i, 'Ano']) {
      await expect(org.getByText(value, { exact: typeof value === 'string' }).first()).toBeVisible();
    }
    // Soubor ve vlastním poli: název souboru = popisek pole + přípona, stažení vrátí nahraný soubor.
    const file = await captureDownload(org, `/custom-fields/`, () => org.getByTitle('Stáhnout soubor').click());
    expect(file.body.equals(vaccination), 'staženo je nahrané PDF').toBe(true);
    expect(file.download?.suggestedFilename()).toBe(`${FIELDS.file}.pdf`);
  });

  await test.step('pořadatel vyžádá doplnění; rodič dostane e-mail se zprávou', async () => {
    await statusSelect.selectOption('PendingCompletion');
    const dialog = org.getByRole('dialog', { name: 'Vyžádat doplnění' });
    await dialog.getByLabel('Zpráva pro rodiče').fill('Prosíme o aktuální kopii očkovacího průkazu.');
    await dialog.locator('[data-completion-confirm]').click();
    await expect(toast(org, 'Přihláška čeká na doplnění')).toBeVisible();
    await expect(org.locator('main')).toContainText('Čeká na doplnění');
    const mail = await waitForMail(request, parentSession.email, 'Přihláška k doplnění');
    expect(mail.Subject).toBe(`Přihláška k doplnění – ${campName}`);
    expect(mail.Text).toContain('Prosíme o aktuální kopii očkovacího průkazu.');
  });

  await test.step('rodič v seznamu i detailu vidí stav „Čeká na doplnění“ a zprávu pořadatele', async () => {
    // Úpravu a znovuodeslání v průvodci („Doplnit přihlášku“) ověřuje flows/application-completion; cesta pokračuje
    // schválením přímo ze stavu „Čeká na doplnění“.
    await parent.goto('/parent/applications');
    await waitForAppReady(parent);
    // Desktop zobrazuje přihlášky jako řádky tabulky, mobil jako karty; vždy je vidět právě jedno z nich.
    const row = parent.locator(`[data-application-id="${applicationId}"]:visible`);
    await expect(row).toContainText('Čeká na doplnění');
    await row.locator('a[data-open-detail]').click();
    await waitForAppReady(parent);
    await expect(parent.locator('[data-application-header]')).toContainText('Čeká na doplnění');
    await expect(parent.getByRole('heading', { level: 1, name: campName })).toBeVisible();
    const notice = parent.locator('[data-next-step="completion"]');
    await expect(notice.locator('[data-next-step-message]')).toContainText('Prosíme o aktuální kopii očkovacího průkazu.');
    await expect(notice.locator('[data-next-step-action]')).toHaveText(/Doplnit přihlášku/);
  });

  await test.step('pořadatel přihlášku schválí; rodič dostane e-mail', async () => {
    await statusSelect.selectOption('Approved');
    const confirm = org.getByRole('dialog', { name: 'Potvrzení změny stavu' });
    await confirm.getByRole('button', { name: 'Potvrdit' }).click();
    await expect(toast(org, 'Přihláška schválena')).toBeVisible();
    await expect(org.locator('main')).toContainText('Schváleno');
    const mail = await waitForMail(request, parentSession.email, 'Přihláška schválena');
    expect(mail.Subject).toBe(`Přihláška schválena – ${campName}`);
  });

  // ---------------------------------------------------------------------------------------------------------------
  // Faktura
  const invoiceRow = () => org.locator('[data-invoice-id]').filter({ hasText: child.lastName });
  await test.step('faktura se vystaví v záložce Faktury detailu tábora', async () => {
    await org.goto(`/organizer/camps/${campId}?tab=invoices`);
    await waitForAppReady(org);
    await org.locator('[data-inv-generate-btn]').click();
    const modal = org.locator('[data-inv-generate-modal]');
    await modal.getByLabel('Účastník').selectOption(applicationId);
    await modal.getByRole('button', { name: 'Vygenerovat', exact: true }).click();
    // D-054: řada pořadatele s výchozí šablonou {RRRR}{NNNN} (nový pořadatel: první faktura roku).
    const issued = toast(org, /Faktura \d{4}0001 byla vystavena\./);
    await expect(issued).toBeVisible();
    invoiceNumber = /\d{4}0001/.exec(await issued.innerText())![0];
    await expect(invoiceRow()).toContainText(invoiceNumber);
    await expect(invoiceRow()).toContainText('Vygenerovaná');
    await expect(invoiceRow()).toContainText(/4\s500,00\s*Kč/);
  });

  // Matice obrazovek fotí jen výchozí záložku. Na telefonu (mobile-dark) jsou tabulky záložek širší než obrazovka: jejich posuvná
  // oblast musí být dosažitelná klávesnicí (axe scrollable-region-focusable), jinak jsou skryté sloupce mimo dosah.
  await test.step('detail tábora: záložky Účastníci, Dokumenty a Faktury bez vážných porušení přístupnosti', async () => {
    for (const [tab, ready] of [
      ['Účastníci', org.locator('[data-participants-table]')],
      ['Dokumenty', org.locator('[data-document-row]').first()],
      ['Faktury', org.locator('[data-invoices-table]')],
    ] as const) {
      await campTab(org, tab).click();
      await expect(ready).toBeVisible();
      expect(await seriousA11yViolations(org), `axe na záložce ${tab}`).toEqual([]);
    }
  });

  await test.step('pořadatel fakturu odešle; rodič dostane e-mail s PDF', async () => {
    await invoiceRow().getByTitle('Odeslat e-mailem').click();
    await expect(toast(org, 'Faktura byla odeslána e-mailem.', 'success')).toBeVisible();
    await expect(invoiceRow()).toContainText('Odesláno');
    const mail = await waitForMail(request, parentSession.email, 'Faktura –');
    expect(mail.Subject).toBe(`Faktura – ${campName}`);
    const pdf = mail.Attachments.find((att) => att.ContentType === 'application/pdf');
    expect(pdf, 'faktura je v e-mailu jako PDF').toBeTruthy();
    expect((await mailAttachment(request, mail, pdf!.PartID)).subarray(0, 5).toString('latin1')).toBe('%PDF-');
  });

  const parentInvoice = () => parent.locator('[data-tab-content="invoice"]');
  await test.step('rodič v detailu přihlášky vidí fakturu a QR kód a stáhne PDF', async () => {
    await parent.reload();
    await waitForAppReady(parent);
    await parent.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Faktura a platby/ }).click();
    await expect(parentInvoice()).toContainText(invoiceNumber);
    await expect(parentInvoice()).toContainText(/4\s500,00\s*Kč/);
    await expect(parentInvoice()).toContainText('Odesláno');
    await expect(parentInvoice().locator('[data-qr-code] img')).toBeVisible();
    // „Jak zaplatit“ (B-022): účet a IBAN pořadatele z fakturačních údajů, VS faktury, celá částka a splatnost.
    const howToPay = parentInvoice().locator('[data-how-to-pay]');
    await expect(howToPay.getByRole('heading', { name: 'Jak zaplatit' })).toBeVisible();
    await expect(howToPay.locator('[data-pay-account]')).toHaveText('123456789/0100');
    await expect(howToPay.locator('[data-pay-iban]')).toHaveText('CZ6508000000192000145399');
    await expect(howToPay.locator('[data-pay-variable-symbol]')).toHaveText(/^\d{4,10}$/);
    await expect(howToPay.locator('[data-pay-amount]')).toHaveText(/^4\s500,00\s*Kč$/);
    const pdf = await captureDownload(parent, /\/api\/invoices\/[0-9a-f-]+\/file/i, () => parentInvoice().locator('[data-download-invoice]').click());
    expect(pdf.contentType).toContain('application/pdf');
    expect(pdf.body.subarray(0, 5).toString('latin1')).toBe('%PDF-');
    await expectNoHorizontalOverflow(parent, 'detail přihlášky, záložka Faktura a platby');
  });

  await test.step('záloha 1 500 Kč: faktura je „Částečně uhrazeno“, zbývá 3 000 Kč, přeplatek dialog nepustí', async () => {
    await invoiceRow().getByTitle('Zaznamenat platbu').click();
    const modal = org.locator('[data-inv-payment-modal]');
    await expect(modal.getByPlaceholder('Zadejte částku')).toHaveValue(/^4500/);
    // Víc než zbývá (+1 Kč, D-017) dialog odmítne už u pole (D-053); pole se potvrdí opuštěním (Blazor @bind na change).
    const amount = modal.getByPlaceholder('Zadejte částku');
    await amount.fill('4502');
    await amount.blur();
    await expect(modal.locator('[data-payment-amount-error]')).toBeVisible();
    await expect(modal.getByRole('button', { name: 'Zaznamenat platbu' })).toBeDisabled();
    await amount.fill('1500');
    await amount.blur();
    await expect(modal.locator('[data-payment-amount-error]')).toHaveCount(0);
    await modal.getByRole('button', { name: 'Zaznamenat platbu' }).click();
    await expect(toast(org, 'Platba byla zaznamenána.', 'success')).toBeVisible();
    await expect(invoiceRow()).toContainText('Částečně uhrazeno');
    await expect(invoiceRow().locator('[data-invoice-remaining]')).toHaveText(/zbývá 3\s000,00\s*Kč/);
    // Stornovat je v menu ⋯ řádku (B-103): „není“ se ověřuje v otevřeném menu.
    expect(await invoiceRowActions(invoiceRow()), 'fakturu s platbou nejde stornovat').not.toContain('Stornovat');
    expect((await waitForMail(request, parentSession.email, 'Platba přijata')).Subject).toBe(`Platba přijata – ${campName}`);
  });

  await test.step('rodič vidí zálohu a v bloku „Jak zaplatit“ zbývající částku', async () => {
    await parent.reload();
    await waitForAppReady(parent);
    await parent.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Faktura a platby/ }).click();
    await expect(parentInvoice()).toContainText('Částečně uhrazeno');
    await expect(parentInvoice().locator('[data-invoice-paid]')).toContainText(/1\s500,00\s*Kč/);
    await expect(parentInvoice().locator('[data-invoice-remaining]')).toContainText(/3\s000,00\s*Kč/);
    await expect(parentInvoice().locator('[data-invoice-payment]')).toHaveCount(1);
    await expect(parentInvoice().locator('[data-how-to-pay] [data-pay-amount]')).toHaveText(/^3\s000,00\s*Kč$/);
    await expect(parentInvoice().locator('[data-how-to-pay] [data-qr-code] img')).toBeVisible();
    await expect(parent.locator('[data-next-step]')).toContainText(/Doplaťte zbývajících 3\s000,00\s*Kč/);
    await expectNoHorizontalOverflow(parent, 'detail přihlášky, záložka Faktura a platby se zálohou');
  });

  await test.step('doplatek 3 000 Kč: faktura je „Uhrazeno“, rodič dostane potvrzení, blok „Jak zaplatit“ zmizí', async () => {
    await invoiceRow().getByTitle('Zaznamenat platbu').click();
    const modal = org.locator('[data-inv-payment-modal]');
    await expect(modal.getByPlaceholder('Zadejte částku')).toHaveValue(/^3000/);
    await expect(modal.locator('[data-payment-history-item]')).toHaveCount(1);
    const mailsBefore = await countMails(request, parentSession.email);
    await modal.getByRole('button', { name: 'Zaznamenat platbu' }).click();
    await expect(toast(org, 'Platba byla zaznamenána.', 'success')).toBeVisible();
    await expect(invoiceRow()).toContainText('Uhrazeno');
    await expect(invoiceRow().locator('[data-invoice-remaining]')).toHaveCount(0);
    expect((await waitForNewMail(request, parentSession.email, mailsBefore)).Subject, 'potvrzení i doplatku')
      .toBe(`Platba přijata – ${campName}`);

    await parent.reload();
    await waitForAppReady(parent);
    await parent.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Faktura a platby/ }).click();
    await expect(parentInvoice()).toContainText('Uhrazeno');
    await expect(parentInvoice().locator('[data-how-to-pay]')).toHaveCount(0);
    await expect(parentInvoice().locator('[data-qr-code]')).toHaveCount(0);
  });

  await test.step('vrácení doplatku dialogem s výběrem platby: faktura je zase „Částečně uhrazeno“, rodič dostane e-mail', async () => {
    await openInvoiceMenu(invoiceRow());
    await invoiceRow().locator('[data-inv-refund-btn]').click();
    const dialog = org.getByRole('dialog', { name: 'Zaznamenat vrácení platby' });
    await expect(dialog.locator('[data-refund-summary]')).toContainText(`Faktura ${invoiceNumber}`);
    // Dvě uhrazené platby: předvybraná je nejnovější (doplatek 3 000 Kč).
    const options = dialog.locator('[data-refund-payments] input[type=radio]');
    await expect(options).toHaveCount(2);
    await expect(options.nth(1)).toBeChecked();
    await expect(dialog.locator('[data-refund-payments]')).toContainText(/3\s000,00\s*Kč/);
    await dialog.getByLabel(/^Důvod vrácení/).fill('Storno účasti ze zdravotních důvodů.');
    await dialog.locator('[data-refund-confirm]').click();
    await expect(toast(org, 'Vrácení platby bylo zaznamenáno.', 'success')).toBeVisible();
    await expect(invoiceRow()).toContainText('Částečně uhrazeno');
    await expect(invoiceRow().locator('[data-invoice-remaining]')).toHaveText(/zbývá 3\s000,00\s*Kč/);
    await openInvoiceMenu(invoiceRow());
    await expect(invoiceRow().locator('[data-inv-refund-btn]'), 'záloha jde vrátit dál').toHaveCount(1);
    await closeInvoiceMenu(invoiceRow());
    const mail = await waitForMail(request, parentSession.email, 'Platba vrácena');
    expect(mail.Subject).toBe(`Platba vrácena – ${campName}`);
    expect(mail.Text).toContain('Storno účasti ze zdravotních důvodů.');

    await parent.reload();
    await waitForAppReady(parent);
    await parent.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Faktura a platby/ }).click();
    await expect(parentInvoice()).toContainText('Částečně uhrazeno');
    await expect(parentInvoice().locator('[data-how-to-pay] [data-pay-amount]')).toHaveText(/^3\s000,00\s*Kč$/);
  });

  problems.assertClean();
  parentProblems.assertClean();
  await parentContext.close();
});
