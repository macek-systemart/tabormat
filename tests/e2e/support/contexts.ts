import type { Browser, BrowserContext, BrowserContextOptions, TestInfo, WorkerInfo } from '@playwright/test';

/**
 * Nový prohlížečový kontext (druhý uživatel, druhý prohlížeč téhož člověka) s nastavením projektu, v němž test běží:
 * baseURL, locale, časové pásmo, viewport, mobilní emulace a barevné schéma. Ruční `browser.newContext()` je jinak
 * nedědí — rodič v „novém prohlížeči“ by pak na mobilním projektu seděl na desktopovém viewportu.
 */
export async function newContextLikeProject(browser: Browser, testInfo: Pick<TestInfo | WorkerInfo, 'project'>, extra: BrowserContextOptions = {}): Promise<BrowserContext> {
  const { baseURL, locale, timezoneId, viewport, userAgent, deviceScaleFactor, isMobile, hasTouch, colorScheme } = testInfo.project.use;
  return browser.newContext({ baseURL, locale, timezoneId, viewport, userAgent, deviceScaleFactor, isMobile, hasTouch, colorScheme, ...extra });
}
