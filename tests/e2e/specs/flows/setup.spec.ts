import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { apiLogin, bearer } from '../../support/auth';
import { E2E, uniqueEmail } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { waitForSetupCode } from '../../support/mailpit';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';

// První nastavení instance (`/setup`): průvodce založí organizaci, vlastníka a odesílání e-mailů, vlastníka přihlásí a nechá ho přidat
// schránku, logo a barvu. E2E stack má `Instance__AllowMultipleOrganizers`, takže `/setup` zůstává otevřené i po založení (uzavření po
// prvním nastavení ověřují integrační testy s přepínačem vypnutým) a každý test zakládá vlastního vlastníka. „Nový SMTP server“ je Mailpit
// (`mailpit:1025`, přihlášení přijímá kdokoli, API má `MailSecurity__AllowPrivateHosts`); kód z e-mailu čte test z Mailpitu jako majitel
// schránky. Token stacku je `Setup__Token` v deploy/e2e/compose.yml (`E2E.setupToken`).

const SMTP_HOST = 'mailpit';
const SMTP_PORT = '1025';
/** Nikdo na tomhle portu v síti stacku neposlouchá: spojení se odmítne okamžitě. */
const CLOSED_PORT = '1';
const COLOR = '#1A7F4B';

/** Jiný šestimístný kód než `code` (spolehlivě špatný). */
const otherCode = (code: string) => (code === '000000' ? '111111' : '000000');

const owner = () => {
  const id = api.uid();
  return {
    email: uniqueEmail('setup'),
    organization: api.e2eName('Setup org'),
    smtpUsername: `e2e-setup-${id}`,
    smtpPassword: `tajne-${id}`,
    fromEmail: `e2e-${id}@vlastni-server.test`,
    fromName: `Orlíci e2e ${id}`,
  };
};

type Owner = ReturnType<typeof owner>;

const next = (page: Page) => page.getByRole('button', { name: 'Pokračovat' });

// Pole tokenu se jmenuje stejně jako nadpis kroku („Setup token“), o kterém krok říká, že ho popisuje, takže ho getByLabel najde dvakrát.
const tokenField = (page: Page) => page.locator('[data-setup-form="token"] input');

async function expectStep(page: Page, text: string) {
  await expect(page.locator('[data-setup-step-of]')).toContainText(text);
}

/** Po odpovědi serveru v kroku „Odesílání e-mailů“ jde fokus na nadpis kroku: tlačítko, které volání spustilo, zmizelo nebo bylo během něj vypnuté. */
async function expectMailStepHeadingFocused(page: Page, why: string) {
  await expect(page.getByRole('heading', { level: 2, name: 'Odesílání e-mailů' }), why).toBeFocused();
}

async function expectPageIsClean(page: Page, where: string) {
  expect(await seriousA11yViolations(page), `axe-core: ${where}`).toEqual([]);
  await expectNoHorizontalOverflow(page, where);
}

async function openSetup(page: Page) {
  await page.goto('/setup');
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: 'První nastavení Tabormatu' })).toBeVisible();
}

async function fillOrganization(page: Page, who: Owner) {
  await page.getByLabel(/^Název organizace/).fill(who.organization);
  await page.getByLabel(/^IČO/).fill('12345678');
  await page.getByLabel(/^Ulice/).fill('Táborská 1');
  await page.getByLabel(/^Město/).fill('Praha');
  await page.getByLabel(/^PSČ/).fill('110 00');
}

async function fillOwner(page: Page, who: Owner) {
  await page.getByLabel(/^E-mail vlastníka/).fill(who.email);
  await page.getByLabel(/^Heslo/).fill(E2E.password);
  await page.getByLabel(/^Potvrzení hesla/).fill(E2E.password);
}

/** Kroky token, organizace a vlastník, každý s „Pokračovat“; skončí na kroku „Odesílání e-mailů“. */
async function fillFirstSteps(page: Page, who: Owner, token: string) {
  await expectStep(page, 'Krok 1 z 6');
  await tokenField(page).fill(token);
  await next(page).click();

  await expectStep(page, 'Krok 2 z 6');
  await fillOrganization(page, who);
  await next(page).click();

  await expectStep(page, 'Krok 3 z 6');
  await fillOwner(page, who);
  await next(page).click();

  await expectStep(page, 'Krok 4 z 6');
}

