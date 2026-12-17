import { expect, test } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { E2E } from '../../support/env';
import { assignInboxMessage, deliverToInbox } from '../../support/inbox';
import { shot } from '../../support/manual';
import { blur, EVENTS, mainUrl, openSmallCamp, rewriteTexts, sampleOrganizer, sendApplication, type OrganizerDemo } from '../../support/manualOrganizer';
import { waitForAppReady } from '../../support/ready';

// Otevření konverzace označí zprávy jako přečtené. Nepřečtené ukazuje odznak menu na každém obrázku, proto je scénář na konci vrátí.

async function unread(demo: OrganizerDemo): Promise<string[]> {
  const inbox = `${E2E.demoUrl}/api/organizers/${demo.session.organizerId}/inbox`;
  const list = await api.call(demo.request, 'GET', `${inbox}?unread=true&pageSize=100`, { session: demo.session });
  return ((await list.json()) as { items: Array<{ id: string }> }).items.map((m) => m.id);
}

async function markUnread(demo: OrganizerDemo, ids: string[]): Promise<void> {
  for (const id of ids) {
    await api.call(demo.request, 'PATCH', `${E2E.demoUrl}/api/organizers/${demo.session.organizerId}/inbox/${id}`, { session: demo.session, data: { isRead: false } });
  }
  expect((await unread(demo)).sort(), 'nepřečtené zprávy jako před scénářem').toEqual([...ids].sort());
}

test('pošta: konverzace, odpověď a přiřazení', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  const before = await unread(demo);
  try {
    await demo.open('/organizer/inbox');
    await shot(page, 'poradatel-posta');

    await page.locator('[data-inbox-row]', { hasText: 'Petr Horák' }).locator('[data-inbox-row-link]').click();
    await page.locator('[data-mail-thread]').waitFor();
    await page.setViewportSize({ width: 1440, height: 1100 });
    // Aplikace konverzaci odroluje k nejnovější nepřečtené zprávě; první obrázek ukazuje i hlavičku a přiřazení.
    await page.locator('[data-app-scroll]').evaluate((scroller) => scroller.scrollTo({ top: 0, behavior: 'instant' }));
    await shot(page, 'poradatel-posta-konverzace');

    const reply = page.locator('[data-inbox-reply]');
    await reply.locator('[data-reply-snippet-select]').selectOption({ label: 'Platba faktury' });
    await expect(reply.getByLabel(/^Text odpovědi/)).toHaveValue(/variabilní symbol/);
    await blur(page);
    await shot(page, 'poradatel-posta-odpoved', { of: reply, mark: [reply.locator('[data-reply-snippet-select]'), reply.locator('[data-inbox-reply-send]')] });

    await demo.open('/organizer/inbox');
    await page.locator('[data-inbox-row]', { hasText: 'Srub U Rybníka' }).locator('[data-inbox-row-link]').click();
    await page.locator('[data-inbox-assign-open]').click();
    await page.locator('[data-inbox-assign-mode]', { hasText: /akc/i }).click();
    await page.locator('[data-inbox-assign-camp] select').selectOption({ label: EVENTS.trip });
    await blur(page);
    await shot(page, 'poradatel-posta-prirazeni', { of: page.locator('[data-modal-panel]') });
  } finally {
    await markUnread(demo, before);
  }
});

// Ukázka nemá e-mail s požadovaným dokumentem. Zprávu do schránky jde doručit jen v hlavní instanci stacku, scénář si tam založí vlastní organizaci.
test('pošta: příloha jako dokument přihlášky', async ({ page, request }) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const parent = await api.registerParent(request);
  const campId = await openSmallCamp(request, org, EVENTS.summer, 40, mainUrl);
  const document = await api.addRequiredDocument(request, org, campId, 'Podepsaný táborový řád', false);
  const applicationId = await sendApplication(request, parent, campId, { firstName: 'Klára', lastName: 'Benešová' }, { firstName: 'Martin', lastName: 'Beneš' }, mainUrl);
  const emailId = await deliverToInbox(request, org, {
    from: parent.email,
    subject: 'Dokument pro tabor',
    body: 'Dobrý den,\r\n\r\nv příloze posílám podepsaný táborový řád.\r\n\r\nS pozdravem\r\nMartin Beneš',
    attachments: [{ filename: 'taborovy-rad-podepsany.pdf', contentType: 'application/pdf', content: api.minimalPdf('Podepsany taborovy rad') }],
  });
  await assignInboxMessage(request, org, emailId, applicationId);

  await useSession(page, org);
  await page.setViewportSize({ width: 1440, height: 1100 });
  await page.goto(`/organizer/inbox/${emailId}`);
  await waitForAppReady(page);
  const message = page.locator('[data-thread-message]');
  await rewriteTexts(page, /e2e-parent-[^@]+@/g, 'martin.benes@');
  await rewriteTexts(page, /e2e-[^@]+@schranka\.example\.test/g, 'poradatel@tabormat.test');
  const save = message.locator('[data-inbox-attachment-save-document]');
  await shot(page, 'poradatel-posta-priloha', { of: message, mark: save });

  await save.click();
  const select = page.locator('[data-inbox-document-select]');
  await select.selectOption(document.id);
  await blur(page);
  await shot(page, 'poradatel-posta-ulozit-dokument', { of: page.locator('[data-modal-panel]'), mark: select });
});
