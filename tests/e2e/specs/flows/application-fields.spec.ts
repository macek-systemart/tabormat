import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { addDraftQuestion, applicationField, nextCampStep, setFieldMode } from '../../support/campForm';
import { expect, test } from '../../support/fixtures';
import { scrollsBelowContent } from '../../support/screenChecks';
import { waitForMail } from '../../support/mailpit';
import { waitForAppReady } from '../../support/ready';
import { captureDownload, isoDate, toast } from '../../support/ui';
import { checkAllConsents, confirmSubmission, fillChild, fillGuardian, next, submitWizard } from '../../support/wizard';

// Pole přihlášky podle akce (docs/FEATURES.md „Pole přihlášky podle akce“): pořadatel v kroku „Přihláška“ vypne vše kromě jména a přidá
// vlastní otázky, taková přihláška projde až po fakturu; akce ve výchozím nastavení se ptá jako verze 1.0.0; a změna nastavení během
// vyplňování rodiče dovede k poli, které přibylo.

/** Všechna vestavěná pole a sekce, které jdou vypnout; pole zástupců zmizí se sekcí. */
const SWITCHABLE = [
  'child.dateOfBirth', 'child.gender', 'child.nationality', 'child.birthNumber', 'child.insurance', 'child.healthRestrictions', 'guardian1', 'guardian2', 'parentNote',
];
const QUESTIONS = { text: 'Přezdívka na akci', select: 'Velikost trička', checkbox: 'Umí plavat' };

const campTab = (page: Page, name: string) => page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: new RegExp(name) });
/** Popisky polí kroku průvodce tak, jak jsou vidět; povinné mají hvězdičku. */
const labels = async (page: Page, scope: string) =>
  (await page.locator(`${scope} label`).allInnerTexts()).map((text) => text.replace(/\s+/g, ' ').replace(/ ?\*$/, '*').trim()).filter((text) => text !== '');

async function open(page: Page, path: string) {
  await page.goto(path);
  await waitForAppReady(page);
}

async function approve(page: Page) {
  await page.locator('select').filter({ has: page.locator('option', { hasText: 'Změnit stav...' }) }).selectOption('Approved');
  await page.getByRole('dialog', { name: 'Potvrzení změny stavu' }).getByRole('button', { name: 'Potvrdit' }).click();
  await expect(toast(page, 'Přihláška schválena')).toBeVisible();
}

/** Vystaví fakturu v záložce Faktury a stáhne její PDF. */
async function issueInvoice(page: Page, campId: string, applicationId: string, child: string, amount: RegExp) {
  await open(page, `/organizer/camps/${campId}?tab=invoices`);
  await page.locator('[data-inv-generate-btn]').click();
  const modal = page.locator('[data-inv-generate-modal]');
  await modal.getByLabel('Účastník').selectOption(applicationId);
  await modal.getByRole('button', { name: 'Vygenerovat', exact: true }).click();
  await expect(toast(page, /Faktura \d+ byla vystavena\./)).toBeVisible();
  const row = page.locator('[data-invoice-id]').filter({ hasText: child });
  await expect(row).toContainText('Vygenerovaná');
  await expect(row).toContainText(amount);
}