async function fillSmtp(page: Page, who: Owner, port: string) {
  await page.getByLabel(/^Server \(SMTP\)/).fill(SMTP_HOST);
  await page.getByLabel(/^Port/).fill(port);
  await page.getByLabel(/^Uživatelské jméno/).fill(who.smtpUsername);
  await page.getByLabel(/^Heslo k SMTP serveru/).fill(who.smtpPassword);
  await page.getByLabel(/^Adresa odesílatele/).fill(who.fromEmail);
  await page.getByLabel(/^Jméno odesílatele/).fill(who.fromName);
}

test.describe('první nastavení instance', () => {
  test('od odkazu na přihlášení po přihlášeného vlastníka s vlastním SMTP, logem a barvou', async ({ page, problems, request }) => {
    problems.allowStatus('/api/setup/smtp-test', 403); // záměrně špatný token
    problems.allowStatus('/api/setup/complete', 400); // záměrně špatný kód
    const who = owner();

    await test.step('přihlášení nabízí odkaz na první nastavení, dokud je otevřené', async () => {
      await page.goto('/auth/login');
      await waitForAppReady(page);
      await page.getByRole('link', { name: 'Spustit první nastavení' }).click();
      await expect(page).toHaveURL(/\/setup$/);
      await waitForAppReady(page);
      await expect(page.getByRole('heading', { level: 1, name: 'První nastavení Tabormatu' })).toBeVisible();
      await expect(page.locator('[data-setup-closed]')).toHaveCount(0);
    });

    await test.step('prázdný token a prázdný název organizace se odmítnou hned, bez volání serveru', async () => {
      await expectPageIsClean(page, 'krok Setup token');
      await next(page).click();
      await expect(page.getByText('Zadejte setup token.')).toBeVisible();
      await tokenField(page).fill('spatny-setup-token');
      await next(page).click();
      await expectStep(page, 'Krok 2 z 6');
      await next(page).click();
      await expect(page.getByText('Název organizace je povinný.')).toBeVisible();
    });

    await test.step('špatný token vrátí průvodce na první krok a nic se nezaloží', async () => {
      await fillOrganization(page, who);
      await next(page).click();
      await fillOwner(page, who);
      await next(page).click();
      await expectStep(page, 'Krok 4 z 6');
      await expectPageIsClean(page, 'krok Odesílání e-mailů');
      await fillSmtp(page, who, SMTP_PORT);
      await page.getByRole('button', { name: 'Poslat ověřovací kód' }).click();

      await expectStep(page, 'Krok 1 z 6');
      await expect(page.locator('[data-setup-error]')).toBeVisible();
      await expect(page.getByRole('heading', { level: 2, name: 'Setup token' }), 'fokus jde na nadpis nového kroku').toBeFocused();
    });

    await test.step('správný token: zadané údaje zůstaly, kód přijde na adresu vlastníka přes nový server', async () => {
      await tokenField(page).fill(E2E.setupToken);
      await next(page).click();
      await next(page).click();
      await next(page).click();
      await expectStep(page, 'Krok 4 z 6');
      await expect(page.getByLabel(/^Server \(SMTP\)/)).toHaveValue(SMTP_HOST);
      await page.getByRole('button', { name: 'Poslat ověřovací kód' }).click();
      await expect(page.locator('[data-setup-code-sent]')).toContainText(who.email);
      await expectMailStepHeadingFocused(page, 'po odeslání kódu se fokus neztratí');
      await expectPageIsClean(page, 'zadání kódu');
    });

    await test.step('špatný kód řekne proč, nový kód ten první zneplatní a správný kód vlastníka založí a přihlásí', async () => {
      const code = await waitForSetupCode(request, who.email);
      const input = page.getByLabel(/^Ověřovací kód/);
      await expect(input).toHaveAttribute('autocomplete', 'one-time-code');
      await expect(input).toHaveAttribute('inputmode', 'numeric');

      await input.fill(otherCode(code));
      await page.getByRole('button', { name: 'Dokončit nastavení' }).click();
      await expect(page.locator('[data-setup-error]')).toContainText('Kód nesouhlasí.');
      await expectMailStepHeadingFocused(page, 'po špatném kódu se fokus neztratí');

      await page.getByRole('button', { name: 'Poslat nový kód' }).click();
      const newCode = await waitForSetupCode(request, who.email, 2);
      await input.fill(newCode);
      await page.getByRole('button', { name: 'Dokončit nastavení' }).click();

      await expectStep(page, 'Krok 5 z 6');
      await expect(page.locator('[data-mailbox-card]')).toBeVisible();
      await expect(page.getByRole('button', { name: 'Zpět' }), 'účet už existuje, zpět na údaje nejde').toHaveCount(0);
    });

    await test.step('schránka je nepovinná; logo a barva se uloží do profilu organizace', async () => {
      await expectPageIsClean(page, 'krok Schránka pro odpovědi');
      await next(page).click();
      await expectStep(page, 'Krok 6 z 6');

      await page.getByLabel(/^Barva organizace/).fill('zelena');
      await page.getByRole('button', { name: 'Uložit a dokončit' }).click();
      await expect(page.getByText('Barva musí mít tvar #RRGGBB, například #1A7F4B.')).toBeVisible();

      await page.getByLabel(/^Barva organizace/).fill(COLOR.toLowerCase());
      await page.locator('[data-setup-form="branding"] input[type="file"]').setInputFiles({ name: 'logo.png', mimeType: 'image/png', buffer: api.tinyPng() });
      await expectPageIsClean(page, 'krok Logo a barva');
      await page.getByRole('button', { name: 'Uložit a dokončit' }).click();

      await expect(page.locator('[data-setup-done]')).toContainText(who.organization);
      await expectPageIsClean(page, 'dokončené nastavení');
    });

    await test.step('vlastník je přihlášený a instance má jeho organizaci, ověřené vlastní SMTP, logo a barvu', async () => {
      await page.getByRole('link', { name: 'Pokračovat do aplikace' }).click();
      await expect(page).toHaveURL(/\/organizer\/dashboard$/);
      await waitForAppReady(page);

      const session = await apiLogin(request, who.email, E2E.password);
      expect(session.role).toBe('Organizer');
      const profile = await (await request.get(`${E2E.apiUrl}/api/organizers/${session.organizerId}`, { headers: bearer(session) })).json();
      expect(profile.organizationName).toBe(who.organization);
      expect(profile.contactEmail).toBe(who.email);
      expect(profile.brandColor, 'barva se uloží velkými písmeny').toBe(COLOR);
      expect(profile.logoUrl, 'logo je nahrané').toBeTruthy();
      expect(profile.billingInfo?.ico).toBe('12345678');

      const mail = await (await request.get(`${E2E.apiUrl}/api/organizers/${session.organizerId}/mail-settings`, { headers: bearer(session) })).json();
      expect(mail.host).toBe(SMTP_HOST);
      expect(mail.ownFromEmail).toBe(who.fromEmail);
      expect(mail.verifiedAt, 'vlastní SMTP je ověřené kódem').toBeTruthy();
      expect(mail.hasPassword).toBe(true);
    });

    problems.assertClean();
  });

  test('server, který kód nepřijal, průvodce vysvětlí kategorií a údaje nechá k opravě', async ({ page, problems, request }) => {
    const who = owner();
    await openSetup(page);
    await fillFirstSteps(page, who, E2E.setupToken);
    await fillSmtp(page, who, CLOSED_PORT);

    await page.getByRole('button', { name: 'Poslat ověřovací kód' }).click();

    const failure = page.locator('[data-setup-smtp-failure]');
    await expect(failure).toContainText('Server neodpovídá');
    await expect(failure).toContainText('Zkontrolujte adresu serveru a port');
    await expectMailStepHeadingFocused(page, 'po odmítnutí serverem se fokus neztratí');
    await expect(page.locator('[data-setup-code-sent]'), 'bez doručeného kódu se kód zadat nedá').toHaveCount(0);
    await expect(page.getByLabel(/^Server \(SMTP\)/)).toHaveValue(SMTP_HOST);
    await expectPageIsClean(page, 'server nepřijal kód');

    // Oprava portu pustí kód dál. Test nastavení dokončí, protože adresa s nedokončeným nastavením zabírá místo v limitu kódů na hodinu
    // (API v e2e stacku běží celý běh) a nepoužitých adres je nejvýš 10 naráz.
    await page.getByLabel(/^Port/).fill(SMTP_PORT);
    await page.getByRole('button', { name: 'Poslat ověřovací kód' }).click();
    await expect(page.locator('[data-setup-code-sent]')).toContainText(who.email);
    await page.getByLabel(/^Ověřovací kód/).fill(await waitForSetupCode(request, who.email));
    await page.getByRole('button', { name: 'Dokončit nastavení' }).click();
    await expectStep(page, 'Krok 5 z 6');
    problems.assertClean();
  });
});
