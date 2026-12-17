import type { APIRequestContext, Locator, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession, type Session } from '../../support/auth';
import { newContextLikeProject } from '../../support/contexts';
import { E2E } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { callMcpTool, connectViaApi, disconnectApps } from '../../support/oauth';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';

// Nastavení AI asistenta instance (`/ai-asistent/nastroje`): pořadatel vypne jeden nástroj (volání AI aplikace se odmítne větou, kde ho zapnout,
// a po obnovení stránky je vypnutý dál), vypne celý AI asistent (metadata OAuth a MCP odpoví 404, stránka AI asistenta to řekne místo návodu, rodič
// položku v menu nevidí; připojení zůstanou a po zapnutí fungují bez nového připojení) a zapne automatické použití návrhů (karta i varování
// vyjmenují, co se automaticky nepoužije; „Zrušit“ nic nezmění, Enter v poli hesla nic nepotvrdí, špatné heslo a zamčené ověření řekne varování
// u pole, „Zapnout“ ano; čistý návrh AI se pak použije hned a stránka AI asistenta ho ukáže jako „Použito automaticky“; uložení, které se střetne
// s jinou změnou, načte aktuální stav). Přístup AI ke všem údajům se zapne po jednom potvrzení bez hesla („Zrušit“ nic nezmění), platí hned i pro
// připojenou AI aplikaci rodiče (přečte obsah svého dokumentu, před zapnutím ne) a stránka AI asistenta pak řekne, co AI uvidí; vypnutí ho hned vezme.
// Nastavení platí pro celou instanci, proto spec běží v projektu platform-wide po ostatních (playwright.config.ts) a po každém testu vše vrátí.

test.describe.configure({ mode: 'serial' });

/** Pořadatel testu, kterým se po testu nastavení vrátí (i po vypršení času testu, kdy `finally` už neběží). */
let owner: Session | undefined;

test.afterEach(async ({ request }) => {
  if (owner) await restore(request, owner);
  owner = undefined;
});

/** Pořadatel testu; nejdřív vrátí nastavení, které mohl nechat přerušený dřívější běh na sdíleném stacku. */
async function ownerOf<T extends Session>(request: APIRequestContext, account: Promise<T>): Promise<T> {
  const org = await account;
  owner = org;
  await restore(request, org);
  return org;
}

interface Settings {
  enabled: boolean;
  autoApplyProposals: boolean;
  tools: Array<{ name: string; enabled: boolean }>;
}

/** Výchozí stav instance: AI asistent zapnutý, návrhy čekají na pořadatele, citlivé údaje jsou před AI skryté, všechny nástroje zapnuté. */
async function restore(request: APIRequestContext, org: Session) {
  await api.call(request, 'PUT', '/api/mcp/settings', { session: org, data: { enabled: true, autoApplyProposals: false, allowSensitiveData: false } });
  const settings = (await (await api.call(request, 'GET', '/api/mcp/settings', { session: org })).json()) as Settings;
  const off = settings.tools.filter((tool) => !tool.enabled).map((tool) => ({ name: tool.name, enabled: true }));
  if (off.length > 0) await api.call(request, 'PUT', '/api/mcp/settings/tools', { session: org, data: { tools: off } });
}

async function openSettings(page: Page) {
  await page.goto('/ai-asistent');
  await waitForAppReady(page);
  await page.locator('[data-ai-tools-link]').click();
  await expect(page).toHaveURL(/\/ai-asistent\/nastroje$/);
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Nástroje a nastavení');
}

/** Přepínač (Toggle) s popiskem `name` uvnitř `scope`. */
function switchIn(scope: Locator, name: string): Locator {
  return scope.getByRole('switch', { name, exact: true });
}

/** Přepínač se kliká přes svůj popisek: samotný input je vizuálně skrytý (vnitřní lokátor `has` se hledá uvnitř popisku, proto od stránky). */
async function flip(scope: Locator, name: string) {
  await scope.locator('label').filter({ has: scope.page().getByRole('switch', { name, exact: true }) }).click();
}

