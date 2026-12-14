import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { deliverToInbox } from '../../support/inbox';
import { seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { allowSandboxFrameNotice } from '../../support/sandboxFrame';

// Pořadatel vidí na stránce Nastavení pošty (`/organizer/mail-settings`) souhrn své pošty (`GET api/organizers/{id}/mail-status`, D-098): zprávy
// ve schránce, poslední příchozí, zpracování příchozí pošty a neodeslané e-maily rodičům; jen počty a stav, nikdy obsah zpráv. Cizí pořadatel ne.

test('pořadatel vidí v Nastavení pošty stav své pošty: počty, zpracování a neodeslané e-maily, bez obsahu zpráv', async ({ page, problems, request }) => {
  // Stránka nese náhled podpisu v sandboxovaném rámu (srcdoc bez skriptů).
  allowSandboxFrameNotice(problems);
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const application = await api.seedSubmittedApplication(request, camp);
  const subject = `e2e-${api.uid()} Soukrome`;
  await deliverToInbox(request, org, { from: application.parent.email, subject, body: 'Dobry den, text, ktery stav pošty neukazuje.' });

  await useSession(page, org);
  await page.goto('/organizer/mail-settings');
  await waitForAppReady(page);
  const card = page.locator('[data-organizer-mail-status]');
  await expect(card.getByRole('heading', { level: 2, name: 'Stav pošty' })).toBeVisible();
  await expect(card.locator('[data-mail-status="messages"] dd')).toContainText('1 nepřečtená');
  await expect(card.locator('[data-mail-status="last-received"] dd')).not.toHaveText('Zatím žádná');
  await expect(card.locator('[data-mail-status="processing"] dd')).toHaveText('Bez potíží');
  await expect(card.locator('[data-mail-status="failed-deliveries"] dd')).toHaveText('0');
  await expect(card).not.toContainText(subject);
  await expect(card.getByRole('link', { name: 'poště' })).toHaveAttribute('href', '/organizer/inbox');

  // Stejný souhrn vrací API jen pořadateli, kterému pošta patří (instance nemá admina; jeho odmítnutí hlídá AuthzMatrix).
  const status = await (await api.call(request, 'GET', `/api/organizers/${org.organizerId}/mail-status`, { session: org })).json();
  expect(status.unreadCount).toBeGreaterThanOrEqual(1);
  expect(JSON.stringify(status)).not.toContain(subject);
  const other = await api.registerOrganizer(request);
  await api.call(request, 'GET', `/api/organizers/${org.organizerId}/mail-status`, { session: other, expectStatus: 403 });

  expect(await seriousA11yViolations(page), 'axe-core na nastavení pošty se stavem pošty').toEqual([]);
  problems.assertClean();
});
