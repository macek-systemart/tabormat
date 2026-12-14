import { expect, type Page } from '@playwright/test';

/**
 * Čeká, až Blazor aplikace dokreslí stránku: zmizí startovní „Načítání...“ z index.html, doběhnou požadavky
 * a na stránce nezůstane žádný skeleton ani spinner (animate-pulse, animate-spin, animate-shimmer z LoadingSkeleton,
 * aria-busy). Skeletony záložek se vykreslí až po přepnutí záložky, takže samotné networkidle je nepokryje.
 */
export async function waitForAppReady(page: Page): Promise<void> {
  await expect(page.locator('#app')).not.toContainText('Načítání...', { timeout: 30_000 });
  await page.waitForLoadState('networkidle');
  await expect
    .poll(
      () =>
        page.evaluate(() => {
          const busy = document.querySelectorAll(
            '.animate-pulse, .animate-spin, .animate-shimmer, [aria-busy="true"]',
          );
          return Array.from(busy).filter((el) => (el as HTMLElement).offsetParent !== null).length;
        }),
      { timeout: 20_000, message: 'stránka pořád ukazuje skeleton nebo spinner' },
    )
    .toBe(0);
  await expect(page.locator('#blazor-error-ui')).toBeHidden();
}