/** Uložení nastavení AI asistenta z karty (generovaný klient píše `api/mcp/settings`), bez `/tools`. */
const SETTINGS_PUT = /\/api\/mcp\/settings$/i;

async function protectedResourceStatus(request: APIRequestContext): Promise<number> {
  return (await request.get(`${E2E.apiUrl}/.well-known/oauth-protected-resource`)).status();
}

test('vypnutý nástroj AI aplikace nedostane, po obnovení stránky je vypnutý dál a po zapnutí funguje', async ({ page, request, problems }) => {
  const org = await ownerOf(request, api.registerOrganizer(request));
  const clientName = api.e2eName('Claude').slice(0, 60);
  try {
    const { tokens } = await connectViaApi(request, org, clientName, 'Read');
    await useSession(page, org);
    await openSettings(page);

    const tool = page.locator('[data-tool="list_organizer_camps"]');
    await expect(tool.locator('[data-tool-access]')).toHaveText('čte');
    const toolSwitch = switchIn(tool, 'Moje akce');
    await expect(toolSwitch).toBeChecked();
    await flip(tool, 'Moje akce');
    await expect(toast(page, 'Nástroj „Moje akce“ je vypnutý.', 'success')).toBeVisible();

    await page.reload();
    await waitForAppReady(page);
    await expect(toolSwitch).not.toBeChecked();
    expect(await callMcpTool(request, tokens.access_token, 'list_organizer_camps', {}), 'vypnutý nástroj se odmítne').toEqual({ status: 200, isError: true });
    expect(await callMcpTool(request, tokens.access_token, 'get_current_user', {}), 'ostatní nástroje fungují').toEqual({ status: 200, isError: false });

    await flip(tool, 'Moje akce');
    await expect(toast(page, 'Nástroj „Moje akce“ je zapnutý.', 'success')).toBeVisible();
    expect(await callMcpTool(request, tokens.access_token, 'list_organizer_camps', {}), 'zapnutý nástroj zase funguje').toEqual({ status: 200, isError: false });
    problems.assertClean();
  } finally {
    await disconnectApps(request, org, [clientName]);
  }
});

test('vypnutý AI asistent: OAuth a MCP odpoví 404, stránka to řekne, rodič položku nevidí; po zapnutí připojení funguje dál', async ({ page, browser, request, problems }, testInfo) => {
  const org = await ownerOf(request, api.registerOrganizer(request));
  const parent = await api.registerParent(request);
  const clientName = api.e2eName('Claude').slice(0, 60);
  try {
    const { tokens } = await connectViaApi(request, org, clientName, 'Read');
    await useSession(page, org);
    await openSettings(page);

    await flip(page.locator('[data-mcp-master]'), 'Povolit AI asistenta');
    await expect(toast(page, 'AI asistent je vypnutý.', 'success')).toBeVisible();
    expect(await protectedResourceStatus(request), 'metadata chráněného zdroje').toBe(404);
    expect((await callMcpTool(request, tokens.access_token, 'get_current_user', {})).status, 'MCP server').toBe(404);

    // Stránka AI asistenta: místo návodu k připojení oznámení s odkazem na nastavení; připojené aplikace jdou odpojit dál.
    await page.getByRole('link', { name: 'AI asistent', exact: true }).first().click();
    await expect(page).toHaveURL(/\/ai-asistent$/);
    await waitForAppReady(page);
    await expect(page.locator('[data-mcp-off]')).toContainText('AI asistent je vypnutý');
    await expect(page.locator('[data-connect-guide]')).toHaveCount(0);
    await expect(page.locator('[data-connected-apps]')).toContainText(clientName);

    // Rodič položku AI asistent v menu nemá (nové načtení aplikace se zeptá znovu).
    const parentContext = await newContextLikeProject(browser, testInfo);
    try {
      const parentPage = await parentContext.newPage();
      await useSession(parentPage, parent);
      await parentPage.goto('/parent/applications');
      await waitForAppReady(parentPage);
      const nav = parentPage.getByRole('navigation', { name: 'Hlavní navigace' });
      await expect(nav.getByRole('link', { name: 'Moje přihlášky' })).toBeVisible();
      await expect(nav.getByRole('link', { name: 'AI asistent' })).toHaveCount(0);
    } finally {
      await parentContext.close();
    }

    await page.locator('[data-mcp-off] a[href="/ai-asistent/nastroje"]').click();
    await waitForAppReady(page);
    await flip(page.locator('[data-mcp-master]'), 'Povolit AI asistenta');
    await expect(toast(page, 'AI asistent je zapnutý.', 'success')).toBeVisible();
    expect(await protectedResourceStatus(request)).toBe(200);
    expect(await callMcpTool(request, tokens.access_token, 'get_current_user', {}), 'připojení platí bez nového připojení').toEqual({ status: 200, isError: false });
    problems.assertClean();
  } finally {
    await disconnectApps(request, org, [clientName]);
  }
});

