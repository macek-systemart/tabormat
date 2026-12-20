import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { expectNoHorizontalOverflow } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { isoDate, toast } from '../../support/ui';
import { checkAllConsents, fillGuardian, next, submitWizard } from '../../support/wizard';

// Rodič přes UI, co flow testy nepokrývají: filtry věku a termínu v katalogu, dítě s cizím státním občanstvím bez rodného čísla
// a znovunahrání zamítnutého dokumentu v detailu přihlášky. Běží v projektu mobile-dark (390 px, dotyk, tmavé téma).

const daysFromNow = (days: number): Date => {
  const d = new Date();
  d.setUTCHours(8, 0, 0, 0);
  d.setUTCDate(d.getUTCDate() + days);
  return d;
};

/**
 * Pole filtrů katalogu reagují na `change`, tedy až po opuštění pole. Na telefonu jsou filtry sbalené za tlačítkem
 * „Filtry“ vedle hledání (B-070): když pole není vidět, rozbalí je.
 */
async function setFilter(page: Page, label: string, value: string) {
  const input = page.getByLabel(label, { exact: true });
  if (!(await input.isVisible())) {
    const toggle = page.locator('[data-catalog-filters-toggle]');
    await expect(toggle).toHaveAttribute('aria-expanded', 'false');
    await toggle.click();
    await expect(toggle).toHaveAttribute('aria-expanded', 'true');
  }
  await input.fill(value);
  await input.blur();
  await waitForAppReady(page);
}

test('katalog: filtry věku a termínu zužují nabídku, kombinují se s hledáním a jdou smazat', async ({ page, problems, request }) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const token = api.uid();
  // Tři tábory jednoho pořadatele s rozdílným věkem i termínem (relativně k dnešku). Hledání podle jedinečné části
  // názvu odděluje je od táborů ostatních testů, které sdílí stejný katalog.
  const specs = [
    { key: 'mladší', minAge: 4, maxAge: 6, from: 40 },
    { key: 'střední', minAge: 9, maxAge: 12, from: 120 },
    { key: 'starší', minAge: 14, maxAge: 17, from: 200 },
  ];
  const camps: Record<string, api.CampSeed> = {};
  for (const s of specs) {
    const camp = await api.createCamp(request, org, {
      name: `e2e-Filtry ${s.key} ${token}`,
      minAge: s.minAge,
      maxAge: s.maxAge,
      startDate: daysFromNow(s.from).toISOString(),
      endDate: daysFromNow(s.from + 7).toISOString(),
    });
    await api.openRegistration(request, org, camp.campId);
    camps[s.key] = camp;
  }
  const parent = await api.registerParent(request);

  const card = (key: string) => page.locator(`[data-camp-id="${camps[key].campId}"]`);
  const expectCards = async (visible: string[]) => {
    for (const s of specs) {
      if (visible.includes(s.key)) await expect(card(s.key), `tábor „${s.key}“ je v nabídce`).toBeVisible();
      else await expect(card(s.key), `tábor „${s.key}“ je odfiltrovaný`).toHaveCount(0);
    }
  };

  await useSession(page, parent);
  await page.goto('/parent/camps');
  await waitForAppReady(page);
  await page.getByRole('textbox', { name: /^Hledat .+\.\.\.$/ }).fill(token);
  await expectCards(['mladší', 'střední', 'starší']);
  // Karta tábora ukazuje jeho věkové rozpětí.
  await expect(card('střední')).toContainText('9 – 12 let');
  await expectNoHorizontalOverflow(page, 'katalog s filtry');

  await test.step('věk: „od“ a „do“ vybírají tábory, jejichž věkové rozpětí se s ním protíná', async () => {
    await setFilter(page, 'Věk od', '10');
    await expectCards(['střední', 'starší']);
    await setFilter(page, 'Věk do', '13');
    await expectCards(['střední']);
    // Na telefonu tlačítko sbalených filtrů říká, kolik jich je nastaveno (věk = jeden filtr s oběma mezemi).
    const filtersToggle = page.locator('[data-catalog-filters-toggle]');
    if (await filtersToggle.isVisible()) await expect(filtersToggle).toHaveText(/Filtry \(1\)/);
    await setFilter(page, 'Věk od', '30');
    await expectCards([]);
    await expect(page.getByText(/neodpovídají zadaným filtrům/)).toBeVisible();
    await page.getByTitle('Vymazat filtry').click();
    await waitForAppReady(page);
    await page.getByRole('textbox', { name: /^Hledat .+\.\.\.$/ }).fill(token);
    await expectCards(['mladší', 'střední', 'starší']);
  });

  await test.step('termín: tábory, které v zadaném období probíhají', async () => {
    await setFilter(page, 'Termín od', isoDate(daysFromNow(100)));
    await expectCards(['střední', 'starší']);
    await setFilter(page, 'Termín do', isoDate(daysFromNow(150)));
    await expectCards(['střední']);
    await setFilter(page, 'Termín od', isoDate(daysFromNow(300)));
    await expectCards([]);
    await page.getByTitle('Vymazat filtry').click();
    await waitForAppReady(page);
    await page.getByRole('textbox', { name: /^Hledat .+\.\.\.$/ }).fill(token);
    await expectCards(['mladší', 'střední', 'starší']);
  });

  await test.step('věk a termín dohromady', async () => {
    await setFilter(page, 'Věk od', '5');
    await setFilter(page, 'Termín do', isoDate(daysFromNow(60)));
    await expectCards(['mladší']);
  });
  problems.assertClean();
});

