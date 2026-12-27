import { randomUUID } from 'node:crypto';
import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { newContextLikeProject } from '../../support/contexts';
import { expect, test } from '../../support/fixtures';
import { waitForMailWithSubject } from '../../support/mailpit';
import { watchForProblems } from '../../support/problems';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { captureDownload } from '../../support/ui';

const body = (page: Page) => page.locator('[data-conversation-body]');
const messages = (page: Page) => page.locator('[data-conversation-message]');
const status = (page: Page) => page.locator('[data-conversation-status]');
const pdf = (name: string) => ({ name, mimeType: 'application/pdf', buffer: api.minimalPdf(name) });

async function send(page: Page, file?: ReturnType<typeof pdf>) {
  if (file) {
    await page.locator('[data-conversation-attachments]').setInputFiles(file);
    await expect(page.locator('[data-conversation-file]')).toContainText(file.name);
  }
  await page.locator('[data-conversation-send]').click();
  await expect(body(page)).toHaveValue('');
  await expect(page.locator('[data-conversation-file]')).toHaveCount(0);
}

async function download(page: Page, file: ReturnType<typeof pdf>) {
  const button = page.locator('[data-conversation-download]').filter({ hasText: file.name });
  const downloaded = await captureDownload(page, '/attachments/', () => button.click());
  expect(downloaded.body.equals(file.buffer)).toBe(true);
  expect(downloaded.download?.suggestedFilename()).toBe(file.name);
}

test('zprávy u přihlášky: dvě otevřená okna, fronta, přílohy, přečtení, vyřízení a znovuotevření', async ({
  page, request, browser, problems,
}, testInfo) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const app = await api.seedSubmittedApplication(request, camp);
  const parentContext = await newContextLikeProject(browser, testInfo);
  const parent = await parentContext.newPage();
  const parentProblems = watchForProblems(parent);
  const question = 'Kde je sraz před odjezdem?';
  const followup = 'Ještě prosím o čas návratu.';
  const map = pdf('mapka.pdf');
  const schedule = pdf('program.pdf');
  const row = page.locator(`[data-conversation-row][data-application-id="${app.applicationId}"]`);
  const badge = page.locator('a[href="/organizer/messages"] [data-nav-badge]');
  try {
    await useSession(parent, app.parent);
    await parent.goto(`/parent/applications/${app.applicationId}`);
    await waitForAppReady(parent);
    await parent.getByRole('tab', { name: 'Zprávy' }).press('Enter');
    await expect(parent).toHaveURL(/\?tab=messages$/);
    await expect(parent.getByRole('tab', { name: 'E-maily' })).toHaveCount(0);
    await expect(parent.locator('[data-conversation-send]')).toBeDisabled();
    await body(parent).fill(question);
    const sendPath = `/api/applications/${app.applicationId}/conversation/messages`;
    parentProblems.allowStatus(sendPath, 503);
    await parent.route(`**${sendPath}`, route => route.fulfill({ status: 503, json: {} }), { times: 1 });
    await parent.locator('[data-conversation-send]').press('Enter');
    await expect(parent.locator('[data-conversation-error]')).toBeVisible();
    await expect(body(parent)).toHaveValue(question);
    await expect(body(parent)).toBeFocused();
    await send(parent, map);
    await expect(messages(parent)).toContainText(question);
    await expect(status(parent)).toHaveText('Čeká na pořadatele');
    await expect(parent.locator('[data-conversation-resolve]')).toHaveCount(0);
    await body(parent).fill(followup);
    const notice = await waitForMailWithSubject(request, org.email, 'Nová zpráva u přihlášky');
    expect(notice.HTML).toContain(`/participants/${app.applicationId}?tab=messages`);
    expect(notice.HTML).not.toContain(question);
    expect(notice.HTML).not.toContain(map.name);
    expect(notice.HTML).not.toContain(app.child.lastName);

    await useSession(page, org);
    await page.goto('/organizer/dashboard');
    await waitForAppReady(page);
    await expect(badge).toHaveText('1');
    const tile = page.locator('[data-dashboard-link="messages"]');
    await expect(tile.locator('[data-stat-value]')).toHaveText('1');
    await tile.click();
    await expect(page).toHaveURL(/\/organizer\/messages\?status=NeedsReply$/);
    await expect(row).toContainText('K odpovědi');
    await page.locator('[data-overview-camp-filter]').selectOption(camp.campId);
    await page.locator('[data-conversation-unread-filter]').check();
    await expect(page).toHaveURL(/unread=true/);
    await expect(row).toContainText('1 nepřečtená zpráva');
    const filtered = page.url();
    await expectNoHorizontalOverflow(page, 'Zprávy');
    expect(await seriousA11yViolations(page)).toEqual([]);
    const desktop = page.viewportSize()!;
    await page.setViewportSize({ width: 390, height: 844 });
    const read = page.waitForResponse(r => r.url().endsWith(`/api/applications/${app.applicationId}/conversation/read`));
    await row.click();
    await expect(page).toHaveURL(new RegExp(`/participants/${app.applicationId}\\?tab=messages$`));
    await expect(page.locator('[data-conversation-new]')).toBeVisible();
    await expect(messages(page)).toBeInViewport({ ratio: 1 });
    expect((await read).ok()).toBe(true);
    await page.setViewportSize(desktop);
    await download(page, map);
    await expect(badge).toHaveCount(0);
    await expect(status(page)).toHaveText('K odpovědi');
    await page.locator('[data-navigator-source]').click();
    await expect(page).toHaveURL(filtered);
    await expect(page.locator('[data-overview-empty]')).toBeVisible();
    await page.locator('[data-conversation-unread-filter]').uncheck();
    await row.click();
    await expect(status(page)).toHaveText('K odpovědi');
    await send(page, schedule); // Attachment without text.
    await expect(status(page)).toHaveText('Čeká na rodiče');
    const reply = await waitForMailWithSubject(request, app.parent.email, 'Nová zpráva u přihlášky');
    expect(reply.HTML).toContain(`/parent/applications/${app.applicationId}?tab=messages`);
    expect(reply.HTML).not.toContain(schedule.name);
    await parent.bringToFront();
    await expect(messages(parent)).toHaveCount(2);
    await expect(status(parent)).toHaveText('Čeká na vás');
    await expect(body(parent)).toHaveValue(followup);
    await download(parent, schedule);
    await expectNoHorizontalOverflow(parent, 'Zprávy s pořadatelem');
    expect(await seriousA11yViolations(parent)).toEqual([]);

    await page.bringToFront();
    await page.locator('[data-conversation-resolve]').click();
    await expect(status(page)).toHaveText('Vyřízeno');
    await expect(messages(page)).toHaveCount(2);
    await parent.bringToFront();
    await expect(status(parent)).toHaveText('Vyřízeno');
    await send(parent);
    await expect(messages(parent).last()).toContainText(followup);
    await parent.getByRole('tab', { name: 'Údaje', exact: true }).click();
    await expect(parent).not.toHaveURL(/tab=messages/);
    await page.bringToFront();
    await expect(status(page)).toHaveText('K odpovědi');
    await expect(messages(page).last()).toContainText(followup);
    await body(page).fill('V neděli v 16 hodin.');
    await send(page);
    await expect(status(page)).toHaveText('Čeká na rodiče');
    await expectNoHorizontalOverflow(page, 'Zprávy s rodičem');
    expect(await seriousA11yViolations(page)).toEqual([]);
    await parent.goto('/parent/applications');
    await waitForAppReady(parent);
    await parent.locator('[data-parent-messages]:visible').click();
    await expect(messages(parent).last()).toContainText('V neděli v 16 hodin.');
    parentProblems.assertClean();
    problems.assertClean();
  } finally {
    await parentContext.close();
  }
});