test('automatické použití návrhů: zamčené ověření hesla řekne varování, souběžná změna nastavení načte aktuální stav', async ({ page, request, problems }) => {
  const org = await ownerOf(request, api.seedOrganizerReadyToOpen(request));
  await useSession(page, org);
  await openSettings(page);
  const autoCard = page.locator('[data-auto-apply-card]');
  const autoSwitch = switchIn(autoCard, 'Používat návrhy AI automaticky');
  const dialog = page.getByRole('dialog', { name: 'Používat návrhy AI automaticky?' });
  const password = dialog.getByLabel(/^Vaše heslo/);
  const confirm = dialog.getByRole('button', { name: 'Zapnout' });
  await expect(autoSwitch).not.toBeChecked();

  // Zamčené ověření hesla (429) se podstrčí: skutečné zamčení by na sdíleném stacku blokovalo i jiné testy. Hláška je ve varování u pole.
  const locked = 'Příliš mnoho neúspěšných pokusů o ověření hesla. Zkuste to znovu za 15 minut.';
  problems.allowStatus('/api/mcp/settings', 429);
  await page.route(SETTINGS_PUT, (route) =>
    route.request().method() === 'PUT'
      ? route.fulfill({ status: 429, contentType: 'application/json', body: JSON.stringify({ error: locked }) })
      : route.fallback(),
  );
  await flip(autoCard, 'Používat návrhy AI automaticky');
  await password.fill(org.password);
  await confirm.click();
  await expect(dialog.getByText(locked)).toBeVisible();
  await expect(password).toHaveValue('');
  await dialog.getByRole('button', { name: 'Zrušit' }).click();
  await expect(dialog).toHaveCount(0);
  await page.unroute(SETTINGS_PUT);

  // Jiná relace mezitím automatické použití zapnula; uložení z této stránky se se změnou střetne (409, podstrčené): karta nastavení znovu načte a řekne,
  // že ukazuje aktuální stav, místo výzvy načíst stránku znovu.
  const other = await api.call(request, 'PUT', '/api/mcp/settings', {
    session: org,
    data: { autoApplyProposals: true, confirmAutoApplyRisk: true, password: org.password },
  });
  expect(other.status()).toBe(200);
  problems.allowStatus('/api/mcp/settings', 409);
  await page.route(SETTINGS_PUT, (route) =>
    route.request().method() === 'PUT'
      ? route.fulfill({ status: 409, contentType: 'application/json', body: JSON.stringify({ error: 'Nastavení se mezitím změnilo. Načtěte stránku znovu.' }) })
      : route.fallback(),
  );
  await flip(autoCard, 'Používat návrhy AI automaticky');
  await password.fill(org.password);
  await confirm.click();
  await expect(dialog).toHaveCount(0);
  await expect(autoCard.locator('[data-auto-apply-reloaded]')).toHaveText('Nastavení se mezitím změnilo. Zobrazujeme aktuální stav.');
  await expect(autoSwitch, 'karta ukazuje stav serveru').toBeChecked();
  await expect(autoCard.locator('[data-auto-apply-error]')).toHaveCount(0);
  await page.unroute(SETTINGS_PUT);
  problems.assertClean();
});

