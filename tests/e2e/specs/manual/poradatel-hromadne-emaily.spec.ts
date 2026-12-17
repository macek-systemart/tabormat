import { test } from '@playwright/test';
import { shot } from '../../support/manual';
import { blur, EVENTS, sampleOrganizer } from '../../support/manualOrganizer';

test('hromadný e-mail účastníkům', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open(await demo.camp(EVENTS.summer, '?tab=participants'));
  await page.setViewportSize({ width: 1440, height: 1100 });
  const table = page.locator('[data-participants-table]');
  for (const child of ['Tereza', 'Adam', 'Eliška']) await table.locator('tr', { hasText: child }).getByRole('checkbox').check();
  await blur(page);
  const send = page.getByRole('button', { name: 'Odeslat e-mail', exact: true });
  await shot(page, 'poradatel-hromadny-email-vyber', { mark: send });

  await send.click();
  const modal = page.locator('[data-bulk-email-modal] > div');
  await page.locator('[data-bulk-email-subject]').fill('Co s sebou na tábor');
  await page.locator('[data-bulk-email-body]').fill('Dobrý den,\n\nposíláme seznam věcí, které si {{childName}} vezme na {{campName}}: spacák, pláštěnku a pevné boty.\n\nTěšíme se');
  await blur(page);
  await shot(page, 'poradatel-hromadny-email', { of: modal });
  await page.locator('[data-bulk-email-preview-show]').click();
  await page.locator('[data-bulk-email-preview-result]').waitFor();
  await shot(page, 'poradatel-hromadny-email-nahled', { of: page.locator('[data-bulk-email-preview-panel]') });
});
