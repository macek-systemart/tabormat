import { ROUTES } from '../routes';
import { test } from '../support/fixtures';
import { checkScreenFromDeepLink } from '../support/screenChecks';

// Matice obrazovek: KAŽDÁ routa z routes.ts startem z hlubokého odkazu (`goto`, nový kontext, plný start aplikace), v projektu desktop-light.
// Druhý viewport matice (mobile-dark: mobil 390 px, tmavé téma) prochází tytéž routy ve specs/spa/screens.spec.ts
// s jedním startem aplikace na workera a roli a přechodem uvnitř SPA (D-148); start každé routy z hlubokého odkazu tak zůstává pokrytý tady.
// Na každé obrazovce: čistá konzole a síť, žádné vážné porušení WCAG 2.1 AA, žádné vodorovné přetečení, viditelný nadpis h1 a screenshot do
// artifacts/e2e/<projekt>/<routa>.png (gitignored), viz support/screenChecks.ts.

for (const route of ROUTES) {
  test(`obrazovka ${route.template} – ${route.title} [${route.role}]`, async ({ page, world, problems }, testInfo) => {
    await checkScreenFromDeepLink(page, world, problems, route, testInfo);
  });
}
