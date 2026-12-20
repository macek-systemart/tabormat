import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { uniqueEmail } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { countMailsWithSubject, expectOrganizerSender, messageIdOf, waitForMail } from '../../support/mailpit';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';
import { fillChild, next } from '../../support/wizard';

test('profil doplní prvního zástupce nové přihlášky, nikoli jeho přihlašovací adresu', async ({ page, request }) => {
  const parent = await api.registerParent(request);
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  await useSession(page, parent);
  await page.goto('/parent/camps');
  await waitForAppReady(page);
  await page.locator('[data-profile-invitation] a').click();
  const profile = page.locator('[data-parent-profile]');
  await expect(profile.getByRole('heading', { name: 'Profil rodiče' })).toBeInViewport();
  await profile.getByLabel('Jméno', { exact: true }).fill('Jana');
  await profile.getByLabel('Příjmení').fill('Nová');
  await profile.getByLabel('Telefon').fill('777123456');
  await profile.getByLabel('Adresa').fill('Lesní 18');
  await profile.getByLabel('Vztah k dítěti').selectOption('Mother');
  await profile.getByLabel('Automaticky vyplnit jako zákonného zástupce').check();
  await profile.locator('[data-save-profile]').click();
  await expect(toast(page, 'Profil rodiče je uložený.', 'success')).toBeVisible();
  await expect(profile.locator('[data-save-profile]')).toBeFocused();

  await page.goto(`/parent/camps/${camp.campId}/apply`);
  await waitForAppReady(page);
  await fillChild(page, api.newChild());
  await next(page);
  const guardian = page.locator('[data-primary-guardian]');
  await expect(guardian.getByLabel(/^Jméno/)).toHaveValue('Jana');
  await expect(guardian.getByLabel(/^Příjmení/)).toHaveValue('Nová');
  await expect(guardian.getByLabel(/^Telefon/)).toHaveValue('777123456');
  await expect(guardian.getByLabel(/^Adresa/)).toHaveValue('Lesní 18');
  await expect(guardian.getByLabel(/^Vztah k dítěti/)).toHaveValue('Mother');
  await expect(guardian.getByLabel(/^E-mail/)).toHaveValue(parent.email);
  await expect(guardian.getByLabel(/^E-mail/)).toBeDisabled();
  await guardian.getByLabel(/^Jméno/).fill('Jitka');
  const current = await api.call(request, 'GET', '/api/account/profile', { session: parent });
  expect((await current.json()).profile.firstName).toBe('Jana');
});

test('ověřená pošta: dvě děti, jeden příjemce, samostatná kopie i s přílohou, potvrzení jen na účet', async ({ page, request }) => {
  const parent = await api.registerParent(request);
  const contact = uniqueEmail('kontakt');
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  await useSession(page, parent);
  await page.goto('/auth/change-password');
  await waitForAppReady(page);
  const settings = page.locator('[data-parent-mail]');
  const copy = settings.getByLabel('Posílat kopie i na přihlašovací e-mail');
  const change = settings.locator('[data-change-contact]');
  await change.click();
  await expect(settings.getByLabel(/^Nový kontaktní e-mail/)).toBeFocused();
  await settings.getByRole('button', { name: 'Zrušit' }).click();
  await expect(change).toBeFocused();
  await change.click();
  await settings.getByLabel(/^Nový kontaktní e-mail/).fill(contact);
  await settings.getByRole('button', { name: 'Poslat ověřovací kód' }).click();
  const verification = await waitForMail(request, contact, 'Ověřte kontaktní e-mail');
  const code = /\b[0-9]{6}\b/.exec(verification.Text || verification.HTML)?.[0];
  expect(code).toBeTruthy();
  await expect(copy).toHaveCount(0);
  await expect(settings.getByLabel(/^Ověřovací kód/)).toBeFocused();
  await settings.getByLabel(/^Ověřovací kód/).fill(code!);
  await settings.getByRole('button', { name: 'Ověřit a nastavit adresu' }).click();
  await expect(copy).not.toBeChecked();
  await api.seedSubmittedApplication(request, camp, parent);
  await api.seedSubmittedApplication(request, camp, parent);
  await waitForMail(request, parent.email, 'Přihláška přijata ke zpracování');

  async function send() {
    const subject = api.e2eName('Pokyny');
    const response = await api.call(request, 'POST', `/api/camps/${camp.campId}/participants/bulk-email`, {
      session: org, expectStatus: 202,
      multipart: {
        subject, body: 'Pokyny pro rodinu',
        attachments: { name: 'pokyny.pdf', mimeType: 'application/pdf', buffer: api.minimalPdf('Pokyny') },
      },
    });
    expect((await response.json()).recipientCount).toBe(1);
    return subject;
  }
  const withoutCopy = await send();
  await waitForMail(request, contact, withoutCopy);
  await copy.check();
  await expect(toast(page, 'Kopie jsou zapnuté.', 'success')).toBeVisible();
  const withCopy = await send();
  const original = await waitForMail(request, contact, withCopy);
  const duplicate = await waitForMail(request, parent.email, withCopy);
  expect(await messageIdOf(request, original)).not.toBe(await messageIdOf(request, duplicate));
  for (const mail of [original, duplicate]) {
    expect(mail.Attachments.map(a => a.FileName)).toContain('pokyny.pdf');
    await expectOrganizerSender(request, mail, { replyTo: org.email, replyToName: org.organizationName });
  }
  expect(await countMailsWithSubject(request, parent.email, withoutCopy)).toBe(0);
  expect(await countMailsWithSubject(request, contact, 'Přihláška přijata ke zpracování')).toBe(0);
  await settings.locator('[data-remove-contact]').click();
  await expect(copy).toHaveCount(0);
  const restored = await send();
  await waitForMail(request, parent.email, restored);
  expect(await countMailsWithSubject(request, contact, restored)).toBe(0);
});
