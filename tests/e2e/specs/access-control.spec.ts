import { resolveRoute, ROUTES, type Role } from '../routes';
import { useSession } from '../support/auth';
import { E2E } from '../support/env';
import { catalogWords } from '../support/eventWords';
import { expect, test } from '../support/fixtures';
import { waitForAppReady } from '../support/ready';

// Přístupová práva (jen desktop-light — ostatní projekty spouští pouze specs/screens.spec.ts).
// Klientský guard (App.razor → NotAuthorizedView) je jen UX, skutečnou ochranu dělá API:
//  - anonym na chráněné stránce → /auth/login?returnUrl=… (jen bezpečná relativní cesta),
//  - přihlášený uživatel s jinou rolí → stránka „Přístup odepřen“ na stejné adrese (AccessDenied) s odkazem
//    na přehled jeho role; chráněná stránka se nevykreslí a nevolá API cizí role.
// Veřejné jsou (záměrně) jen stránky s role 'anonymous' a detail tábora + průvodce přihláškou, které mají
// vlastní přihlášení v průvodci (viz ochrana dat v testu níže).

const HOME: Record<Exclude<Role, 'anonymous'>, string> = {
  organizer: '/organizer/dashboard',
  parent: '/parent/camps',
};

/** Stránky bez [Authorize] — detail tábora a průvodce přihláškou jsou veřejné a přihlášení řeší samy. */
const PUBLIC_PARENT = new Set(['/parent/camps/{CampId:guid}', '/parent/camps/{CampId:guid}/apply']);

const protectedRoutes = ROUTES.filter((r) => r.role !== 'anonymous' && !PUBLIC_PARENT.has(r.template));

const escapeRegExp = (s: string) => s.replace(/[.?*+^$()[\]{}|\\]/g, '\\$&');

test.describe('anonym', () => {
  for (const route of protectedRoutes) {
    test(`anonym na ${route.template} skončí na přihlášení`, async ({ page, world, problems }) => {
      const target = resolveRoute(route, world.params);
      await page.goto(target);
      await expect(page).toHaveURL(new RegExp(`/auth/login\\?returnUrl=${escapeRegExp(encodeURIComponent(target))}$`));
      await waitForAppReady(page);
      await expect(page.getByRole('heading', { name: 'Přihlášení' })).toBeVisible();
      problems.assertClean();
    });
  }

  test('anonym v průvodci přihláškou vidí jen přihlášení, ne formulář s osobními údaji', async ({ page, world, problems }) => {
    await page.goto(`/parent/camps/${world.camp.campId}/apply`);
    await waitForAppReady(page);
    await expect(page.locator('[data-step="auth"]')).toBeVisible();
    await expect(page.locator('[data-step="child-info"]')).toHaveCount(0);
    await expect(page.getByLabel(/^Rodné číslo/)).toHaveCount(0);
    problems.assertClean();
  });
});

test('neznámá adresa zobrazí stránku 404 s odkazem zpět', async ({ page, problems }) => {
  await page.goto('/tato-stranka-neexistuje');
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: '404' })).toBeVisible();
  await expect(page.getByText('Stránka nebyla nalezena.')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Zpět na úvodní stránku' })).toBeVisible();
  problems.assertClean();
});

test('vývojářská stránka /design-tokens je v publikovaném buildu jen 404', async ({ page, problems }) => {
  // DesignTokens.razor se vykreslí jen v prostředí Development; e2e stack (stejně jako demo a produkce) ji skryje.
  await page.goto('/design-tokens');
  await waitForAppReady(page);
  await expect(page).toHaveURL(/\/design-tokens$/);
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('404');
  await expect(page.getByText('Stránka nebyla nalezena.')).toBeVisible();
  problems.assertClean();
});

test('API povolí CORS jen frontendu, ne cizímu webu', async ({ request }) => {
  const preflight = (origin: string) =>
    request.fetch(`${E2E.apiUrl}/api/auth/login`, {
      method: 'OPTIONS',
      headers: { Origin: origin, 'Access-Control-Request-Method': 'POST', 'Access-Control-Request-Headers': 'content-type' },
    });
  const own = await preflight(E2E.baseUrl);
  expect(own.headers()['access-control-allow-origin']).toBe(E2E.baseUrl);
  const foreign = await preflight('https://utocnik.example');
  expect(foreign.headers()['access-control-allow-origin'], 'cizí origin nedostane CORS povolení').toBeUndefined();
});

/** API cizí role, které nesmí uživateli úspěšně odpovědět (únik dat). */
const FOREIGN_API: Record<Exclude<Role, 'anonymous'>, RegExp> = {
  organizer: /\/api\/organizers\/|\/participants|\/email-templates|\/invoices/i,
  parent: /\/api\/parents\/me\//i,
};

const crossRole: Array<{ who: 'parent' | 'organizer'; foreign: 'organizer' | 'parent' }> = [
  { who: 'parent', foreign: 'organizer' },
  { who: 'organizer', foreign: 'parent' },
];

for (const { who, foreign } of crossRole) {
  test.describe(`${who} na stránkách role ${foreign}`, () => {
    // /auth/* (změna hesla) a stránky s příznakem anyRole (AI asistent a souhlas) smí otevřít každý přihlášený uživatel.
    for (const route of protectedRoutes.filter((r) => r.role === foreign && !r.template.startsWith('/auth/') && !r.anyRole)) {
      test(`${who} na ${route.template} uvidí „Přístup odepřen“, ne chráněný obsah`, async ({ page, world, problems }) => {
        const leaked: string[] = [];
        page.on('response', (r) => {
          const url = r.url();
          if (url.startsWith(`${E2E.apiUrl}/api/`) && r.status() < 400 && r.request().method() !== 'OPTIONS' && FOREIGN_API[foreign].test(url)) {
            leaked.push(`${r.status()} ${url}`);
          }
        });
        await useSession(page, await world.session(who));
        const target = resolveRoute(route, world.params);
        await page.goto(target);
        await waitForAppReady(page);
        // Adresa zůstane (žádné přesměrování), místo stránky je jediný nadpis „Přístup odepřen“ a cesta zpět.
        await expect(page).toHaveURL(new RegExp(`${escapeRegExp(target)}$`));
        const denied = page.locator('[data-access-denied]');
        await expect(page.getByRole('heading', { level: 1 })).toHaveText('Přístup odepřen');
        await expect(denied).toContainText('Tato stránka je určena pro jiný typ účtu, a proto ji nemůžete zobrazit.');
        await expect(denied.getByRole('link', { name: 'Přejít na můj přehled' })).toHaveAttribute('href', HOME[who]);
        expect(leaked, 'API cizí role nesmí vrátit data').toEqual([]);
        problems.assertClean();
      });
    }
  });
}

test('„Přístup odepřen“: odkaz vede na přehled vlastní role', async ({ page, world, problems, request }) => {
  await useSession(page, await world.session('parent'));
  await page.goto('/organizer/dashboard');
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Přístup odepřen');
  await page.locator('[data-access-denied]').getByRole('link', { name: 'Přejít na můj přehled' }).click();
  await expect(page).toHaveURL(/\/parent\/camps$/);
  await waitForAppReady(page);
  // D-092: katalog se jmenuje podle typů akcí, které nabízí (sdílená platforma e2e stacku).
  await expect(page.getByRole('heading', { level: 1, name: `Katalog ${(await catalogWords(request)).genitive}` })).toBeVisible();
  await expect(page.locator('[data-access-denied]')).toHaveCount(0);
  problems.assertClean();
});
