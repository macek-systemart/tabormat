import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { E2E, uniqueEmail } from '../../support/env';
import { catalogWords } from '../../support/eventWords';
import { expect, test } from '../../support/fixtures';
import { waitForVerificationCode, waitForVerificationLink } from '../../support/mailpit';
import { waitForAppReady } from '../../support/ready';
import { enterVerificationCode, toast } from '../../support/ui';

// Ověření e-mailu kódem při registraci (D-059, B-010): registrace pošle 6místný kód (i jako odkaz), kód se zadá na
// stránce a účet ověří a přihlásí. Neověřený účet se nepřihlásí: přihlášení se správným heslem nabídne kód a nový kód.
// Kódy čte test z Mailpitu (jako majitel schránky), žádné obcházení ověření. Registrace v průvodci přihláškou projde
// journeys/organizer-to-payment, registrovaný e-mail flows/auth.

const WRONG_CODE = 'Kód nebo heslo nesouhlasí. Zkontrolujte je, nebo si pošlete nový kód.';

/** Registrace rodiče přes API bez ověření: účet čeká na kód z e-mailu. */
async function registerUnverifiedParent(request: Parameters<typeof api.call>[0]): Promise<string> {
  const email = uniqueEmail('parent');
  await api.call(request, 'POST', '/api/auth/register', {
    data: { email, password: E2E.password, role: api.UserRole.Parent },
    expectStatus: 202,
  });
  return email;
}

/** Jiný šestimístný kód než `code` (spolehlivě špatný). */
const otherCode = (code: string) => (code === '000000' ? '111111' : '000000');

