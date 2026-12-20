import type { Locator, Page } from '@playwright/test';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';

// Modální dialogy (komponenta Modal i vlastní role=dialog v obrazovkách): fokus po otevření je uvnitř, Tab
// a Shift+Tab cyklí jen uvnitř dialogu, Escape dialog zavře odkudkoli (i když fokus vypadl na stránku) a fokus se
// vrátí na ovládací prvek, který dialog otevřel. Logika je v dialogovém skriptu wwwroot/js/tabormat.js.

const focusInside = (dialog: Locator) => dialog.evaluate((d) => d.contains(document.activeElement));

async function expectFocusTrapped(page: Page, dialog: Locator) {
  await expect.poll(() => focusInside(dialog), { message: 'po otevření je fokus v dialogu' }).toBe(true);
  for (let i = 0; i < 12; i++) {
    await page.keyboard.press('Tab');
    expect(await focusInside(dialog), `Tab č. ${i + 1} zůstává v dialogu`).toBe(true);
  }
  for (let i = 0; i < 12; i++) {
    await page.keyboard.press('Shift+Tab');
    expect(await focusInside(dialog), `Shift+Tab č. ${i + 1} zůstává v dialogu`).toBe(true);
  }
}

test('mobilní menu: obsah pod ním není přístupný tabulátorem, po zavření a rozšíření okna ano', async ({ page, problems, world }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await useSession(page, await world.session('parent'));
  await page.goto('/parent/children');
  await waitForAppReady(page);
  const menu = page.getByRole('button', { name: 'Otevřít menu' });
  const covered = page.locator('main[inert]');
  await menu.click();
  await expect(page.locator('[data-sidebar-close]')).toBeFocused();
  await expect(covered).toHaveCount(1);
  await expectFocusTrapped(page, page.locator('aside:has([data-sidebar-close])'));
  await page.keyboard.press('Escape');
  await expect(menu).toBeFocused();
  await expect(covered).toHaveCount(0);
  await menu.click();
  await expect(covered).toHaveCount(1);
  await page.setViewportSize({ width: 1366, height: 768 });
  await expect(covered).toHaveCount(0);
  problems.assertClean();
});

test('dialog Modal: fokus uvnitř, Tab cyklí, Escape zavře a vrátí fokus na tlačítko', async ({ page, problems, world }) => {
  await useSession(page, await world.session('organizer'));
  await page.goto(`/organizer/camps/${world.camp.campId}?tab=invoices`);
  await waitForAppReady(page);

  const opener = page.locator('[data-invoice-numbering-open]');
  await opener.click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toBeVisible();
  await expectFocusTrapped(page, dialog);

  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
  await expect(opener).toBeFocused();

  // Escape funguje i tehdy, když fokus z dialogu vypadl (např. zmizel prvek, který ho měl).
  await opener.click();
  await expect(dialog).toBeVisible();
  await page.evaluate(() => (document.activeElement as HTMLElement | null)?.blur());
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
  await expect(opener).toBeFocused();
  problems.assertClean();
});

test('vlastní dialog obrazovky: stejné chování jako Modal', async ({ page, problems, world }) => {
  await useSession(page, await world.session('organizer'));
  await page.goto(`/organizer/camps/${world.camp.campId}`);
  await waitForAppReady(page);
  await page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Dokumenty/ }).click();

  const opener = page.locator('[data-add-document]');
  await opener.click();
  const dialog = page.locator('[data-document-modal]');
  await expect(dialog).toBeVisible();
  // Jako Modal: dialog pojmenuje jeho titulek a křížek je dotykový cíl aspoň 44 × 44 px.
  await expect(page.getByRole('dialog', { name: 'Přidat dokument' })).toBeVisible();
  const close = await dialog.getByRole('button', { name: 'Zavřít', exact: true }).boundingBox();
  expect(close?.width, 'šířka křížku').toBeGreaterThanOrEqual(44);
  expect(close?.height, 'výška křížku').toBeGreaterThanOrEqual(44);
  // Dialog s formulářem začíná v prvním poli, ne na křížku.
  await expect(dialog.getByLabel(/^Název dokumentu/), 'fokus po otevření je v prvním poli').toBeFocused();
  await expectFocusTrapped(page, dialog);

  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
  await expect(opener).toBeFocused();
  problems.assertClean();
});
