import type { Dialog } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';
import { checkAllConsents, fillGuardian, next, submitWizard } from '../../support/wizard';

test('Moje děti: výslovné propojení, dvě stejně pojmenované děti a přihláška s kontrolou převzatých údajů', async ({ page, request, problems }) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const source = await api.seedSubmittedApplication(request, await api.seedOpenCamp(request, org));
  const nextCamp = await api.createCamp(request, org);
  await api.addCustomField(request, org, nextCamp.campId, {
    fieldType: 'Select', label: 'Velikost   TRIČKA',
    options: [{ value: 'medium', label: 'M' }, { value: 'large', label: 'L' }],
  });
  const required = await api.addRequiredDocument(request, org, nextCamp.campId, 'Potvrzení pro novou akci');
  await api.openRegistration(request, org, nextCamp.campId);
  await useSession(page, source.parent);
  await page.goto('/parent/children');
  await waitForAppReady(page);
  await page.getByRole('button', { name: 'Uložit dítě z této přihlášky' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('button', { name: 'Vytvořit profil' }).click();
  const edit = page.getByRole('button', { name: 'Upravit profil' });
  await expect(edit).toBeVisible();
  await expect(edit).toBeFocused();
  const editor = page.locator('[data-child-editor]');
  await edit.press('Enter');
  await expect(editor.getByRole('heading')).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(editor.getByLabel(/^Jméno/)).toBeFocused();
  await editor.getByRole('button', { name: 'Zrušit' }).click();
  await expect(edit).toBeFocused();
  await page.getByRole('button', { name: 'Přidat dítě' }).click();
  const fullName = `${source.child.firstName} ${source.child.lastName}`;
  await editor.getByLabel(/^Jméno/).fill(source.child.firstName);
  await editor.getByLabel(/^Příjmení/).fill(source.child.lastName);
  await editor.getByRole('button', { name: 'Uložit profil' }).click();
  await expect(page.locator('[data-child-card]')).toHaveCount(2);

  await page.goto(`/parent/camps/${nextCamp.campId}/apply`);
  await waitForAppReady(page);
  const picker = page.getByLabel('Vybrat dítě');
  await page.getByRole('button', { name: 'Vyplnit ručně' }).click();
  const choose = page.getByRole('button', { name: 'Vybrat dítě' });
  await expect(choose).toBeFocused();
  await choose.press('Enter');
  await expect(picker).toBeFocused();
  await picker.selectOption({ label: fullName });
  await dialog.getByRole('button', { name: 'Použít profil' }).click();
  const child = page.locator('[data-step="child-info"]');
  await expect(page.locator('[data-profile-selected]')).toBeFocused();
  await expect(child.getByLabel(/^Datum narození/)).toHaveValue('');
  await page.getByRole('button', { name: 'Přihlásit jiné dítě' }).click();
  await dialog.getByRole('button', { name: 'Začít novou přihlášku' }).click();
  await expect(child.getByLabel(/^Jméno/)).toHaveValue('');
  await expect(picker).toBeFocused();
  const linkedOption = picker.locator('option').filter({ hasText: /\d{2}\.\d{2}\.\d{4}/ });
  await picker.selectOption({ value: (await linkedOption.getAttribute('value'))! });
  const transfer = dialog.getByRole('checkbox', { name: /^Převzít z přihlášky/ });
  await expect(transfer).not.toBeChecked();
  await transfer.check();
  await dialog.getByRole('button', { name: 'Použít profil' }).click();
  await expect(child.getByLabel(/^Jméno/)).toHaveValue(source.child.firstName);
  await next(page);
  await fillGuardian(page, source.parent);
  await next(page);
  await expect(page.locator('[data-custom-field-input="select"] select')).toHaveValue('medium');
  await next(page);
  await expect(page.locator('[data-consent-processing] input')).not.toBeChecked();
  await checkAllConsents(page);
  await next(page);
  const card = page.locator(`article[data-required-document-id="${required.id}"]`);
  await card.locator('[data-dropzone-input]').setInputFiles({
    name: 'novy.pdf', mimeType: 'application/pdf', buffer: api.minimalPdf('Potvrzeni e2e'),
  });
  await expect(card.locator(`[data-uploaded-document="${required.id}"]`)).toContainText('novy.pdf');
  await next(page);
  const confirm = page.locator('[data-profile-confirmation] input');
  await expect(confirm).not.toBeChecked();
  await expect(page.locator('[data-wizard-next]')).toBeDisabled();
  await confirm.check();
  const id = await submitWizard(page);
  expect(id).not.toBe(source.applicationId);
  await expect(page.locator('[data-submit-success] h1')).toBeFocused();
  await page.goto('/parent/children');
  await waitForAppReady(page);
  await expect(page.locator('[data-child-card]').filter({ has: page.locator(`[data-application-id="${source.applicationId}"]`) }).locator('[data-child-application]')).toHaveCount(2);
  problems.assertClean();
});

test('Smazaný profil: obnovený koncept uchová údaje a před odesláním vyžaduje kontrolu', async ({ page, request, problems }) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.createCamp(request, org, {
    requireBirthNumber: false,
    fieldSettings: { 'child.gender': 'Hidden', 'child.insurance': 'Hidden' },
  });
  const document = await api.addRequiredDocument(request, org, camp.campId, 'Potvrzení pro akci', false);
  await api.openRegistration(request, org, camp.campId);
  const parent = await api.registerParent(request);
  const startYear = camp.startDate.getUTCFullYear();
  const birthYear = startYear - 8 - ((startYear - 8) % 4);
  const dateOfBirth = `${birthYear}-02-29`;
  const birthday = new Date(Date.UTC(startYear, 1, startYear % 4 === 0 ? 29 : 28));
  const age = startYear - birthYear - (camp.startDate < birthday ? 1 : 0);
  const profile = await (await api.call(request, 'POST', '/api/parents/me/children', {
    session: parent,
    data: { firstName: 'Eva', lastName: 'Testová', dateOfBirth, gender: 'Female', nationality: 'SK' },
  })).json() as { id: string };
  const draft = await api.createApplication(request, parent, camp.campId);

  await useSession(page, parent);
  await page.goto(`/parent/camps/${camp.campId}/apply?draft=${draft}`);
  await waitForAppReady(page);
  await page.getByLabel('Vybrat dítě').selectOption(profile.id);
  await page.getByRole('dialog', { name: 'Vybrat dítě' }).getByRole('button', { name: 'Použít profil' }).click();
  const child = page.locator('[data-step="child-info"]');
  await expect(child.getByLabel(/^Datum narození/)).toHaveValue(dateOfBirth);
  await expect(child.getByLabel(/^Pohlaví/)).toHaveCount(0);
  await expect(child.locator('[data-child-age]')).toContainText(`${age} let`);
  await next(page);
  await fillGuardian(page, parent);
  await next(page);
  await checkAllConsents(page);
  await next(page);
  const card = page.locator(`article[data-required-document-id="${document.id}"]`);
  await card.locator('[data-dropzone-input]').setInputFiles({
    name: 'potvrzeni.pdf', mimeType: 'application/pdf', buffer: api.minimalPdf('Potvrzeni e2e'),
  });
  await expect(card.locator(`[data-uploaded-document="${document.id}"]`)).toBeVisible();

  const leave = (dialog: Dialog) => { if (dialog.type() === 'beforeunload') void dialog.accept(); };
  page.on('dialog', leave);
  await page.goto('/parent/children');
  page.off('dialog', leave);
  await waitForAppReady(page);
  await page.getByRole('button', { name: 'Smazat profil' }).click();
  await page.getByRole('dialog', { name: 'Smazat profil dítěte?' }).getByRole('button', { name: 'Smazat profil' }).click();
  await expect(page.getByRole('button', { name: 'Smazat profil' })).toHaveCount(0);
  await page.goto(`/parent/camps/${camp.campId}/apply?draft=${draft}`);
  await waitForAppReady(page);
  await expect(child.getByLabel(/^Jméno/)).toHaveValue('Eva');
  await expect(child.getByLabel(/^Datum narození/)).toHaveValue(dateOfBirth);
  await next(page);
  await fillGuardian(page, parent);
  await next(page);
  await checkAllConsents(page);
  await next(page);
  await expect(card.locator(`[data-uploaded-document="${document.id}"]`)).toBeVisible();
  await next(page);
  const confirm = page.locator('[data-profile-confirmation] input');
  await expect(confirm).not.toBeChecked();
  await expect(page.locator('[data-wizard-next]')).toBeDisabled();
  await confirm.check();
  expect(await submitWizard(page)).toBe(draft);
  problems.assertClean();
});