test('dítě s cizím státním občanstvím nemusí mít rodné číslo: průvodce ho nevyžaduje a datum narození zadá rodič', async ({ page, problems, request }) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org); // tábor s povinným rodným číslem (pro české děti)
  const parent = await api.registerParent(request);
  const child = api.newChild();
  const dob = new Date();
  dob.setUTCFullYear(dob.getUTCFullYear() - 10);

  await useSession(page, parent);
  await page.goto(`/parent/camps/${camp.campId}/apply`);
  await waitForAppReady(page);
  const step = page.locator('[data-step="child-info"]');
  await expect(step.getByRole('heading', { level: 1, name: 'Údaje o dítěti' })).toBeVisible();
  await step.getByLabel(/^Jméno/).fill(child.firstName);
  await step.getByLabel(/^Příjmení/).fill(child.lastName);
  await step.getByLabel(/^Pohlaví/).selectOption('Male');
  await step.getByLabel(/^Zdravotní pojišťovna/).selectOption('other');
  await step.getByLabel(/^Název jiné pojišťovny/).fill('Zahraniční pojišťovna');

  await test.step('české státní občanství rodné číslo vyžaduje', async () => {
    await expect(step.getByLabel(/^Státní občanství/)).toHaveValue('CZ');
    await next(page);
    await expect(step.getByText('Rodné číslo je povinné pro české státní občanství')).toBeVisible();
    await expectNoHorizontalOverflow(page, 'krok Údaje o dítěti s chybami');
  });

  await test.step('ukrajinské státní občanství: rodné číslo je volitelné, datum narození se zadává ručně', async () => {
    await step.getByLabel(/^Státní občanství/).selectOption('UA');
    await expect(step.getByLabel(/^Datum narození/)).toBeEnabled();
    await step.getByLabel(/^Datum narození/).fill(isoDate(dob));
    await step.getByLabel(/^Datum narození/).blur();
    await expect(step.locator('[data-child-age]')).toBeVisible();
    await next(page);
    await expect(page.getByRole('heading', { level: 1, name: 'Zákonní zástupci' })).toBeVisible();
  });

  await fillGuardian(page, parent);
  await next(page);
  await expect(page.getByRole('heading', { level: 1, name: 'Doplňující údaje' })).toBeVisible();
  await page.locator(`article[data-custom-field-id="${camp.tshirtField.id}"]`).first().getByLabel(/^Velikost trička/).selectOption('L');
  await next(page);
  await checkAllConsents(page);
  await next(page);
  await expect(page.getByRole('heading', { level: 1, name: 'Dokumenty' })).toBeVisible();
  await page
    .locator(`article[data-required-document-id="${camp.requiredDocument.id}"] [data-dropzone-input]`)
    .setInputFiles({ name: 'bezinfekcnost.pdf', mimeType: 'application/pdf', buffer: api.minimalPdf('Bezinfekcnost') });
  await expect(page.locator(`[data-uploaded-document="${camp.requiredDocument.id}"]`)).toContainText('bezinfekcnost.pdf');
  await next(page);

  const review = page.locator('[data-review-section="child-info"]');
  await expect(review).toContainText('Ukrajina');
  await expect(review).toContainText('Zahraniční pojišťovna');
  await expect(review.getByText('Rodné číslo')).toHaveCount(0);
  await expectNoHorizontalOverflow(page, 'krok Kontrola a odeslání');
  const applicationId = await submitWizard(page);

  await test.step('pořadatel dostane dítě bez rodného čísla se zadaným datem narození', async () => {
    const stored = await (await api.call(request, 'GET', `/api/applications/${applicationId}/child`, { session: org })).json();
    expect(stored).toMatchObject({ firstName: child.firstName, lastName: child.lastName, nationality: 'UA' });
    expect(stored.healthInsuranceCompanyOther).toBe('Zahraniční pojišťovna');
    expect(stored.birthNumber, 'rodné číslo nebylo zadáno').toBeNull();
    expect(stored.dateOfBirth).toMatch(new RegExp(`^${isoDate(dob)}`));
    const detail = await (await api.call(request, 'GET', `/api/applications/${applicationId}`, { session: org })).json();
    expect(detail.status).toBe('New');
  });
  problems.assertClean();
});

