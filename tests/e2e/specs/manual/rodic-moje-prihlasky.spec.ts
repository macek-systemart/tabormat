import { expect, test } from '@playwright/test';
import { call, minimalPdf } from '../../support/api';
import { E2E } from '../../support/env';
import { openDemo, shot } from '../../support/manual';
import { onPicture, PHONE, SAMPLE } from '../../support/manualMain';
import { blur, EVENTS, sendApplication } from '../../support/manualOrganizer';
import { openSampleApplication, parentDemo } from '../../support/manualParent';
import { waitForAppReady } from '../../support/ready';

const CHILD = { firstName: 'Matěj', lastName: 'Svoboda' };
const GUARDIAN = { firstName: 'Jana', lastName: 'Svobodová' };

test('moje přihlášky: seznam, děti a nabídka místa', async ({ page, request }) => {
  await openDemo(page, request, 'rodic3@tabormat.test', '/parent/applications');
  await shot(page, 'rodic-prihlasky');
  await openDemo(page, request, 'rodic2@tabormat.test', '/parent/children');
  const edit = page.getByRole('button', { name: 'Upravit profil' }).first();
  if (!(await edit.isVisible())) {
    await page.getByRole('button', { name: 'Uložit dítě z této přihlášky' }).first().click();
    await page.getByRole('dialog').getByRole('button', { name: 'Vytvořit profil' }).click();
  }
  await expect(edit).toBeVisible();
  await blur(page);
  await shot(page, 'rodic-deti', { mark: edit });
  await openSampleApplication(page, request, 'rodic6@tabormat.test', EVENTS.trip);
  await shot(page, 'rodic-nabidka', { of: page.locator('[data-application-header]'), mark: page.locator('[data-next-step-actions]') });
});

test('moje přihlášky: schválená přihláška', async ({ page, request }) => {
  const { organizer, parent, campId, open } = await parentDemo(page, request);
  const applicationId = await sendApplication(request, parent, campId, CHILD, GUARDIAN);
  const api = (path: string) => `${E2E.demoUrl}/api/${path}`;
  await call(request, 'PATCH', api(`applications/${applicationId}/status`), { session: organizer, data: { newStatus: 'Approved' } });
  const invoice = await call(request, 'POST', api(`applications/${applicationId}/invoices/generate`), { session: organizer, data: {} });
  const { invoiceId } = (await invoice.json()) as { invoiceId: string };
  await call(request, 'POST', api(`invoices/${invoiceId}/send`), { session: organizer, data: {} });
  const detail = `/parent/applications/${applicationId}`;

  await page.setViewportSize({ width: 1200, height: 900 });
  await open(detail);
  await onPicture(page, { [parent.email]: SAMPLE.parent });
  await shot(page, 'rodic-detail', { mark: page.locator('[data-next-step]') });

  await page.getByRole('tab', { name: 'Vyplněná přihláška' }).click();
  const download = page.locator('[data-download-parent-form]');
  await expect(download).toBeVisible();
  await shot(page, 'rodic-vyplnena', { of: download.locator('..'), mark: download });

  const instructions = api(`camps/${campId}/parent-info`);
  await call(request, 'PUT', instructions, {
    session: organizer, data: { html: '<p>Sraz je v sobotu v 9 hodin u hlavního vchodu na nádraží. Batoh označte jménem dítěte.</p>' },
  });
  await call(request, 'POST', `${instructions}/attachments`, {
    session: organizer, multipart: { file: { name: 'Seznam věcí.pdf', mimeType: 'application/pdf', buffer: minimalPdf('Seznam') } },
  });
  await page.getByRole('tab', { name: 'Pokyny pořadatelů' }).click();
  await expect(page.locator('[data-parent-info-files]')).toContainText('Seznam věcí.pdf');
  await shot(page, 'rodic-pokyny', { of: page.locator('[data-event-info]'), mark: page.locator('[data-parent-info-download]') });

  await page.getByRole('tab', { name: 'Faktura a platby' }).click();
  await waitForAppReady(page);
  await shot(page, 'rodic-platba', { of: page.locator('[data-how-to-pay]'), mark: page.locator('[data-qr-code]') });

  await page.locator('[data-cancel-application]').click();
  await shot(page, 'rodic-zruseni', { of: page.locator('[data-modal-panel]') });
  await page.getByRole('dialog').getByRole('button', { name: 'Ne', exact: true }).click();

  await page.setViewportSize(PHONE);
  await page.getByRole('tab', { name: 'Dokumenty' }).click();
  await waitForAppReady(page);
  const rules = page.locator('[data-required-document-id]').filter({ hasText: 'Podepsaný řád výpravy' });
  await shot(page, 'rodic-dokument', { of: rules, mark: rules.locator('[data-upload-required-document-id]') });
  await page.setViewportSize({ width: 1200, height: 900 });
  await page.locator('[data-add-file]').click();
  await page.locator('[data-add-file-form] input[type=file]').setInputFiles({ name: 'potvrzeni-pro-zamestnavatele.pdf', mimeType: 'application/pdf', buffer: minimalPdf('Potvrzeni') });
  await expect(page.locator('[data-file-id]')).toBeVisible();
  await blur(page);
  await shot(page, 'rodic-soubory', { of: page.locator('[data-application-files]'), mark: page.locator('[data-add-file]') });
});

