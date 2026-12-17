import { expect, test } from '@playwright/test';
import { call } from '../../support/api';
import { E2E } from '../../support/env';
import { shot } from '../../support/manual';
import { blur, EVENTS, sampleOrganizer, type OrganizerDemo } from '../../support/manualOrganizer';

// Otevření konverzace označí zprávy jako přečtené. Nepřečtené ukazuje odznak menu na každém obrázku, proto je scénář na konci vrátí.

async function unread(demo: OrganizerDemo): Promise<string[]> {
  const inbox = `${E2E.demoUrl}/api/organizers/${demo.session.organizerId}/inbox`;
  const list = await call(demo.request, 'GET', `${inbox}?unread=true&pageSize=100`, { session: demo.session });
  return ((await list.json()) as { items: Array<{ id: string }> }).items.map((m) => m.id);
}

async function markUnread(demo: OrganizerDemo, ids: string[]): Promise<void> {
  for (const id of ids) {
    await call(demo.request, 'PATCH', `${E2E.demoUrl}/api/organizers/${demo.session.organizerId}/inbox/${id}`, { session: demo.session, data: { isRead: false } });
  }
  expect((await unread(demo)).sort(), 'nepřečtené zprávy jako před scénářem').toEqual([...ids].sort());
}

test('pošta: konverzace, odpověď, přiřazení a příloha', async ({ page, request }) => {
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

    const withFile = page.locator('[data-thread-message]', { hasText: 'Zaměstnavatel nám na tábor přispívá' });
    if ((await withFile.getAttribute('data-expanded')) !== 'true') await withFile.locator('[data-thread-message-toggle]').click();
    const attachment = withFile.locator('[data-inbox-attachment]').first();
    await shot(page, 'poradatel-posta-priloha', { of: withFile, mark: attachment });
    await attachment.locator('[data-inbox-attachment-save-document]').click();
    await blur(page);
    await shot(page, 'poradatel-posta-ulozit-dokument', { of: page.locator('[data-modal-panel]') });
    await page.locator('[data-inbox-dialog-cancel]').click();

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
