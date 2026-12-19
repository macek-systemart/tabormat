import * as api from '../../support/api';
import { querySql } from '../../support/db';
import { E2E, uniqueEmail } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { continueWithGoogle, googleSubject } from '../../support/google';
import { waitForAppReady } from '../../support/ready';
import { loginViaForm, logoutViaMenu } from '../../support/ui';

// Přihlášení a registrace rodiče přes Google proti falešnému Googlu stacku (deploy/e2e/fake-google): klienta uložil global-setup, prohlížeč
// jde na stránku výběru účtu falešného Googlu a zpět přes /api/auth/google/callback a /auth/google. Které účty se smějí propojit a co se
// odmítne, do detailu kryjí integrační testy (GoogleSignInTests); tady jde o cestu prohlížečem.

test.beforeEach(({ problems }) => {
  // Prohlížeč záměrně odchází na falešný Google (výběr účtu) a vrací se do aplikace.
  problems.allowOrigin(E2E.fakeGoogleUrl);
});

async function accountsWith(email: string) {
  const [row] = await querySql<{ users: string; links: string }>(
    `SELECT (SELECT count(*) FROM "Users" WHERE "Email" = $1) AS users,
            (SELECT count(*) FROM "ExternalLogins" l JOIN "Users" u ON u."Id" = l."UserId" WHERE u."Email" = $1) AS links`,
    [email],
  );
  return { users: Number(row.users), links: Number(row.links) };
}

test('rodič se přes Google zaregistruje bez hesla a příště se vrátí do téhož účtu', async ({ page, problems }) => {
  const email = uniqueEmail('parent');
  const sub = googleSubject();

  await page.goto('/auth/register');
  await waitForAppReady(page);
  await continueWithGoogle(page, { email, sub });
  await expect(page).toHaveURL(/\/parent\/camps$/);
  await waitForAppReady(page);

  // Účet založený Googlem nemá heslo: Heslo a účet nemá změnu hesla, nabízí první heslo a ukazuje propojený Google.
  await page.goto('/auth/change-password');
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: 'Heslo a účet' })).toBeVisible();
  await expect(page.locator('[data-password-state]')).toContainText('nemá heslo');
  await expect(page.locator('[data-google-state]')).toContainText('Propojený');
  await expect(page.getByRole('button', { name: 'Nastavit heslo' })).toBeVisible();

  await logoutViaMenu(page);
  await waitForAppReady(page);
  await continueWithGoogle(page, { email, sub });
  await expect(page).toHaveURL(/\/parent\/camps$/);
  await waitForAppReady(page);
  expect(await accountsWith(email), 'jeden účet, jedno propojení').toEqual({ users: 1, links: 1 });
  problems.assertClean();
});

test('účet pořadatele se přes Google nepřihlásí ani u adresy, za kterou Google ručí', async ({ page, problems, request }) => {
  const organizer = await api.registerOrganizer(request);

  await page.goto('/auth/login');
  await waitForAppReady(page);
  await continueWithGoogle(page, { email: organizer.email, hd: 'tabormat.test' });
  await expect(page).toHaveURL(/\/auth\/login$/);
  await expect(page.locator('[data-google-error]')).toContainText('Účet pořadatele se přes Google nepřihlašuje. Přihlaste se e-mailem a heslem.');
  expect(await accountsWith(organizer.email)).toEqual({ users: 1, links: 0 });
  problems.assertClean();
});

test('rodič s heslem a adresou, za kterou Google neručí, se přihlásí heslem a Google si propojí sám', async ({ page, problems, request }) => {
  const parent = await api.registerParent(request);
  const sub = googleSubject();

  await page.goto('/auth/login');
  await waitForAppReady(page);
  await continueWithGoogle(page, { email: parent.email, sub });
  await expect(page).toHaveURL(/\/auth\/login$/);
  await expect(page.locator('[data-google-error]')).toContainText('Účet s tímto e-mailem už existuje.');
  expect(await accountsWith(parent.email)).toEqual({ users: 1, links: 0 });

  await loginViaForm(page, parent.email, E2E.password, /\/parent\/camps$/);
  await page.goto('/auth/change-password');
  await waitForAppReady(page);
  await expect(page.locator('[data-google-state]')).toContainText('Nepropojený');
  await continueWithGoogle(page, { email: parent.email, sub }, 'Propojit s Googlem');
  await expect(page).toHaveURL(/\/auth\/change-password$/);
  await waitForAppReady(page);
  await expect(page.locator('[data-google-state]')).toContainText('Propojený');
  expect(await accountsWith(parent.email)).toEqual({ users: 1, links: 1 });

  // Propojený Google teď přihlásí rovnou.
  await logoutViaMenu(page);
  await waitForAppReady(page);
  await continueWithGoogle(page, { email: parent.email, sub });
  await expect(page).toHaveURL(/\/parent\/camps$/);
  problems.assertClean();
});

test('Google v kroku přihlášení průvodce vrátí nového rodiče zpět do přihlášky', async ({ page, problems, world }) => {
  const apply = `/parent/camps/${world.camp.campId}/apply`;

  await page.goto(apply);
  await waitForAppReady(page);
  await expect(page.locator('[data-step="auth"]')).toBeVisible();
  await continueWithGoogle(page, { email: uniqueEmail('parent'), sub: googleSubject() });
  await expect(page).toHaveURL(new RegExp(`${apply}$`));
  await waitForAppReady(page);
  await expect(page.locator('[data-step="auth"]')).toHaveCount(0);
  problems.assertClean();
});

test('zrušený výběr účtu u Googlu vrátí na přihlášení s vysvětlením', async ({ page, problems }) => {
  await page.goto('/auth/login');
  await waitForAppReady(page);
  await page.getByRole('button', { name: 'Pokračovat přes Google' }).click();
  await expect(page).toHaveURL(new RegExp(`^${E2E.fakeGoogleUrl}/authorize\\?`));
  await page.getByRole('button', { name: 'Zrušit' }).click();
  await expect(page).toHaveURL(/\/auth\/login$/);
  await expect(page.locator('[data-google-error]')).toContainText('Přihlášení přes Google jste zrušili.');
  problems.assertClean();
});
