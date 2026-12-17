import { test } from '@playwright/test';
import { call } from '../../support/api';
import { E2E } from '../../support/env';
import { shot } from '../../support/manual';
import { blur, EVENTS, sampleOrganizer, trialOrganizer } from '../../support/manualOrganizer';
import { openInvoiceMenu } from '../../support/ui';

test('neuhrazené faktury ze všech akcí', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  // Faktury se stejnou splatností řadí aplikace podle id, které je po každém seedu jiné; na obrázku jsou podle čísla.
  await page.route('**/unpaid-invoices?*', async (route) => {
    const response = await route.fetch();
    const list = (await response.json()) as { items: Array<{ dueDate: string; invoiceNumber: string }> };
    list.items.sort((a, b) => a.dueDate.localeCompare(b.dueDate) || a.invoiceNumber.localeCompare(b.invoiceNumber));
    await route.fulfill({ response, json: list });
  });
  await demo.open('/organizer/invoices');
  await shot(page, 'poradatel-faktury');
});

test('faktury akce: odeslání, platba, storno, vratka a číslování', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open(await demo.camp(EVENTS.trip, '/invoices'));
  await page.setViewportSize({ width: 1440, height: 900 });
  await shot(page, 'poradatel-faktury-akce', { mark: page.locator('[data-inv-generate-btn]') });

  const row = (child: string) => page.locator('[data-invoices-table] tr', { hasText: child });
  const panel = (name: string) => page.locator(`[data-${name}] > div`);

  await page.locator('[data-bulk-send-open]').click();
  await blur(page);
  await shot(page, 'poradatel-faktury-hromadne-odeslani', { of: panel('bulk-send-modal') });
  await page.locator('[data-bulk-send-cancel]').click();

  await row('Anna').getByTitle('Zaznamenat platbu').click();
  await blur(page);
  await shot(page, 'poradatel-faktury-platba', { of: panel('inv-payment-modal') });
  await panel('inv-payment-modal').getByRole('button', { name: 'Zrušit' }).click();

  await openInvoiceMenu(row('Barbora'));
  await shot(page, 'poradatel-faktury-menu', { mark: row('Barbora').getByRole('menu') });
  await row('Barbora').getByTitle('Vrátit platbu').click();
  await blur(page);
  await shot(page, 'poradatel-faktury-vratka', { of: page.locator('[data-modal-panel]') });
  await page.locator('[data-modal-panel]').getByRole('button', { name: 'Zrušit' }).click();

  await openInvoiceMenu(row('Anna'));
  await row('Anna').getByTitle('Stornovat').click();
  await blur(page);
  await shot(page, 'poradatel-faktury-storno', { of: panel('inv-cancel-modal') });
  await panel('inv-cancel-modal').getByRole('button', { name: 'Zrušit' }).click();

  await page.locator('[data-invoice-numbering-open]').click();
  await blur(page);
  await shot(page, 'poradatel-faktury-cislovani', { of: page.locator('[data-modal-panel]') });
});

test('vystavení faktury', async ({ page, request }) => {
  const demo = await trialOrganizer(page, request);
  const approved = await demo.application(EVENTS.summer, 'Marková');
  await call(request, 'PATCH', `${E2E.demoUrl}/api/applications/${approved.split('/')[5]}/status`, { session: demo.session, data: { newStatus: 'Approved' } });

  await demo.open(await demo.camp(EVENTS.summer, '/invoices'));
  await page.setViewportSize({ width: 1200, height: 1000 });
  await page.locator('[data-inv-generate-btn]').click();
  await page.getByLabel('Účastník').selectOption({ label: 'Eliška Marková' });
  await blur(page);
  await shot(page, 'poradatel-faktury-vystavit', { of: page.locator('[data-inv-generate-modal] > div') });
});