test('starší historie: načtení předchozí stránky a nová zpráva neposunou rozečtené místo', async ({ page, request, problems }) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const app = await api.seedSubmittedApplication(request, camp);
  const path = `/api/applications/${app.applicationId}/conversation`;
  for (let i = 1; i <= 32; i++) {
    await api.call(request, 'POST', `${path}/messages`, {
      session: i % 2 ? app.parent : org, multipart: { ClientMessageId: randomUUID(), Body: `Zpráva číslo ${i}.` },
    });
  }
  await api.call(request, 'POST', `${path}/read`, { session: org, data: { sequence: 32 } });
  await useSession(page, org);
  await page.goto(`/organizer/camps/${camp.campId}/participants/${app.applicationId}?tab=messages`);
  await waitForAppReady(page);
  await expect(messages(page)).toHaveCount(30);
  const history = page.locator('[data-conversation-history]');
  await history.evaluate((el) => { el.scrollTop = 0; });
  const offset = () => history.evaluate((el) => el.querySelector('[data-sequence="3"]')!.getBoundingClientRect().top - el.getBoundingClientRect().top);
  const start = await offset();
  await page.locator('[data-conversation-older]').click();
  await expect(messages(page)).toHaveCount(32);
  await expect.poll(async () => Math.abs(await offset() - start)).toBeLessThan(3);
  await api.call(request, 'POST', `${path}/messages`, {
    session: app.parent, multipart: { ClientMessageId: randomUUID(), Body: 'Další zpráva při čtení historie.' },
  });
  await expect(messages(page)).toHaveCount(33);
  expect(Math.abs(await offset() - start)).toBeLessThan(3);
  await page.getByRole('button', { name: 'Přejít na nové zprávy' }).click();
  await expect(messages(page).last()).toBeInViewport();
  problems.assertClean();
});
