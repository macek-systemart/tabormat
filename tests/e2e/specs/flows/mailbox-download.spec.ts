import type { Locator, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { execSql } from '../../support/db';
import { expect, test } from '../../support/fixtures';
import { createMailbox, MAILBOX_SERVER, putMail, type Mailbox } from '../../support/greenmail';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { allowSandboxFrameNotice } from '../../support/sandboxFrame';
import { toast } from '../../support/ui';

// D-100 (E5): příchozí pošta přichází jen z vlastní schránky pořadatele: zadá v aplikaci IMAP nebo POP3 schránku a API z ní každé 2 s
// (v e2e stacku, jinak 5 minut) stáhne jen poštu, která přišla po zapnutí, jen pro čtení. „Jeho schránka“ je GreenMail ve stacku
// (greenmail:3143 IMAP, greenmail:3110 POP3, bez TLS; API i spec ho obsluhují přes support/greenmail.ts). Stažená pošta se ověřuje
// v databázi stacku: zpráva se zpracuje na přijatý e-mail (`InboundEmails`) pořadatele. Každý test má vlastní schránku a vlastního pořadatele.

/** Kolik přijatých e-mailů ze zdroje (`Imap`, `Pop3`) má pořadatel od odesílatele. */
const downloaded = (organizerId: string, source: 'Imap' | 'Pop3', from: string) =>
  execSql(
    'SELECT 1 FROM "InboundEmails" e JOIN "InboundMessages" m ON m."Id" = e."InboundMessageId" ' +
      'WHERE m."OrganizerId" = $1 AND m."Source" = $2 AND e."FromAddress" = $3',
    [organizerId, source, from],
  );

/** Počká, až dotaz vrátí očekávaný počet řádků; stahování a zpracování běží na pozadí. */
async function waitForRows(count: () => Promise<number>, expected: number, what: string, timeoutMs = 45_000): Promise<void> {
  const deadline = Date.now() + timeoutMs;
  let last = await count();
  while (last !== expected && Date.now() < deadline) {
    await new Promise((resolve) => setTimeout(resolve, 250));
    last = await count();
  }
  expect(last, what).toBe(expected);
}

async function openMailSettings(page: Page) {
  await page.goto('/organizer/mail-settings');
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: 'Nastavení pošty' })).toBeVisible();
  await expect(page.locator('[data-mailbox-card]')).toBeVisible();
}

const card = (page: Page): Locator => page.locator('[data-mailbox-card]');
const state = (page: Page): Locator => page.locator('[data-mailbox-state]');
const saveButton = (page: Page): Locator => card(page).getByRole('button', { name: 'Uložit a vyzkoušet' });

/** Bez uložené schránky je karta jen věta a tlačítko, formulář se otevře až jím (B-295); s uloženou schránkou je formulář hned vidět. */
async function openSetup(page: Page) {
  const setup = card(page).getByRole('button', { name: 'Nastavit stahování ze schránky' });
  if ((await setup.count()) > 0) {
    await setup.click();
  }
  await expect(card(page).locator('[data-mailbox-form]')).toBeVisible();
}

/** Vyplní formulář schránky (pole podle popisků, jak je vidí čtečka). Server GreenMailu nemá TLS, API ho díky E2E nastavení pustí i se STARTTLS. */
async function fillMailbox(page: Page, mailbox: Mailbox, options: { protocol?: 'Imap' | 'Pop3'; password?: string; port?: number } = {}) {
  const protocol = options.protocol ?? 'Imap';
  await openSetup(page);
  const form = card(page);
  await form.locator(`[data-mailbox-protocol-option="${protocol}"]`).check();
  await form.getByLabel(protocol === 'Imap' ? /^Server \(IMAP\)/ : /^Server \(POP3\)/).fill(MAILBOX_SERVER.host);
  await form.getByLabel('Zabezpečení').selectOption('StartTls');
  await form.getByLabel(/^Port/).fill(String(options.port ?? (protocol === 'Imap' ? MAILBOX_SERVER.imapPort : MAILBOX_SERVER.pop3Port)));
  await form.getByLabel(/^Uživatelské jméno/).fill(mailbox.login);
  await form.getByLabel(/^Heslo/).fill(options.password ?? mailbox.password);
}

