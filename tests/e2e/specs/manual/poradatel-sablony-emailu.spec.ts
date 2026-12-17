import { expect, test } from '@playwright/test';
import { shot } from '../../support/manual';
import { EVENTS, hideTrialWord, rewriteTexts, sampleOrganizer, trialOrganizer } from '../../support/manualOrganizer';

test('šablony e-mailů', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open(await demo.camp(EVENTS.summer, '/email-templates'));
  await page.setViewportSize({ width: 1200, height: 1100 });
  await shot(page, 'poradatel-sablony');
  await shot(page, 'poradatel-sablony-uprava', { of: page.locator('[data-editor]'), mark: page.locator('[data-variables]') });
});

// Náhled ukazuje uloženou šablonu a vlastní verze vypadá jinak než výchozí: ve zkušební organizaci ji scénář upraví a uloží.
test('šablony e-mailů: náhled vlastní verze', async ({ page, request }) => {
  const demo = await trialOrganizer(page, request);
  await demo.open(await demo.camp(EVENTS.summer, '/email-templates'));
  await page.setViewportSize({ width: 1200, height: 1100 });
  const text = page.locator('#template-body');
  await text.fill((await text.inputValue()).replace('rádi Vám potvrzujeme', 'máme radost, že s námi chcete jet. Potvrzujeme'));
  await page.getByRole('button', { name: 'Uložit', exact: true }).click();
  await expect(page.getByText('Vlastní verze', { exact: true })).toBeVisible();

  await page.locator('[data-preview-button]').click();
  await page.frameLocator('[data-preview-body]').getByText('máme radost').waitFor();
  await hideTrialWord(page);
  await rewriteTexts(page, /http:\/\/localhost:\d+/g, 'https://vase-domena.cz');
  await shot(page, 'poradatel-sablony-nahled', { of: page.locator('[aria-labelledby="email-preview-title"] > div') });
});