test('automatické použití návrhů: varování s heslem, „Zrušit“ nic nezmění, „Zapnout“ ano a čistý návrh se použije hned', async ({ page, request, problems }) => {
  const org = await ownerOf(request, api.seedOrganizerReadyToOpen(request));
  const camp = await api.seedOpenCamp(request, org);
  const clientName = api.e2eName('Claude').slice(0, 60);
  const marker = api.uid();
  try {
    await useSession(page, org);
    await openSettings(page);
    const autoCard = page.locator('[data-auto-apply-card]');
    const autoSwitch = switchIn(autoCard, 'Používat návrhy AI automaticky');
    await expect(autoSwitch).not.toBeChecked();

    // Co se nikdy nepoužije automaticky, vyjmenuje karta i varování stejným seznamem (podmínky akce, otázky a dokumenty přihlášky…).
    const manual = 'Podmínky akce, otázky a požadované dokumenty přihlášky';
    await expect(autoCard.locator('[data-auto-apply-manual] li').filter({ hasText: manual })).toBeVisible();
    await flip(autoCard, 'Používat návrhy AI automaticky');
    const dialog = page.getByRole('dialog', { name: 'Používat návrhy AI automaticky?' });
    await expect(dialog).toContainText('bez kontroly člověka');
    await expect(dialog.locator('[data-auto-apply-manual] li').filter({ hasText: manual })).toBeVisible();
    await dialog.getByRole('button', { name: 'Zrušit' }).click();
    await expect(dialog).toHaveCount(0);
    await page.reload();
    await waitForAppReady(page);
    await expect(autoSwitch, '„Zrušit“ nic neuložilo').not.toBeChecked();

    await flip(autoCard, 'Používat návrhy AI automaticky');
    const confirm = dialog.getByRole('button', { name: 'Zapnout' });
    await expect(confirm, 'bez hesla zapnout nejde').toBeDisabled();
    const password = dialog.getByLabel(/^Vaše heslo/);
    // Enter v poli hesla nic nepotvrdí: zapnutí je nebezpečný krok, potvrzuje se jen tlačítkem.
    await password.fill('spatne-heslo-' + api.uid());
    await password.press('Enter');
    await expect(dialog).toBeVisible();
    // Špatné heslo (400): varování zůstane otevřené, pole řekne proč, vyprázdní se a dostane focus.
    problems.allowStatus('/api/mcp/settings', 400);
    await confirm.click();
    await expect(dialog.getByText('Heslo je nesprávné.')).toBeVisible();
    await expect(password).toHaveValue('');
    await expect(password).toBeFocused();
    await expect(password).toHaveAttribute('aria-invalid', 'true');
    await expect(confirm).toBeDisabled();
    await expect(autoCard.locator('[data-auto-apply-error]')).toHaveCount(0);
    await expect(autoSwitch).not.toBeChecked();
    await password.fill(org.password);
    await confirm.click();
    await expect(toast(page, 'Návrhy AI se použijí automaticky.', 'success')).toBeVisible();
    await expect(page.locator('[data-auto-apply-since]')).toContainText('Zapnuto od');
    await page.reload();
    await waitForAppReady(page);
    await expect(autoSwitch).toBeChecked();

    // Čistý návrh textu pro rodiče se použije hned; stránka AI asistenta ho ukáže jako „Použito automaticky“ s odkazem na záložku akce.
    const { tokens } = await connectViaApi(request, org, clientName, 'Write');
    const called = await callMcpTool(request, tokens.access_token, 'propose_event_parent_info', { campId: camp.campId, html: `<p>Co s sebou: pláštěnku ${marker}</p>` });
    expect(called).toEqual({ status: 200, isError: false });
    const parentInfo = (await (await api.call(request, 'GET', `/api/Camps/${camp.campId}/parent-info`, { session: org })).json()) as { html?: string | null };
    expect(parentInfo.html ?? '', 'návrh je použitý bez kliknutí').toContain(marker);

    await page.goto('/ai-asistent');
    await waitForAppReady(page);
    const used = page.locator('[data-proposal-auto]').first();
    await expect(used.locator('[data-proposal-auto-label]')).toHaveText('Použito automaticky');
    await expect(used.locator('[data-proposal-auto-open]')).toHaveAttribute('href', `/organizer/camps/${camp.campId}?tab=parent-info`);
    problems.assertClean();
  } finally {
    await disconnectApps(request, org, [clientName]);
  }
});