async function registerParentViaForm(page: Page, email: string) {
  await page.goto('/auth/register');
  await waitForAppReady(page);
  await page.getByLabel(/^E-mail/).fill(email);
  await page.getByLabel(/^Heslo/).fill(E2E.password);
  await page.getByLabel(/^Potvrzení hesla/).fill(E2E.password);
  await page.getByRole('button', { name: 'Zaregistrovat se' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Ověřte svůj e-mail' })).toBeVisible();
}

test.describe('ověření e-mailu kódem', () => {
  test('registrace: špatný kód řekne proč, „Poslat nový kód“ starý kód zneplatní a nový ověří a přihlásí', async ({ page, problems, request }) => {
    problems.allowStatus('/api/auth/verify-email', 400); // záměrně špatný a starý kód
    const email = uniqueEmail('parent');
    await registerParentViaForm(page, email);
    const screen = page.locator('[data-register-verification]');
    await expect(screen).toContainText(email);
    const code = await waitForVerificationCode(request, email);

    // Pole kódu nabízí číselnou klávesnici a kód z e-mailu (WCAG 1.3.5).
    const input = page.getByLabel(/^Ověřovací kód/);
    await expect(input).toHaveAttribute('autocomplete', 'one-time-code');
    await expect(input).toHaveAttribute('inputmode', 'numeric');

    await enterVerificationCode(page, otherCode(code));
    await expect(page.locator('[data-verification-error]')).toContainText(WRONG_CODE);

    await page.getByRole('button', { name: 'Poslat nový kód' }).click();
    await expect(page.locator('[data-verification-info]')).toContainText('Předchozí kód přestal platit.');
    const newCode = await waitForVerificationCode(request, email, 2);
    if (newCode !== code) {
      await enterVerificationCode(page, code);
      await expect(page.locator('[data-verification-error]')).toContainText(WRONG_CODE);
    }

    // Kód jde vložit i s mezerou, jak ho rodič zkopíruje.
    await enterVerificationCode(page, `${newCode.slice(0, 3)} ${newCode.slice(3)}`);
    await expect(page).toHaveURL(/\/parent\/camps$/);
    await waitForAppReady(page);
    await expect(toast(page, 'E-mail je ověřený a jste přihlášeni.', 'success')).toBeVisible();
    await expect(page.getByRole('heading', { level: 1, name: `Katalog ${(await catalogWords(request)).genitive}` })).toBeVisible();
    problems.assertClean();
  });

  test('neověřený účet se nepřihlásí: správné heslo nabídne kód, kód přihlásí', async ({ page, problems, request }) => {
    problems.allowStatus('/api/auth/login', 403); // správné heslo neověřeného účtu
    const email = await registerUnverifiedParent(request);

    await page.goto('/auth/login');
    await waitForAppReady(page);
    await page.getByLabel(/^E-mail/).fill(email);
    await page.getByLabel(/^Heslo/).fill(E2E.password);
    await page.getByRole('button', { name: 'Přihlásit se', exact: true }).click();

    const screen = page.locator('[data-login-verification]');
    await expect(page.getByRole('heading', { level: 1, name: 'Ověřte svůj e-mail' })).toBeVisible();
    await expect(screen).toContainText(email);
    await expect(screen.getByRole('alert')).toContainText('Váš e-mail zatím není ověřený.');
    await expect(page).toHaveURL(/\/auth\/login$/);

    // Kód z registrace mohl vypršet: nový kód přijde e-mailem a přihlásí.
    await page.getByRole('button', { name: 'Poslat nový kód' }).click();
    await expect(page.locator('[data-verification-info]')).toBeVisible();
    await enterVerificationCode(page, await waitForVerificationCode(request, email, 2));
    await expect(page).toHaveURL(/\/parent\/camps$/);
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: `Katalog ${(await catalogWords(request)).genitive}` })).toBeVisible();
    problems.assertClean();
  });

  test('odkaz z e-mailu: kód je ve fragmentu, stránka chce heslo registrace a po kliknutí ověří a přihlásí', async ({ page, problems, request }) => {
    const email = await registerUnverifiedParent(request);
    const link = await waitForVerificationLink(request, email);
    const code = await waitForVerificationCode(request, email);
    // Kód nejde přes query (access log proxy, B-155), jen ve fragmentu, který prohlížeč serveru neposílá.
    expect(link).toContain(`/auth/verify-email#email=${encodeURIComponent(email)}&code=${code}`);
    expect(link).not.toContain('?');

    // Odkaz míří na frontend stacku (Frontend:BaseUrl API); test ho otevře na svém frontendu.
    await page.goto(`/auth/verify-email${link.slice(link.indexOf('#'))}`);
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: 'Ověření e-mailu' })).toBeVisible();
    await expect(page.locator('[data-verify-email-page]')).toContainText(email);
    await expect(page.getByLabel(/^Ověřovací kód/)).toHaveValue(code);
    // Kód nezůstane v adresním řádku ani historii.
    await expect(page).toHaveURL(/\/auth\/verify-email$/);

    // Samotný odkaz účet neověří (D-059): kód prokáže schránku, heslo registrace, že registrace patří tomu, kdo ověřuje.
    await page.getByRole('button', { name: 'Ověřit a přihlásit se' }).click();
    await expect(page.locator('[data-verification-password]')).toContainText('Heslo je povinné');
    await page.locator('[data-verification-password]').getByLabel(/^Heslo/).fill(E2E.password);
    await page.getByRole('button', { name: 'Ověřit a přihlásit se' }).click();
    await expect(page).toHaveURL(/\/parent\/camps$/);
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: `Katalog ${(await catalogWords(request)).genitive}` })).toBeVisible();
    problems.assertClean();
  });

  test('neúplný odkaz řekne, co dělat', async ({ page, problems }) => {
    await page.goto('/auth/verify-email');
    await waitForAppReady(page);

    await expect(page.locator('[data-verify-email-incomplete]')).toContainText('Odkaz pro ověření e-mailu je neúplný');
    await expect(page.getByRole('link', { name: 'Přihlásit se' })).toHaveAttribute('href', '/auth/login');
    problems.assertClean();
  });
});