test('moje přihlášky: změny po odeslání', async ({ page, request }) => {
  const { organizer, parent, campId, open } = await parentDemo(page, request);
  const applicationId = await sendApplication(request, parent, campId, CHILD, GUARDIAN);
  await page.setViewportSize({ width: 1200, height: 1400 });
  await open(`/parent/applications/${applicationId}?tab=changes`);
  const tab = page.locator('[data-tab-content="changes"]');
  const phone = tab.getByLabel(/^Telefon/).first();
  await phone.fill('+420 000 111 444');
  await blur(page);
  await onPicture(page, { [parent.email]: SAMPLE.parent });
  await shot(page, 'rodic-zmeny', { of: tab.locator('[data-changes-guardians]'), mark: phone });

  await page.locator('[data-add-person]').click();
  const person = page.locator('[data-logistics-person]');
  await person.getByLabel('Jméno a příjmení').fill('Marie Svobodová');
  await person.getByLabel('Vztah k dítěti').fill('babička');
  await person.getByLabel('Telefon').fill('+420 000 111 333');
  await blur(page);
  await shot(page, 'rodic-vyzvednuti', { of: page.locator('[data-logistics-card]'), mark: page.locator('[data-logistics-persons]') });

  await page.locator('[data-open-early-pickup]').click();
  const pickup = page.locator('[data-early-pickup]');
  const last = new Date(Date.now() + 93 * 864e5).toISOString().slice(0, 10);
  await pickup.getByLabel(/^Den vyzvednutí/).fill(last);
  await pickup.getByLabel(/^Hodina vyzvednutí/).fill('15:00');
  await pickup.getByLabel(/^Důvod/).fill('Jedeme na rodinnou oslavu.');
  await blur(page);
  await shot(page, 'rodic-drive', { of: pickup, mark: page.locator('[data-send-early-pickup]') });

  await page.locator('[data-open-change-request]').click();
  const form = page.locator('[data-change-request-card]');
  await form.getByLabel('Příjmení').fill('Svoboda Novák');
  await form.getByLabel(/^Vysvětlení/).fill('V přihlášce chybí druhé příjmení.');
  await blur(page);
  await shot(page, 'rodic-oprava', { of: form, mark: page.locator('[data-send-change-request]') });

  await call(request, 'PATCH', `${E2E.demoUrl}/api/applications/${applicationId}/status`, {
    session: organizer,
    data: { newStatus: 'PendingCompletion', completionMessage: 'Doplňte prosím telefon na druhého zástupce, ať máme komu volat.' },
  });
  await open(`/parent/applications/${applicationId}`);
  await onPicture(page, { [parent.email]: SAMPLE.parent });
  await shot(page, 'rodic-doplneni', { of: page.locator('[data-application-header]'), mark: page.locator('[data-next-step-action]') });
});
