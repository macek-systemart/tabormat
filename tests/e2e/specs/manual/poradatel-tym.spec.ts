import { expect, test } from '@playwright/test';
import { registerOrganizer } from '../../support/api';
import { E2E, uniqueEmail } from '../../support/env';
import { waitForMail } from '../../support/mailpit';
import { shot } from '../../support/manual';
import { onPicture, openMain, SAMPLE } from '../../support/manualMain';
import { blur } from '../../support/manualOrganizer';

test('tým: pozvání vedoucího a přijetí pozvánky', async ({ browser, page, request }) => {
  // Demo pozvánky neposílá. Odkaz pro nového člena přijde do Mailpitu hlavní instance.
  const owner = await registerOrganizer(request, { organizationName: SAMPLE.organization });
  const email = uniqueEmail('leader');
  const addresses = { [owner.email]: SAMPLE.organizer, [email]: 'vedouci@tabormat.test' };
  await page.setViewportSize({ width: 1200, height: 1100 });
  await openMain(page, '/organizer/team', owner);
  const team = page.locator('[data-team-page]');
  await team.getByLabel(/^E-mail/).fill(email);
  await team.getByRole('radio', { name: /^Vedoucí/ }).check();
  await team.getByRole('button', { name: 'Odeslat pozvánku' }).click();
  const invitation = team.locator('[data-team-invitation]');
  await expect(invitation).toBeVisible();
  await blur(page);
  await onPicture(page, addresses);
  await shot(page, 'poradatel-tym', { of: team, mark: invitation });

  const mail = await waitForMail(request, email);
  const link = /href="([^"]*\/auth\/accept-invitation#[^"]+)"/.exec(mail.HTML)?.[1];
  expect(link?.startsWith(`${E2E.appUrl}/auth/accept-invitation#`), 'pozvánka vede do aplikace').toBe(true);

  // Vlastní kontext: pozvaný nesmí zdědit přihlášení majitele.
  const guest = await browser.newPage();
  try {
    await openMain(guest, link!.slice(E2E.appUrl.length).replace(/&amp;/g, '&'));
    const form = guest.locator('[data-team-accept]');
    await form.getByLabel(/^Jméno a příjmení/).fill('Jana Lesní');
    await form.getByLabel(/^Nové heslo/).fill(E2E.password);
    await form.getByLabel(/^Potvrzení hesla/).fill(E2E.password);
    await blur(guest);
    await onPicture(guest, addresses);
    await shot(guest, 'poradatel-tym-prijeti', { of: form, mark: form.locator('button[type=submit]') });
  } finally {
    await guest.close();
  }
});
