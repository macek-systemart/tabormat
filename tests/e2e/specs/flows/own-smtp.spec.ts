import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { expectOrganizerSender, waitForMail } from '../../support/mailpit';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { allowSandboxFrameNotice } from '../../support/sandboxFrame';
import { toast } from '../../support/ui';

// D-095, D-097 (E4b): pořadatel nastaví vlastní SMTP server v „Nastavení pošty“, test spojení (uložení + zkušební e-mail)
// ho ověří a další e-mail rodiči odejde z jeho adresy přes jeho server. V e2e stacku je „jeho server“ Mailpit
// (`mailpit:1025`, přihlášení přijímá kdokoli, API má `MailSecurity__AllowPrivateHosts`). Každý test má vlastní
// přihlašovací jméno: jistič je po serveru a přihlášení, jeden test by druhému nezpůsobil odklad.
//
// Scénář „server nedostupný“ ověřuje to, co jde v e2e vymezit jen na vlastní SMTP: server, který neprošel testem, se
// nepoužije, e-mail odejde přes SMTP instance a pořadatel to vidí v banneru (stránka i Přehled). Selhání ověřeného serveru
// (jistič, kategorie, žádná záloha jinou cestou) pokrývají integrační testy; chaos v Mailpitu nejde omezit
// na vlastní SMTP (SMTP instance míří na tentýž Mailpit), proto se tu nezapíná (D-097).

const OWN_SMTP_HOST = 'mailpit';
const OWN_SMTP_PORT = '1025';
/** Nikdo na tomhle portu v síti stacku neposlouchá: spojení se odmítne okamžitě. */
const CLOSED_PORT = '1';

const unique = () => api.uid();

const ownServer = () => {
  const id = unique();
  return {
    username: `e2e-own-smtp-${id}`,
    password: `tajne-${id}`,
    fromEmail: `e2e-${id}@vlastni-server.test`,
    fromName: `Orlíci e2e ${id}`,
  };
};

async function openMailSettings(page: Page) {
  await page.goto('/organizer/mail-settings');
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: 'Nastavení pošty' })).toBeVisible();
}

/** Vyplní formulář vlastního serveru (pole podle popisků, jak je vidí čtečka); vyplněný server znamená „odesílat přes vlastní server“. */
async function fillOwnServer(page: Page, server: ReturnType<typeof ownServer>, port: string) {
  const form = page.locator('[data-own-smtp-form]');
  await expect(form).toBeVisible();
  await form.getByLabel(/^Server \(SMTP\)/).fill(OWN_SMTP_HOST);
  await form.getByLabel(/^Port/).fill(port);
  await form.getByLabel(/^Uživatelské jméno/).fill(server.username);
  await form.getByLabel(/^Heslo/).fill(server.password);
  await form.getByLabel(/^Adresa odesílatele/).fill(server.fromEmail);
  await form.getByLabel(/^Jméno odesílatele/).fill(server.fromName);
}

async function expectPageIsClean(page: Page, where: string) {
  expect(await seriousA11yViolations(page), `axe-core: ${where}`).toEqual([]);
  await expectNoHorizontalOverflow(page, where);
}