async function expectPageIsClean(page: Page, where: string) {
  expect(await seriousA11yViolations(page), `axe-core: ${where}`).toEqual([]);
  await expectNoHorizontalOverflow(page, where);
}

test.describe('pošta z vlastní schránky pořadatele', () => {
  // „Nastavení pošty“ vykresluje náhled podpisu v rámu se sandboxem.
  test.beforeEach(({ problems }) => allowSandboxFrameNotice(problems));

  test('IMAP: uložení a zkouška, stáhne se jen pošta po zapnutí a „Stáhnout hned“', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const mailbox = await createMailbox();
    // Zpráva, která ve schránce leží ještě před zapnutím: zůstane, kde je (stahuje se jen to, co přijde po zapnutí).
    const before = await putMail(mailbox, { recipients: [mailbox.address] });

    await useSession(page, org);
    await openMailSettings(page);

    await test.step('výchozí stav: schránka není uložená, karta je věta a tlačítko; formulář po něm je prázdný a varuje před programem, který poštu maže', async () => {
      await expect(card(page)).toHaveAttribute('data-mailbox-card', 'none');
      await expect(card(page).locator('[data-mailbox-form]'), 'formulář čeká za tlačítkem').toHaveCount(0);
      await expect(card(page).locator('[data-mailbox-warnings]')).toHaveCount(0);
      await expect(card(page)).toContainText('nic nemaže ani neoznačuje jako přečtenou');
      await expectPageIsClean(page, 'nastavení pošty bez schránky, formulář zavřený');
      await card(page).getByRole('button', { name: 'Nastavit stahování ze schránky' }).click();
      await expect(card(page).locator('[data-mailbox-form]'), 'fokus přejde z tlačítka, které zmizelo, do formuláře').toBeFocused();
      await expect(state(page)).toHaveAttribute('data-mailbox-state', 'none');
      await expect(card(page).locator('[data-mailbox-warnings]')).toContainText('Nechte poštu na serveru.');
      await expect(card(page).getByRole('button', { name: 'Odstranit schránku' })).toHaveCount(0);
      await expect(card(page).getByRole('button', { name: 'Stáhnout hned' })).toHaveCount(0);
    });

    await test.step('„Uložit a vyzkoušet“ uloží schránku, přihlásí se a zapne stahování; heslo se nevrací', async () => {
      await fillMailbox(page, mailbox);
      await saveButton(page).click();
      await expect(toast(page, 'Schránka je ověřená. Tabormat z ní stahuje novou poštu.', 'success')).toBeVisible();
      await expect(card(page).locator('[data-mailbox-test-result="success"]')).toContainText('je v ní 1 zpráva');
      await expect(state(page)).toHaveAttribute('data-mailbox-state', 'active');
      await expect(card(page).locator('[data-mailbox-banner]')).toHaveCount(0);
      await expect(saveButton(page), 'fokus zůstane na tlačítku').toBeFocused();
      await expect(card(page).getByLabel(/^Heslo/)).toHaveValue('');
      await expect(card(page)).toContainText('Heslo je uložené');
      await expectPageIsClean(page, 'nastavení pošty se schránkou');
    });

    await test.step('nová pošta se stáhne, starší zůstane ve schránce', async () => {
      const arrived = await putMail(mailbox, { recipients: [mailbox.address] });
      await waitForRows(() => downloaded(org.organizerId, 'Imap', arrived.from), 1, 'nová zpráva se stáhne');
      expect(await downloaded(org.organizerId, 'Imap', before.from), 'zpráva z doby před zapnutím se nestáhla').toBe(0);
    });

    await test.step('stav schránky ukáže poslední úspěšné stažení', async () => {
      await page.reload();
      await waitForAppReady(page);
      await expect(state(page)).toHaveAttribute('data-mailbox-state', 'active');
      await expect(state(page)).toContainText('Poslední úspěšné stažení');
    });

    await test.step('„Stáhnout hned“ spustí kolo a pošta se stáhne', async () => {
      const arrived = await putMail(mailbox, { recipients: [mailbox.address] });
      await card(page).getByRole('button', { name: 'Stáhnout hned' }).click();
      await expect(card(page).locator('[data-mailbox-polled]')).toBeVisible();
      await waitForRows(() => downloaded(org.organizerId, 'Imap', arrived.from), 1, 'zpráva se stáhne');
    });

    await test.step('odstranění schránky smaže uložené údaje, stažená pošta zůstane', async () => {
      await card(page).getByRole('button', { name: 'Odstranit schránku' }).click();
      const dialog = page.getByRole('dialog', { name: 'Odstranit schránku?' });
      await expect(dialog).toBeVisible();
      await dialog.getByRole('button', { name: 'Odstranit' }).click();
      await expect(toast(page, 'Schránka byla odstraněna. Stažená pošta zůstává v Tabormatu.', 'success')).toBeVisible();
      await expect(card(page)).toHaveAttribute('data-mailbox-card', 'none');
      await expect(card(page).getByRole('button', { name: 'Nastavit stahování ze schránky' }), 'bez schránky je zase jen věta a tlačítko').toBeVisible();
      await expect(card(page).locator('[data-mailbox-form]')).toHaveCount(0);
      await expect(card(page).getByRole('button', { name: 'Odstranit schránku' })).toHaveCount(0);
      expect(await execSql('SELECT 1 FROM "OrganizerMailboxes" WHERE "OrganizerId" = $1', [org.organizerId]), 'řádek schránky je pryč').toBe(0);
      expect(await execSql('SELECT 1 FROM "InboundMessages" WHERE "OrganizerId" = $1 AND "Source" = \'Imap\'', [org.organizerId]), 'stažená pošta zůstala').toBe(2);
    });
    problems.assertClean();
  });

  test('POP3: stáhne se jen pošta po zapnutí a nic se nesmaže', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const mailbox = await createMailbox();
    const before = await putMail(mailbox, { recipients: [mailbox.address] });

    await useSession(page, org);
    await openMailSettings(page);

    await test.step('POP3 nemá složku a nabízí stejné zabezpečení', async () => {
      await openSetup(page);
      await card(page).locator('[data-mailbox-protocol-option="Pop3"]').check();
      await expect(card(page).getByLabel(/^Server \(POP3\)/)).toBeVisible();
      await expect(card(page).getByLabel('Složka')).toHaveCount(0);
      await expect(card(page).locator('[data-mailbox-warnings]')).toContainText('POP3 čte celou schránku');
    });

    await test.step('uložení a zkouška schránky přes POP3', async () => {
      await fillMailbox(page, mailbox, { protocol: 'Pop3' });
      await saveButton(page).click();
      await expect(toast(page, 'Schránka je ověřená. Tabormat z ní stahuje novou poštu.', 'success')).toBeVisible();
      await expect(card(page).locator('[data-mailbox-test-result="success"]')).toContainText('je v ní 1 zpráva');
      await expect(state(page)).toHaveAttribute('data-mailbox-state', 'active');
    });

    await test.step('nová pošta se stáhne, starší ne', async () => {
      const arrived = await putMail(mailbox, { recipients: [mailbox.address] });
      await waitForRows(() => downloaded(org.organizerId, 'Pop3', arrived.from), 1, 'nová zpráva se stáhne');
      expect(await downloaded(org.organizerId, 'Pop3', before.from), 'zpráva z doby před zapnutím se nestáhla').toBe(0);
    });
    problems.assertClean();
  });

  test('špatné heslo a nedostupný server se řeknou kategorií s radou; po opravě schránka funguje', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const mailbox = await createMailbox();

    await useSession(page, org);
    await openMailSettings(page);

    await test.step('špatné heslo: výsledek stojí u tlačítka a schránka zůstane neověřená', async () => {
      await fillMailbox(page, mailbox, { password: 'spatne-heslo' });
      await saveButton(page).click();
      const result = card(page).locator('[data-mailbox-test-result="failure"]');
      await expect(result).toBeVisible();
      await expect(result).toContainText('Server odmítl přihlášení');
      await expect(result).not.toContainText('spatne-heslo');
      await expect(result, 'výsledek testu je vidět u tlačítka').toBeInViewport();
      await expect(state(page)).toHaveAttribute('data-mailbox-state', 'unverified');
      await expect(saveButton(page), 'fokus se vrátí na tlačítko').toBeFocused();
      await expect(toast(page, /Schránka je ověřená/)).toHaveCount(0);
      await expectPageIsClean(page, 'nastavení pošty po neúspěšné zkoušce');
    });

    await test.step('server, který neposlouchá: jiná kategorie', async () => {
      await card(page).getByLabel(/^Port/).fill('1');
      await card(page).getByLabel(/^Heslo/).fill(mailbox.password);
      await saveButton(page).click();
      const result = card(page).locator('[data-mailbox-test-result="failure"]');
      await expect(result).toContainText('Server neodpovídá');
      await expect(state(page)).toHaveAttribute('data-mailbox-state', 'unverified');
    });

    await test.step('po opravě údajů zkouška projde a stahování běží', async () => {
      await card(page).getByLabel(/^Port/).fill(String(MAILBOX_SERVER.imapPort));
      await card(page).getByLabel(/^Heslo/).fill(mailbox.password);
      await saveButton(page).click();
      await expect(toast(page, 'Schránka je ověřená. Tabormat z ní stahuje novou poštu.', 'success')).toBeVisible();
      await expect(card(page).locator('[data-mailbox-test-result="failure"]')).toHaveCount(0);
      await expect(state(page)).toHaveAttribute('data-mailbox-state', 'active');
      const arrived = await putMail(mailbox, { recipients: [mailbox.address] });
      await waitForRows(() => downloaded(org.organizerId, 'Imap', arrived.from), 1, 'zpráva se stáhne');
    });
    problems.assertClean();
  });

  test('vypnutá po opakovaných selháních: červený pruh a „Zapnout stahování znovu“ naváže, kde skončilo', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const mailbox = await createMailbox();

    await useSession(page, org);
    await openMailSettings(page);
    await fillMailbox(page, mailbox);
    await saveButton(page).click();
    await expect(state(page)).toHaveAttribute('data-mailbox-state', 'active');

    await test.step('platforma schránku po 10 selháních vypne (stav ze stahování, které selhává, vyrobí databáze)', async () => {
      // Deset selhání po sobě by trvalo přes hodinu (odstup se zdvojnásobuje); stav, který po nich zůstane, se zapíše přímo. Nulový nájem
      // zahodí zápis případného právě běžícího kola (plot), takže ho kolo nepřepíše.
      const changed = await execSql(
        'UPDATE "OrganizerMailboxes" SET "Enabled" = false, "DisabledReason" = \'TooManyFailures\', "ConsecutiveFailures" = 10, ' +
          '"LastErrorCategory" = \'AuthenticationFailed\', "LastPolledAt" = now(),"NextPollAt" = NULL, "LeaseUntil" = NULL ' +
          'WHERE "OrganizerId" = $1',
        [org.organizerId],
      );
      expect(changed).toBe(1);
      await page.reload();
      await waitForAppReady(page);
      const banner = card(page).locator('[data-mailbox-banner="disabled"]');
      await expect(banner).toBeVisible();
      await expect(banner.locator('[data-mailbox-banner-text]')).toContainText('10× po sobě selhala');
      await expect(banner.locator('[data-mailbox-banner-text]')).toContainText('selhala: server odmítl přihlášení');
      await expect(banner.locator('[data-mailbox-banner-text]'), 'pruh říká jen co se stalo a radu, podmínky o jiné schránce jsou u formuláře (B-297)').not.toContainText('pokud neměníte');
      await expect(state(page)).toHaveAttribute('data-mailbox-state', 'disabled');
      await expect(card(page).getByRole('checkbox', { name: 'Stahovat poštu z této schránky' }), 'vypnutou schránku zapíná tlačítko v pruhu').toHaveCount(0);
      await expectPageIsClean(page, 'nastavení pošty s vypnutou schránkou');
    });

    await test.step('pošta, která mezitím přišla, se po zapnutí stáhne', async () => {
      const arrived = await putMail(mailbox, { recipients: [mailbox.address] });
      expect(await downloaded(org.organizerId, 'Imap', arrived.from), 'vypnutá schránka nestahuje').toBe(0);
      await card(page).getByRole('button', { name: 'Zapnout stahování znovu' }).click();
      await expect(toast(page, 'Schránka je ověřená. Tabormat z ní stahuje novou poštu.', 'success')).toBeVisible();
      await expect(card(page).locator('[data-mailbox-banner]')).toHaveCount(0);
      await expect(state(page)).toHaveAttribute('data-mailbox-state', 'active');
      await waitForRows(() => downloaded(org.organizerId, 'Imap', arrived.from), 1, 'zpráva z doby vypnutí se stáhne');
    });
    problems.assertClean();
  });
});
