import { mkdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { expect, type Page, type TestInfo } from '@playwright/test';
import { resolveRoute, type RouteSpec } from '../routes';
import { useSession } from './auth';
import type { ProblemWatcher } from './problems';
import { horizontalOverflow, seriousA11yViolations } from './quality';
import { waitForAppReady } from './ready';
import { allowSandboxFrameNotice } from './sandboxFrame';
import type { World } from './world';

// Kontroly jedné obrazovky matice (specs/screens.spec.ts: každá routa startem z hlubokého odkazu v desktop-light; specs/spa/screens.spec.ts:
// totéž v ostatních projektech s přechodem uvnitř SPA, D-148). Volá se, až je stránka routy dokreslená: routa se nepřesměrovala jinam, má
// viditelný nadpis h1, žádné vážné porušení WCAG 2.1 AA, žádné vodorovné přetečení, screenshot do artifacts/e2e/<projekt>/<routa>.png
// (gitignored) a čistou konzoli i síť. Kvalitativní kontroly jsou soft, aby jedna chyba (např. cizí fonty) nezakryla ostatní nálezy.

const ARTIFACTS = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..', 'artifacts', 'e2e');

function slug(route: RouteSpec): string {
  const s = route.template
    .replace(/\{(\w+)(?::\w+)?\}/g, '$1')
    .replace(/[^a-zA-Z0-9]+/g, '-')
    .replace(/^-|-$/g, '');
  return s || 'index';
}

/** O kolik px jde stránka aplikace odrolovat mimo svou posuvnou oblast (AppShell), tedy do prázdna; stránka bez ní vrací 0. */
export const scrollsBelowContent = (page: Page) =>
  page.evaluate(() =>
    document.querySelector('[data-app-scroll]') ? document.documentElement.scrollHeight - document.documentElement.clientHeight : 0,
  );

export async function checkScreen(page: Page, route: RouteSpec, target: string, testInfo: TestInfo, problems: ProblemWatcher): Promise<void> {
  // Uživatel s oprávněnou rolí zůstane na cílové routě (žádné přesměrování na login ani jinam); stará adresa
  // přejmenované stránky skončí na nové routě.
  if (route.redirectsTo) {
    await expect(page, 'stará adresa přesměruje na novou routu').toHaveURL(new RegExp(`^[^?#]*${route.redirectsTo}$`));
    await waitForAppReady(page);
  } else {
    expect(new URL(page.url()).pathname, 'obrazovka nepřesměrovala jinam').toBe(target.split(/[?#]/)[0]);
  }

  await expect.soft(page.getByRole('heading', { level: 1 }).first(), 'obrazovka má viditelný nadpis h1').toBeVisible();

  const a11y = await seriousA11yViolations(page);
  expect.soft(a11y, 'axe-core: porušení WCAG 2.1 A/AA s dopadem serious/critical').toEqual([]);

  const overflow = await horizontalOverflow(page);
  expect
    .soft(
      overflow.scrollWidth,
      `vodorovné přetečení stránky (obsah ${overflow.scrollWidth} px > viewport ${overflow.viewportWidth} px); přesahují: ${overflow.offenders.join(', ')}`,
    )
    .toBeLessThanOrEqual(overflow.viewportWidth + 1);

  // AppShell posouvá obsah ve své oblasti a dokument je vysoký jako okno. Skrytý text (sr-only je absolutní), který v té oblasti nemá
  // pozicovaného předka, by dokument prodloužil a stránka by šla odrolovat do prázdna.
  expect.soft(await scrollsBelowContent(page), 'stránka aplikace jde odrolovat pod svůj obsah (px)').toBeLessThanOrEqual(1);

  const dir = join(ARTIFACTS, testInfo.project.name);
  mkdirSync(dir, { recursive: true });
  await page.screenshot({ path: join(dir, `${slug(route)}.png`), fullPage: true });

  problems.assertClean();
}

/** Obrazovka startem z hlubokého odkazu: stránka nového kontextu (fixture `page`), přihlášení role, `goto`, dokreslení a kontroly obrazovky. */
export async function checkScreenFromDeepLink(
  page: Page,
  world: World,
  problems: ProblemWatcher,
  route: RouteSpec,
  testInfo: TestInfo,
): Promise<void> {
  if (route.role !== 'anonymous') {
    await useSession(page, await world.session(route.role));
  }
  // Nastavení pošty vykresluje náhled podpisu v rámu se sandboxem (viz support/sandboxFrame.ts).
  if (route.template === '/organizer/mail-settings') allowSandboxFrameNotice(problems);
  const target = resolveRoute(route, world.params);
  await page.goto(target);
  await waitForAppReady(page);

  await checkScreen(page, route, target, testInfo, problems);
}
