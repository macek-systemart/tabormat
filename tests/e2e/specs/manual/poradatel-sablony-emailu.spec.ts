import { test } from '@playwright/test';
import { shot } from '../../support/manual';
import { EVENTS, sampleOrganizer } from '../../support/manualOrganizer';

test('šablony e-mailů', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open(await demo.camp(EVENTS.summer, '/email-templates'));
  await shot(page, 'poradatel-sablony');

  await page.setViewportSize({ width: 1200, height: 1100 });
  await shot(page, 'poradatel-sablony-uprava', { of: page.locator('[data-editor]'), mark: page.locator('[data-variables]') });

  await page.locator('[data-preview-button]').click();
  await page.frameLocator('[data-preview-body]').getByText('Dobrý den').waitFor();
  await shot(page, 'poradatel-sablony-nahled', { of: page.locator('[aria-labelledby="email-preview-title"] > div') });
});
