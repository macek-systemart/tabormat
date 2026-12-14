import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';

// D-052 (B-064): akce zdarma (cena 0 Kč) je bez faktur. Server vystavení (jednotlivě i hromadně) i nahrání faktury
// odmítne 400 s českou hláškou; v detailu tábora ukazují účastníci „Zdarma“ místo stavu platby, filtr platby a hromadné
// „Vygenerovat faktury“ chybí a záložka Faktury místo akcí vysvětlí, proč faktury nejsou.

const NO_INVOICES = 'U akce zdarma se faktury nevystavují.';

function campTab(page: Page, name: string) {
  return page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: new RegExp(name) });
}

test.describe('akce zdarma', () => {
  test('bez faktur: server je nevystaví, účastníci jsou „Zdarma“ a záložka Faktury vysvětlí proč', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org, { price: 0, name: api.e2eName('Akce zdarma') });
    const application = await api.seedSubmittedApplication(request, camp);
    await api.setApplicationStatus(request, org, application.applicationId, 'Approved');

    // Server: jednotlivé i hromadné vystavení a nahrání faktury odmítne, i u schválené přihlášky.
    const generate = await api.call(request, 'POST', `/api/applications/${application.applicationId}/invoices/generate`,
      { session: org, data: {}, expectStatus: 400 });
    expect((await generate.json()).error).toBe(NO_INVOICES);
    const bulk = await api.call(request, 'POST', `/api/camps/${camp.campId}/invoices/generate-bulk`,
      { session: org, data: { applicationIds: [application.applicationId] }, expectStatus: 400 });
    expect((await bulk.json()).error).toBe(NO_INVOICES);
    const upload = await api.call(request, 'POST', `/api/applications/${application.applicationId}/invoices/upload`, {
      session: org,
      multipart: {
        file: { name: 'faktura.pdf', mimeType: 'application/pdf', buffer: api.minimalPdf('Faktura e2e') },
        amount: '100',
        dueDate: new Date(Date.now() + 14 * 864e5).toISOString().slice(0, 10),
        replace: 'false',
      },
      expectStatus: 400,
    });
    expect((await upload.json()).error).toBe(NO_INVOICES);

    // Detail tábora přes menu a seznam táborů.
    await useSession(page, org);
    await page.goto('/organizer/dashboard');
    await waitForAppReady(page);
    await page.getByRole('navigation', { name: 'Hlavní navigace' }).getByRole('link', { name: 'Tábory' }).click();
    await waitForAppReady(page);
    await page.locator('tr', { hasText: camp.name }).first().click();
    await expect(page).toHaveURL(new RegExp(`/organizer/camps/${camp.campId}$`));
    await waitForAppReady(page);

    // Účastníci: platba „Zdarma“, bez filtru platby a bez hromadného vystavení faktur.
    await campTab(page, 'Účastníci').click();
    await waitForAppReady(page);
    const row = page.locator(`[data-participants-table] tr[data-application-id="${application.applicationId}"]`);
    await expect(row.locator('[data-payment-status]')).toHaveText('Zdarma');
    await expect(page.locator('[data-participants-table]')).not.toContainText('Nezaplaceno');
    await expect(page.locator('[data-part-payment-filter]')).toHaveCount(0);
    await row.locator('input[type=checkbox]').check();
    const toolbar = page.getByRole('toolbar', { name: 'Hromadné akce' });
    await expect(toolbar.getByRole('button', { name: /Změnit stav/ })).toBeVisible();
    await expect(toolbar.getByRole('button', { name: /Vygenerovat faktury/ })).toHaveCount(0);
    await row.locator('input[type=checkbox]').uncheck();

    // Faktury: místo akcí vysvětlení a odkaz na úpravu ceny.
    await campTab(page, 'Faktury').click();
    await waitForAppReady(page);
    const note = page.locator('[data-free-event-invoices]');
    await expect(note).toContainText('Tábor je zdarma');
    await expect(note).toContainText('U tábora s cenou 0 Kč se rodičům faktury nevystavují.');
    await expect(note.getByRole('link', { name: 'Upravit cenu' })).toHaveAttribute('href', `/organizer/camps/${camp.campId}/edit`);
    await expect(page.locator('[data-invoice-actions]')).toHaveCount(0);
    await expect(page.getByRole('button', { name: /Vygenerovat fakturu|Nahrát fakturu|Hromadné/ })).toHaveCount(0);
    problems.assertClean();
  });
});