test('přístup AI ke všem údajům: potvrzení bez hesla, AI rodiče přečte jeho dokument jen se zapnutým přístupem a stránky řeknou, co AI uvidí', async ({ page, browser, request, problems }, testInfo) => {
  const org = await ownerOf(request, api.seedOrganizerReadyToOpen(request));
  const camp = await api.seedOpenCamp(request, org);
  const { applicationId, parent, uploadedDocumentId } = await api.seedSubmittedApplication(request, camp);
  const clientName = api.e2eName('Claude').slice(0, 60);
  const readDocument = async (accessToken: string) =>
    callMcpTool(request, accessToken, 'get_file_content', { source: 'ApplicationDocument', fileId: uploadedDocumentId, applicationId });
  try {
    const { tokens } = await connectViaApi(request, parent, clientName, 'Read');
    expect(await readDocument(tokens.access_token), 'bez přístupu obsah souboru nedostane').toEqual({ status: 200, isError: true });

    await useSession(page, org);
    await openSettings(page);
    const card = page.locator('[data-all-data-card]');
    const name = 'Povolit AI přístup ke všem údajům';
    const allData = switchIn(card, name);
    const fileTool = page.locator('[data-tool="get_file_content"]');
    await expect(allData).not.toBeChecked();
    await expect(fileTool.locator('[data-tool-needs-all-data]')).toBeVisible();

    await flip(card, name);
    const dialog = page.getByRole('dialog', { name: 'Povolit AI přístup ke všem údajům?' });
    await expect(dialog).toContainText('odpovídáte vy jako pořadatel');
    await expect(dialog.locator('input'), 'žádné heslo').toHaveCount(0);
    await dialog.getByRole('button', { name: 'Zrušit' }).click();
    await expect(dialog).toHaveCount(0);
    await page.reload();
    await waitForAppReady(page);
    await expect(allData, '„Zrušit“ nic neuložilo').not.toBeChecked();

    await flip(card, name);
    await dialog.getByRole('button', { name: 'Povolit' }).click();
    await expect(toast(page, 'AI má přístup ke všem údajům.', 'success')).toBeVisible();
    await expect(fileTool.locator('[data-tool-needs-all-data]')).toHaveCount(0);
    await page.reload();
    await waitForAppReady(page);
    await expect(allData).toBeChecked();
    expect(await readDocument(tokens.access_token), 'platí hned i pro připojenou aplikaci').toEqual({ status: 200, isError: false });

    // Rodič se na stránce AI asistenta dozví, co jeho AI uvidí.
    const parentContext = await newContextLikeProject(browser, testInfo);
    try {
      const parentPage = await parentContext.newPage();
      await useSession(parentPage, parent);
      await parentPage.goto('/ai-asistent');
      await waitForAppReady(parentPage);
      await expect(parentPage.getByRole('heading', { name: 'Co AI uvidí' })).toBeVisible();
      await expect(parentPage.getByRole('heading', { name: 'Co AI nikdy neuvidí' })).toHaveCount(0);
    } finally {
      await parentContext.close();
    }

    await flip(card, name);
    await expect(toast(page, 'Citlivé údaje jsou před AI zase skryté.', 'success')).toBeVisible();
    await expect(allData).not.toBeChecked();
    expect(await readDocument(tokens.access_token), 'vypnutí přístup hned vezme').toEqual({ status: 200, isError: true });
    problems.assertClean();
  } finally {
    await disconnectApps(request, parent, [clientName]);
  }
});