test('Koncept se souborem: první volba dítěte vyžaduje potvrzení, jiná přihláška soubor nepřebírá', async ({ page, request, problems }) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const parent = await api.registerParent(request);
  await api.call(request, 'POST', '/api/parents/me/children', { session: parent, data: { firstName: 'Eva', lastName: 'Testová' } });
  const id = await api.createApplication(request, parent, camp.campId);
  await api.uploadApplicationDocument(request, parent, id, camp.requiredDocument.id);
  await useSession(page, parent);
  await page.goto(`/parent/camps/${camp.campId}/apply`);
  await waitForAppReady(page);
  await page.getByLabel('Vybrat dítě').selectOption({ label: 'Eva Testová' });
  const dialog = page.getByRole('dialog');
  const files = dialog.getByRole('checkbox', { name: /soubory v konceptu/ });
  await expect(files).toBeVisible();
  await expect(dialog.getByRole('button', { name: 'Použít profil' })).toBeDisabled();
  await files.check();
  await dialog.getByRole('button', { name: 'Použít profil' }).click();
  await page.getByRole('button', { name: 'Přihlásit jiné dítě' }).click();
  await dialog.getByRole('button', { name: 'Začít novou přihlášku' }).click();
  await page.getByLabel('Vybrat dítě').selectOption({ label: 'Eva Testová' });
  await expect(dialog.getByRole('button', { name: 'Použít profil' })).toBeEnabled();
  await expect(files).toHaveCount(0);
  const original = await api.call(request, 'GET', `/api/applications/${id}/documents`, { session: parent });
  expect(await original.json()).toHaveLength(1);
  problems.assertClean();
});