test('zamítnutý dokument rodič znovu nahraje v detailu přihlášky a pořadatel ho dostane ke kontrole', async ({ page, problems, request }) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const application = await api.seedSubmittedApplication(request, camp);
  const documentId = application.uploadedDocumentId!;
  const comment = 'Chybí razítko lékaře.';
  await api.call(request, 'PATCH', `/api/applications/${application.applicationId}/documents/${documentId}/review`, {
    session: org,
    data: { newStatus: 'Rejected', comment },
  });

  await useSession(page, application.parent);
  await page.goto(`/parent/applications/${application.applicationId}`);
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: camp.name })).toBeVisible();
  await page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Dokumenty/ }).click();
  const article = page.locator(`[data-tab-content="documents"] article[data-required-document-id="${camp.requiredDocument.id}"]`);

  await test.step('rodič vidí zamítnutí s komentářem a nabídku nahrát znovu', async () => {
    await expect(article).toContainText('potvrzeni.pdf');
    await expect(article).toContainText('Zamítnuto');
    await expect(article).toContainText(comment);
    await expect(article.locator('[data-doc-not-uploaded]')).toBeVisible();
    await expect(article.getByText('Nahrát znovu')).toBeVisible();
    await expectNoHorizontalOverflow(page, 'detail přihlášky, záložka Dokumenty');
  });

  await test.step('nový soubor nahradí zamítnutý a čeká na kontrolu; znovu už nahrát nejde', async () => {
    await page
      .locator(`[data-upload-required-document-id="${camp.requiredDocument.id}"] [data-dropzone-input]`)
      .setInputFiles({ name: 'bezinfekcnost-opraveno.pdf', mimeType: 'application/pdf', buffer: api.minimalPdf('Opraveno') });
    await expect(toast(page, 'Dokument byl úspěšně nahrán.')).toBeVisible();
    await expect(article).toContainText('bezinfekcnost-opraveno.pdf');
    await expect(article.locator('[data-doc-uploaded]')).toBeVisible();
    await expect(article).not.toContainText(comment);
    await expect(article.locator(`[data-upload-required-document-id]`)).toHaveCount(0);
  });

  await test.step('server eviduje nový dokument ke kontrole a pořadatel ho vidí', async () => {
    const docs = (await (await api.call(request, 'GET', `/api/applications/${application.applicationId}/documents`, { session: org })).json()) as Array<{
      id: string;
      fileName: string;
      status: string;
    }>;
    const latest = docs.find((d) => d.fileName === 'bezinfekcnost-opraveno.pdf');
    expect(latest, 'nový dokument je u přihlášky').toBeTruthy();
    expect(latest!.status).toBe('PendingReview');
    expect(docs.find((d) => d.id === documentId)?.status, 'původní dokument zůstává zamítnutý').toBe('Rejected');
  });
  problems.assertClean();
});