test.describe('pole přihlášky podle akce', () => {
  test('akce, která chce jen jméno a tři vlastní otázky: založení → přihláška → schválení → faktura', async ({ page, problems, request }) => {
    test.slow(); // celá cesta dvou rolí
    const org = await api.seedOrganizerReadyToOpen(request);
    const parent = await api.registerParent(request);
    const name = api.e2eName('Jen jméno');
    const child = api.newChild();
    const fullName = `${child.firstName} ${child.lastName}`;
    let campId = '';
    let applicationId = '';

    await test.step('pořadatel v průvodci vypne všechna pole a přidá tři otázky; přepínání kroků je nezahodí', async () => {
      await useSession(page, org);
      await open(page, '/organizer/camps/create');
      await page.getByLabel(/^Název tábora/).fill(name);
      await nextCampStep(page, 'Termíny a logistika');
      await page.getByLabel(/^Datum zahájení/).fill(isoDate(new Date(Date.now() + 40 * 864e5)));
      await page.getByLabel(/^Datum ukončení/).fill(isoDate(new Date(Date.now() + 42 * 864e5)));
      await page.getByLabel(/^Místo konání/).fill('Brno, Lužánky');
      await nextCampStep(page, 'Publikum a kapacita');
      await page.getByLabel(/^Kapacita/).fill('20');
      await page.getByLabel(/^Kapacita/).press('Tab');
      await nextCampStep(page, 'Přihláška');

      for (const key of ['child.firstName', 'child.lastName', 'account.email']) {
        await expect(applicationField(page, key).locator('[data-field-locked]')).toHaveText(/Vždy povinné/);
      }
      // Skrytý zástupce odebere řádky nad druhým zástupcem, jehož volba musí zůstat vybraná.
      await setFieldMode(page, 'guardian1', 'Skryté');
      await expect(applicationField(page, 'guardian2').getByRole('radio', { name: 'Nepovinné', exact: true })).toBeChecked();
      // Nejdelší krok průvodce: skryté texty pro čtečku v něm nesmí prodloužit stránku pod její obsah.
      expect(await scrollsBelowContent(page)).toBeLessThanOrEqual(1);
      for (const key of SWITCHABLE) await setFieldMode(page, key, 'Skryté');
      await expect(applicationField(page, 'guardian1.phone')).toHaveCount(0);
      await expect(applicationField(page, 'guardian1').locator('[data-field-hint]')).toContainText('patří účtu rodiče');
      await expect(applicationField(page, 'child.dateOfBirth').locator('[data-field-hint]')).toContainText('nekontroluje věkové omezení');

      await addDraftQuestion(page, { type: 'Checkbox', label: QUESTIONS.checkbox });
      await addDraftQuestion(page, { type: 'ShortText', label: QUESTIONS.text, isRequired: true });
      await addDraftQuestion(page, { type: 'Select', label: QUESTIONS.select, isRequired: true, options: ['S', 'M'] });
      const rows = page.locator('[data-custom-field-drafts] [data-field-row]');
      await rows.filter({ hasText: QUESTIONS.checkbox }).locator('[data-move-down]').click();
      await expect(rows).toContainText([QUESTIONS.text, QUESTIONS.checkbox, QUESTIONS.select]);

      await page.getByRole('button', { name: 'Zpět', exact: true }).click();
      await nextCampStep(page, 'Přihláška');
      await expect(rows).toContainText([QUESTIONS.text, QUESTIONS.checkbox, QUESTIONS.select]);
      await expect(applicationField(page, 'guardian1').getByRole('radio', { name: 'Skryté', exact: true })).toBeChecked();

      await nextCampStep(page, 'Cena');
      await page.getByLabel(/^Cena/).fill('1500');
      await page.getByLabel(/^Cena/).press('Tab');
      await page.getByRole('button', { name: 'Vytvořit tábor', exact: true }).click();
      await expect(page).toHaveURL(/\/organizer\/camps\/[0-9a-f-]{36}$/);
      campId = page.url().split('/').pop()!;

      const camp = await (await api.call(request, 'GET', `/api/camps/${campId}`, { session: org })).json();
      for (const key of SWITCHABLE) expect(camp.fieldSettings[key], key).toBe('Hidden');
      const fields = (await (await api.call(request, 'GET', `/api/camps/${campId}/custom-fields`, { session: org })).json()) as Array<{ label: string; sortOrder: number }>;
      expect(fields.sort((a, b) => a.sortOrder - b.sortOrder).map((f) => f.label)).toEqual([QUESTIONS.text, QUESTIONS.checkbox, QUESTIONS.select]);
      await api.openRegistration(request, org, campId);
    });

    await test.step('rodič vyplní jen jméno a otázky: krok zástupců není a kontrola nemá prázdné řádky', async () => {
      await useSession(page, parent);
      await open(page, `/parent/camps/${campId}/apply`);
      const step = page.locator('[data-step="child-info"]');
      await expect(step).toBeVisible();
      expect(await labels(page, '[data-step="child-info"]')).toEqual(['Jméno*', 'Příjmení*']);
      await step.getByLabel(/^Jméno/).fill(child.firstName);
      await step.getByLabel(/^Příjmení/).fill(child.lastName);
      await next(page);

      await expect(page.getByRole('heading', { level: 1, name: 'Doplňující údaje' })).toBeVisible();
      const question = (label: string) => page.locator('article[data-custom-field-id]').filter({ hasText: label });
      await question(QUESTIONS.text).getByLabel(/^Přezdívka/).fill('Tomík');
      await question(QUESTIONS.checkbox).getByLabel(/^Umí plavat/).check();
      await question(QUESTIONS.select).getByLabel(/^Velikost/).selectOption({ label: 'M' });
      await next(page);

      await checkAllConsents(page, { terms: false });
      await expect(page.getByLabel(/^Poznámka/)).toHaveCount(0);
      await next(page);

      await expect(page.locator('[data-review-section="child-info"]')).toContainText(fullName);
      await expect(page.locator('[data-review-section="child-info"]')).not.toContainText(/Datum narození|Pohlaví|Rodné číslo|pojišťovna|omezení|—/);
      await expect(page.locator('[data-review-section="guardians"]')).toHaveCount(0);
      await expect(page.locator('[data-review-section="custom-fields"]')).toContainText('Tomík');
      applicationId = await submitWizard(page);
      const mail = await waitForMail(request, parent.email, 'Přihláška přijata ke zpracování');
      expect(mail.Text).not.toMatch(/Dobrý den\s+,/);
    });

    await test.step('pořadatel v seznamu a v detailu nevidí prázdná pole, přihlášku schválí a vystaví fakturu', async () => {
      await useSession(page, org);
      await open(page, `/organizer/camps/${campId}?tab=participants`);
      const table = page.locator('[data-participants-table]');
      await expect(table).toContainText(child.lastName);
      await expect(table.locator('thead')).not.toContainText(/Věk|Pohlaví/);

      await open(page, `/organizer/camps/${campId}/participants/${applicationId}`);
      await expect(page.getByRole('heading', { level: 1, name: fullName })).toBeVisible();
      await expect(page.locator('main')).not.toContainText(/Datum narození|Rodné číslo|Zdravotní pojišťovna/);
      await campTab(page, 'Zákonní zástupci').click();
      await expect(page.locator('[data-account-contact]')).toContainText('Přihláška se na zákonné zástupce neptá.');
      await expect(page.locator('[data-account-contact]')).toContainText(parent.email);
      await campTab(page, 'Vlastní pole').click();
      await expect(page.getByText('Tomík', { exact: true })).toBeVisible();

      await approve(page);
      await issueInvoice(page, campId, applicationId, child.lastName, /1\s500,00\s*Kč/);
    });

    await test.step('rodič v detailu vidí fakturu s PDF a záložka Změny nenabízí prázdný formulář', async () => {
      const invoice = (await (await api.call(request, 'GET', `/api/applications/${applicationId}`, { session: org })).json()).invoice;
      await api.call(request, 'POST', `/api/invoices/${invoice.id}/send`, { session: org, data: {} });
      await waitForMail(request, parent.email, 'Faktura');

      await useSession(page, parent);
      await open(page, `/parent/applications/${applicationId}?tab=changes`);
      await expect(page.locator('[data-changes-nothing]')).toBeVisible();
      await expect(page.locator('[data-changes-guardians], [data-save-changes]')).toHaveCount(0);
      await campTab(page, 'Faktura').click();
      const pdf = await captureDownload(page, /\/api\/invoices\/[^/]+\/file/i, () => page.locator('[data-download-invoice]').click());
      expect(pdf.body.subarray(0, 5).toString('latin1')).toBe('%PDF-');
    });
    problems.assertClean();
  });

  test('akce ve výchozím nastavení se ptá na totéž jako verze 1.0.0 a projde až po fakturu', async ({ page, problems, request }) => {
    test.slow(); // celá cesta dvou rolí
    const org = await api.seedOrganizerReadyToOpen(request);
    const parent = await api.registerParent(request);
    const child = api.newChild();
    // Bez requireBirthNumber i fieldSettings: klient, který o nastavení polí nic neví.
    const camp = await api.createCamp(request, org, { requireBirthNumber: undefined });
    await api.openRegistration(request, org, camp.campId);

    await useSession(page, parent);
    await open(page, `/parent/camps/${camp.campId}/apply`);
    await expect(page.locator('[data-step="child-info"]')).toBeVisible();
    expect(await labels(page, '[data-step="child-info"]')).toEqual([
      'Jméno*', 'Příjmení*', 'Pohlaví*', 'Státní občanství*', 'Rodné číslo*', 'Datum narození*', 'Zdravotní pojišťovna*', 'Zdravotní omezení',
    ]);
    await fillChild(page, child);
    await next(page);
    await expect(page.locator('[data-primary-guardian]')).toBeVisible();
    expect(await labels(page, '[data-primary-guardian]')).toEqual(['Jméno*', 'Příjmení*', 'Vztah k dítěti*', 'E-mail*', 'Telefon*', 'Adresa']);
    await page.getByLabel('Přidat druhého zákonného zástupce').check();
    await expect(page.locator('[data-secondary-guardian]')).toBeVisible();
    expect(await labels(page, '[data-secondary-guardian]')).toEqual(['Jméno*', 'Příjmení*', 'Vztah k dítěti*', 'E-mail*', 'Telefon*', 'Adresa']);
    await page.getByLabel('Přidat druhého zákonného zástupce').uncheck();
    await fillGuardian(page, parent);
    await next(page);
    await checkAllConsents(page);
    await expect(page.getByLabel(/^Poznámka/)).toBeVisible();
    await next(page);
    await expect(page.locator('[data-review-section="guardians"]')).toContainText('Jana Nováková');
    const applicationId = await submitWizard(page);

    await useSession(page, org);
    await open(page, `/organizer/camps/${camp.campId}?tab=participants`);
    await expect(page.locator('[data-participants-table] thead')).toContainText(/Věk[\s\S]*Pohlaví/);
    await open(page, `/organizer/camps/${camp.campId}/participants/${applicationId}`);
    await expect(page.getByText(child.birthNumber)).toBeVisible();
    await expect(page.getByText('15.06.2015')).toBeVisible();
    await approve(page);
    await issueInvoice(page, camp.campId, applicationId, child.lastName, /4\s500,00\s*Kč/);
    problems.assertClean();
  });

  test('pořadatel přidá povinné pole, zatímco rodič vyplňuje: odeslání ho dovede k poli, nic vyplněného nezmizí', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const parent = await api.registerParent(request);
    const child = api.newChild();
    const hidden = { 'child.dateOfBirth': 'Hidden', 'child.gender': 'Hidden', 'child.birthNumber': 'Hidden', 'child.insurance': 'Hidden', guardian1: 'Hidden', guardian2: 'Hidden' };
    const camp = await api.createCamp(request, org, { requireBirthNumber: undefined, fieldSettings: hidden });
    await api.openRegistration(request, org, camp.campId);

    await useSession(page, parent);
    await open(page, `/parent/camps/${camp.campId}/apply`);
    const step = page.locator('[data-step="child-info"]');
    await step.getByLabel(/^Jméno/).fill(child.firstName);
    await step.getByLabel(/^Příjmení/).fill(child.lastName);
    await next(page);
    await checkAllConsents(page);
    await next(page);
    await expect(page.getByRole('heading', { level: 1, name: 'Kontrola a odeslání' })).toBeVisible();

    const { name, startDate, endDate, capacity, price, currency, termsEnabled, termsText } = await (
      await api.call(request, 'GET', `/api/camps/${camp.campId}`, { session: org })
    ).json();
    await api.call(request, 'PUT', `/api/camps/${camp.campId}`, {
      session: org,
      data: { name, startDate, endDate, capacity, price, currency, termsEnabled, termsText, fieldSettings: { ...hidden, 'child.healthRestrictions': 'Required' } },
    });

    // Server odeslání odmítne, protože pole mezitím přibylo: záměrná 400.
    problems.allowStatus('/api/applications/', 400);
    await confirmSubmission(page);
    await expect(page.locator('[data-questions-changed]')).toContainText('Pořadatel mezitím změnil');
    await expect(page.locator('[data-questions-changed]')).toBeFocused();
    await expect(step).toBeVisible();
    await expect(step.getByLabel(/^Jméno/)).toHaveValue(child.firstName);
    await expect(step.getByLabel(/^Zdravotní omezení/)).toHaveAttribute('aria-invalid', 'true');
    await step.getByLabel(/^Zdravotní omezení/).fill('Bez omezení.');
    await next(page);
    await expect(page.getByRole('heading', { level: 1, name: 'Souhlasy' })).toBeVisible();
    await next(page);
    await submitWizard(page);
    problems.assertClean();
  });
});