test.describe('vlastní SMTP server pořadatele', () => {
  // „Nastavení pošty“ vykresluje náhled podpisu v rámu se sandboxem.
  test.beforeEach(({ problems }) => allowSandboxFrameNotice(problems));

  test('nastavení, test spojení a e-mail rodiči z adresy pořadatele s odpověďmi do jeho schránky', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const server = ownServer();

    await useSession(page, org);
    await openMailSettings(page);

    await test.step('výchozí stav: bez vlastního serveru odesílá SMTP instance, formulář serveru je prázdný', async () => {
      await expect(page.locator('[data-mail-sending-without-own]')).toContainText('odcházejí přes SMTP server této instalace Tabormatu');
      await expect(page.locator('[data-own-smtp-form]').getByLabel(/^Server \(SMTP\)/)).toHaveValue('');
      await expect(page.locator('[data-own-smtp-state]')).toHaveText('Vlastní server není nastavený.');
      await expect(page.locator('[data-mail-sending-card]').getByRole('button', { name: 'Uložit', exact: true }), 'bez serveru se jen ukládá').toBeVisible();
      await expect(page.locator('[data-own-smtp-banner]')).toHaveCount(0);
      await expect(page.locator('[data-own-smtp-unavailable]'), 'e2e stack má klíč k heslům').toHaveCount(0);
    });

    await test.step('„Otestovat a uložit“ uloží server, pošle zkušební e-mail a server je ověřený', async () => {
      await fillOwnServer(page, server, OWN_SMTP_PORT);
      await expect(page.locator('[data-own-smtp-state]')).toHaveAttribute('data-own-smtp-state', 'unverified');
      await page.getByRole('button', { name: 'Otestovat a uložit' }).click();
      await expect(toast(page, 'Server je ověřený. E-maily rodičům teď odcházejí přes váš server.', 'success')).toBeVisible();
      await expect(page.locator('[data-own-smtp-state]')).toHaveAttribute('data-own-smtp-state', 'verified');
      await expect(page.locator('[data-own-smtp-banner]')).toHaveCount(0);
      await expect(page.locator('[data-own-smtp-test-result]')).toHaveCount(0);
      await expect(page.getByRole('button', { name: 'Otestovat a uložit' }), 'fokus zůstane na tlačítku').toBeFocused();
      // Heslo se po uložení nevrací a v poli nezůstává.
      await expect(page.locator('[data-own-smtp-form]').getByLabel(/^Heslo/)).toHaveValue('');
      await expect(page.locator('[data-own-smtp-form]')).toContainText('Heslo je uložené');
      await expectPageIsClean(page, 'nastavení pošty s ověřeným serverem');

      // Zkušební e-mail šel na kontaktní e-mail pořadatele z adresy, kterou pořadatel zadal.
      const testMail = await waitForMail(request, org.email, 'Zkušební e-mail z Tabormatu');
      expect(testMail.From.Address, 'zkušební e-mail odešel z adresy pořadatele').toBe(server.fromEmail);
    });

    await test.step('odpovědi do vlastní schránky se uloží samostatně a ověření serveru zůstane', async () => {
      await page.getByRole('radio', { name: /Do mé schránky/ }).check();
      await page.getByRole('button', { name: 'Uložit odpovědi' }).click();
      await expect(toast(page, 'Nastavení odpovědí bylo uloženo.', 'success')).toBeVisible();
      await expect(page.locator('[data-own-smtp-state]')).toHaveAttribute('data-own-smtp-state', 'verified');
      await expect(page.locator('[data-own-mailbox-address]')).toHaveText(server.fromEmail);
    });

    await test.step('po obnovení stránky platí uložené nastavení (heslo se nevrací)', async () => {
      await page.reload();
      await waitForAppReady(page);
      await expect(page.getByRole('radio', { name: /Do mé schránky/ })).toBeChecked();
      await expect(page.locator('[data-own-smtp-form]').getByLabel(/^Server \(SMTP\)/)).toHaveValue(OWN_SMTP_HOST);
      await expect(page.locator('[data-own-smtp-form]').getByLabel(/^Uživatelské jméno/)).toHaveValue(server.username);
      await expect(page.locator('[data-own-smtp-form]').getByLabel(/^Heslo/)).toHaveValue('');
      await expect(page.locator('[data-own-smtp-state]')).toHaveAttribute('data-own-smtp-state', 'verified');
    });

    await test.step('další e-mail rodiči odejde z adresy pořadatele přes jeho server, odpovědi jdou do jeho schránky', async () => {
      const application = await api.seedSubmittedApplication(request, camp);
      const mail = await waitForMail(request, application.parent.email, 'Přihláška přijata ke zpracování');
      expect(mail.From.Address, 'From: adresa pořadatele, ne adresa instance').toBe(server.fromEmail);
      expect(mail.From.Name, 'From: jméno odesílatele z nastavení').toBe(server.fromName);
      expect((mail.ReplyTo ?? []).map((a) => a.Address), 'Reply-To: vlastní schránka pořadatele').toEqual([server.fromEmail]);
    });
    problems.assertClean();
  });

  test('server, který neprošel testem, se nepoužije: e-mail odejde SMTP instance a pořadatel to uvidí v banneru', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const server = ownServer();

    await useSession(page, org);
    await openMailSettings(page);

    await test.step('test serveru s uzavřeným portem selže: banner řekne proč, server zůstane neověřený', async () => {
      await fillOwnServer(page, server, CLOSED_PORT);
      await page.getByRole('button', { name: 'Otestovat a uložit' }).click();
      const banner = page.locator('[data-own-smtp-banner="failure"]');
      await expect(banner).toBeVisible();
      await expect(banner).toContainText('Váš vlastní SMTP server nefunguje');
      await expect(banner).toContainText('Server neodpovídá');
      await expect(banner, 'po selhaném testu se banner přečte hned').toHaveAttribute('role', 'alert');
      // UX review E4b: banner nahoře stránky je po testu mimo výhled, výsledek proto stojí i nad tlačítkem a fokus se na
      // tlačítko vrátí (během testu je vypnuté a fokus by spadl na stránku).
      const result = page.locator('[data-own-smtp-test-result="failure"]');
      await expect(result, 'výsledek testu je vidět u tlačítka').toBeInViewport();
      await expect(result).toContainText('Server neodpovídá');
      await expect(page.getByRole('button', { name: 'Otestovat a uložit' })).toBeFocused();
      await expect(page.locator('[data-own-smtp-state]')).toHaveAttribute('data-own-smtp-state', 'unverified');
      await expect(toast(page, /Server je ověřený/)).toHaveCount(0);
      await expectPageIsClean(page, 'nastavení pošty s neúspěšným testem');
    });

    await test.step('další e-mail rodiči odejde SMTP instance s Reply-To na kontaktní e-mail pořadatele', async () => {
      const application = await api.seedSubmittedApplication(request, camp);
      const mail = await waitForMail(request, application.parent.email, 'Přihláška přijata ke zpracování');
      await expectOrganizerSender(request, mail, { replyTo: org.email, replyToName: org.organizationName });
      expect(mail.From.Address).not.toBe(server.fromEmail);
    });

    await test.step('Přehled pořadatele ukáže banner s odkazem do nastavení pošty', async () => {
      await page.goto('/organizer/dashboard');
      await waitForAppReady(page);
      const banner = page.locator('[data-own-smtp-banner="failure"]');
      await expect(banner).toBeVisible();
      await expect(banner).toContainText('Server neodpovídá');
      await expect(banner, 'na Přehledu je banner stálá poznámka, ne alert').not.toHaveAttribute('role', 'alert');
      await expect(page.locator('[data-dashboard-link]').first()).toBeVisible();
      await banner.getByRole('link', { name: 'Otevřít Nastavení pošty' }).click();
      await expect(page).toHaveURL(/\/organizer\/mail-settings$/);
      await expect(page.getByRole('heading', { level: 1, name: 'Nastavení pošty' })).toBeVisible();
    });

    await test.step('odebrání vlastního serveru (prázdné pole Server) banner odstraní', async () => {
      // Po proklikání z Přehledu se na stránce objeví rám náhledu podpisu (sandbox); networkidle (waitForAppReady) se pak
      // nedočká, dokud Playwright nedostane stav rámu. Stačí počkat, až se načte stav vlastního serveru.
      await expect(page.locator('[data-own-smtp-state]')).toBeVisible();
      await page.locator('[data-own-smtp-form]').getByLabel(/^Server \(SMTP\)/).fill('');
      // Na stránce je víc tlačítek „Uložit“ (karta podpisu, odpovědi): hledá se jen v kartě odesílání.
      await page.locator('[data-mail-sending-card]').getByRole('button', { name: 'Uložit', exact: true }).click();
      await expect(toast(page, 'E-maily rodičům budou odcházet přes SMTP server této instalace.', 'success')).toBeVisible();
      await expect(page.locator('[data-own-smtp-banner]')).toHaveCount(0);
      await expect(page.locator('[data-own-smtp-state]')).toHaveText('Vlastní server není nastavený.');
    });
    problems.assertClean();
  });
});
