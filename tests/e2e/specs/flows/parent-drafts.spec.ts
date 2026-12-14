import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { type Session, useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';
import { checkAllConsents, fillChild, fillGuardian, next, submitWizard } from '../../support/wizard';

// Rozpracovaná přihláška rodiče v průvodci: obnovení neodeslaného konceptu a „Začít znovu“ (B-023), odebrání nahraného
// dokumentu konceptu (B-066).

/** Přihlášky rodiče na tábor (nejnovější první), jak je čte průvodce i detail tábora. */
async function myApplications(request: Parameters<typeof api.call>[0], parent: Session, campId: string) {
  const res = await api.call(request, 'GET', `/api/parents/me/applications?campId=${campId}&sortBy=createdAt&pageSize=100`, {
    session: parent,
  });
  return (await res.json()).items as Array<{ applicationId: string; submittedAt: string | null; status: string }>;
}

/**
 * Koncept, jaký zůstane po neúspěšném odeslání: vyplněné kroky a nahraný povinný dokument, neodeslaný. (Průvodce kroky
 * ukládá jen při odeslání, dokument hned při nahrání.)
 */
async function seedDraft(request: Parameters<typeof api.call>[0], camp: api.OpenCamp, parent: Session) {
  const child = api.newChild();
  const draftId = await api.createApplication(request, parent, camp.campId);
  await api.fillApplication(request, parent, draftId, camp, child);
  await api.uploadApplicationDocument(request, parent, draftId, camp.requiredDocument.id, {
    name: 'ulozeny.pdf',
    mimeType: 'application/pdf',
    buffer: api.minimalPdf('Ulozeny dokument'),
  });
  return { draftId, child };
}

/** Průvodce od dítěte po krok Dokumenty (tábor ze seedOpenCamp: jedno povinné pole trička, povinný dokument). */
async function walkToDocuments(page: Page, camp: api.OpenCamp, parent: Session) {
  await fillChild(page, api.newChild());
  await next(page);
  await fillGuardian(page, parent);
  await next(page);
  await expect(page.getByRole('heading', { level: 1, name: 'Doplňující údaje' })).toBeVisible();
  await page.locator(`article[data-custom-field-id="${camp.tshirtField.id}"]`).first().getByLabel(/^Velikost trička/).selectOption('M');
  await next(page);
  await checkAllConsents(page);
  await next(page);
  await expect(page.locator('[data-step="documents"]').getByRole('heading', { level: 1, name: 'Dokumenty' })).toBeVisible();
}

test.describe('rozpracovaná přihláška', () => {
  test('průvodce pokračuje v neodeslaném konceptu: údaje a dokument jsou zpět a odešle se tentýž koncept', async ({
    page,
    problems,
    request,
  }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const parent = await api.registerParent(request);
    const { draftId, child } = await seedDraft(request, camp, parent);

    await useSession(page, parent);
    await page.goto(`/parent/camps/${camp.campId}`);
    await waitForAppReady(page);
    // Detail tábora ví o konceptu: tlačítko v něm pokračuje.
    await expect(page.locator('[data-apply-link]')).toContainText('Pokračovat v přihlášce');
    await page.locator('[data-apply-link]').click();
    await waitForAppReady(page);

    await expect(page.locator('[data-restored-draft]')).toContainText('Pokračujete v rozpracované přihlášce');
    const childStep = page.locator('[data-step="child-info"]');
    await expect(childStep.getByLabel(/^Jméno/)).toHaveValue(child.firstName);
    await expect(childStep.getByLabel(/^Příjmení/)).toHaveValue(child.lastName);
    await next(page);
    await expect(page.locator('[data-primary-guardian]').getByLabel(/^Jméno/)).toHaveValue('Jana');
    await next(page);
    await expect(page.locator(`article[data-custom-field-id="${camp.tshirtField.id}"]`).first().getByLabel(/^Velikost trička/)).toHaveValue('M');
    await next(page);
    // Souhlasy se dávají při odeslání (D-024): rodič je zaškrtne znovu, poznámka zůstala.
    await expect(page.locator('[data-consent-processing] input[type=checkbox]')).not.toBeChecked();
    await expect(page.locator('[data-parent-note]').getByLabel(/^Poznámka rodiče/)).toHaveValue('Poznámka z e2e seedu.');
    await checkAllConsents(page);
    await next(page);
    await expect(page.locator(`[data-uploaded-document="${camp.requiredDocument.id}"]`)).toContainText('ulozeny.pdf');
    await next(page);

    const submittedId = await submitWizard(page);
    expect(submittedId, 'odeslal se obnovený koncept, ne nová přihláška').toBe(draftId);
    const mine = await myApplications(request, parent, camp.campId);
    expect(mine.map((a) => a.applicationId)).toEqual([draftId]);
    expect(mine[0].submittedAt).not.toBeNull();
    problems.assertClean();
  });

  test('„Začít znovu“ koncept po potvrzení smaže i s dokumenty a průvodce začne prázdný', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const parent = await api.registerParent(request);
    const { child } = await seedDraft(request, camp, parent);

    await useSession(page, parent);
    await page.goto(`/parent/camps/${camp.campId}/apply`);
    await waitForAppReady(page);
    const childStep = page.locator('[data-step="child-info"]');
    await expect(childStep.getByLabel(/^Jméno/)).toHaveValue(child.firstName);

    await page.locator('[data-start-over]').click();
    const dialog = page.getByRole('dialog', { name: 'Začít znovu?' });
    await expect(dialog).toContainText('smaže i s nahranými dokumenty');
    await dialog.getByRole('button', { name: 'Smazat a začít znovu' }).click();

    await expect(page.locator('[data-restored-draft]')).toHaveCount(0);
    await expect(childStep.getByLabel(/^Jméno/)).toHaveValue('');
    expect(await myApplications(request, parent, camp.campId), 'koncept je pryč, nezabírá limit rozpracovaných').toEqual([]);
    problems.assertClean();
  });

  test('detail neodeslané přihlášky pokračuje v průvodci právě v ní', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const parent = await api.registerParent(request);
    const older = await seedDraft(request, camp, parent);
    // Novější koncept (jen založený): bez odkazu z detailu by průvodce pokračoval v něm.
    await api.createApplication(request, parent, camp.campId);

    await useSession(page, parent);
    await page.goto(`/parent/applications/${older.draftId}`);
    await waitForAppReady(page);
    await page.locator('[data-draft-reapply]').click();
    await expect(page).toHaveURL(new RegExp(`/parent/camps/${camp.campId}/apply\\?draft=${older.draftId}$`));
    await waitForAppReady(page);

    await expect(page.locator('[data-restored-draft]')).toBeVisible();
    await expect(page.locator('[data-step="child-info"]').getByLabel(/^Jméno/)).toHaveValue(older.child.firstName);
    problems.assertClean();
  });

  test('nahraný dokument jde z konceptu odebrat: soubor zmizí ze serveru a povinný dokument zase chybí', async ({
    page,
    problems,
    request,
  }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const parent = await api.registerParent(request);

    await useSession(page, parent);
    await page.goto(`/parent/camps/${camp.campId}/apply`);
    await waitForAppReady(page);
    await walkToDocuments(page, camp, parent);

    const card = page.locator(`article[data-required-document-id="${camp.requiredDocument.id}"]`);
    await card.locator('input[type=file]').setInputFiles({
      name: 'omylem.pdf',
      mimeType: 'application/pdf',
      buffer: api.minimalPdf('Omylem nahrany dokument'),
    });
    await expect(card.locator(`[data-uploaded-document="${camp.requiredDocument.id}"]`)).toContainText('omylem.pdf');

    // Odebrat: soubor zmizí z konceptu i ze serveru (koncept rodiče = jeho jediná přihláška na tábor).
    await card.getByRole('button', { name: `Odebrat dokument ${camp.requiredDocument.name}` }).click();
    await expect(card.locator('[data-uploaded-document]')).toHaveCount(0);
    await expect(card.getByText('Nahrát dokument')).toBeVisible();
    const mine = await (
      await api.call(request, 'GET', `/api/parents/me/applications?campId=${camp.campId}`, { session: parent })
    ).json();
    expect(mine.items).toHaveLength(1);
    const documents = await (
      await api.call(request, 'GET', `/api/applications/${mine.items[0].applicationId}/documents`, { session: parent })
    ).json();
    expect(documents, 'odebraný dokument na serveru nezůstal').toEqual([]);

    // Povinný dokument zase chybí: „Další“ ho připomene a průvodce zůstane na kroku Dokumenty.
    await next(page);
    await expect(page.getByText(`Dokument „${camp.requiredDocument.name}“ je povinný pro odeslání přihlášky.`)).toBeVisible();

    // Správný soubor jde nahrát znovu.
    await card.locator('input[type=file]').setInputFiles({
      name: 'spravny.pdf',
      mimeType: 'application/pdf',
      buffer: api.minimalPdf('Spravny dokument'),
    });
    await expect(card.locator(`[data-uploaded-document="${camp.requiredDocument.id}"]`)).toContainText('spravny.pdf');
    problems.assertClean();
  });
});
