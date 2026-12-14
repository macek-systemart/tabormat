import { test as base, expect, request as playwrightRequest } from '@playwright/test';
import { E2E } from './env';
import { watchForProblems, type ProblemWatcher } from './problems';
import { ScreenHost } from './screenHost';
import { scaled } from './timeouts';
import { createWorld, type World } from './world';

export { expect };

/**
 * test s fixtures:
 *  - world (worker): seed jednou na proces workera — pořadatel, otevřený tábor, rodič s odeslanou přihláškou. Trvá kolem 2 s a dobu
 *    vypíše do logu (`[world] seed … ms`). Sdílet svět po slotech workerů mezi projekty by ušetřilo asi 2 s z 16 min běhu (naměřeno: 12 seedů),
 *    proto se svět dál seeduje na proces workera.
 *  - problems (test): hlídač konzole/sítě/cizích požadavků na `page`; test ho na konci ověří `problems.assertClean()`,
 *    fixture to po testu ověří ještě jednou (pozdní odpovědi). Projekt s vlastní aplikací (baseURL jiný než hlavní instance, projekt demo)
 *    má za vlastní jen její origin, takže i požadavek na hlavní instanci je cizí.
 *  - screenHost (worker): stránky, které přežívají víc obrazovek matice, jeden start aplikace na roli (specs/spa/screens.spec.ts, D-148).
 */
export const test = base.extend<{ problems: ProblemWatcher }, { world: World; screenHost: ScreenHost }>({
  world: [
    async ({}, use, workerInfo) => {
      const request = await playwrightRequest.newContext();
      const seedStart = Date.now();
      const world = await createWorld(request);
      console.log(`[world] seed ${Date.now() - seedStart} ms (${workerInfo.project.name}, slot ${workerInfo.parallelIndex}, worker ${workerInfo.workerIndex})`);
      await use(world);
      await request.dispose();
    },
    { scope: 'worker', timeout: scaled(180_000) },
  ],
  screenHost: [
    async ({ browser, world }, use, workerInfo) => {
      const host = new ScreenHost(browser, workerInfo, world);
      await use(host);
      await host.dispose();
    },
    { scope: 'worker' },
  ],
  problems: async ({ page, baseURL }, use, testInfo) => {
    const ownApp = baseURL && new URL(baseURL).origin !== new URL(E2E.baseUrl).origin ? { appOrigin: baseURL } : {};
    const watcher = watchForProblems(page, ownApp);
    await use(watcher);
    // Pojistka: chyby, které dorazí až po explicitním problems.assertClean() (pozdní odpovědi), test také shodí.
    if (testInfo.status === testInfo.expectedStatus) watcher.assertClean();
  },
});
