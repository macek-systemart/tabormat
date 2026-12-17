import { test } from '@playwright/test';
import { shot } from '../../support/manual';
import { blur, EVENTS, sampleOrganizer } from '../../support/manualOrganizer';

test('detail akce: hlavička, registrace a sdílení', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open(await demo.camp(EVENTS.summer));
  await shot(page, 'poradatel-detail-akce');

  await page.locator('[data-camp-actions]').getByRole('button', { name: 'Sdílet' }).click();
  await shot(page, 'poradatel-detail-sdilet', { of: page.locator('[data-camp-actions]').locator('xpath=ancestor::div[contains(@class, "rounded-xl")][1]'), mark: page.locator('[data-share-menu]') });

  await demo.open(await demo.camp(EVENTS.prepared));
  await shot(page, 'poradatel-detail-registrace', { mark: page.locator('label', { has: page.getByRole('switch', { name: 'Registrace' }) }) });
});

test('detail akce: záložky nastavení', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await page.setViewportSize({ width: 1200, height: 1000 });
  const tab = (key: string) => page.locator(`[data-tab="${key}"]`);

  await demo.open(await demo.camp(EVENTS.summer, '?tab=documents'));
  await shot(page, 'poradatel-detail-dokumenty', { of: tab('documents'), mark: page.locator('[data-add-document]') });
  await page.locator('[data-add-document]').click();
  await page.locator('[data-doc-name-input]').fill('Prohlášení o bezinfekčnosti');
  await blur(page);
  await shot(page, 'poradatel-detail-dokument-novy', { of: page.locator('[data-document-modal] > div') });

  await demo.open(await demo.camp(EVENTS.summer, '?tab=transport'));
  await page.locator('[data-add-transport]').first().click();
  const option = page.locator('[data-transport-form]');
  await option.getByLabel(/^Název/).fill('Autobus z Brna');
  await option.getByLabel(/^Místo/).fill('Brno, Zvonařka');
  await option.getByLabel(/^Čas/).fill('07:15');
  await blur(page);
  await shot(page, 'poradatel-detail-doprava', { of: tab('transport'), mark: page.locator('[data-transport-form]') });

  await demo.open(await demo.camp(EVENTS.summer, '?tab=parent-info'));
  await page.locator('[contenteditable="true"]').fill('Co s sebou: spacák, pláštěnku, pevné boty a láhev na pití. Přijeďte v neděli mezi 14. a 15. hodinou na louku za tábořištěm.');
  await blur(page);
  await shot(page, 'poradatel-detail-informace', { of: tab('parent-info'), mark: page.locator('[data-parent-info-save]') });

  await demo.open(await demo.camp(EVENTS.summer, '?tab=changes'));
  await shot(page, 'poradatel-detail-zmeny', { of: page.locator('[data-parent-changes]') });
});

test('detail akce: připravenost', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open(await demo.camp(EVENTS.summer, '?tab=readiness'));
  await page.setViewportSize({ width: 1200, height: 1000 });
  await shot(page, 'poradatel-detail-pripravenost', { of: page.locator('[data-tab="readiness"]') });
});
