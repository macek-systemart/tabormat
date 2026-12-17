import { createHash, randomBytes } from 'node:crypto';
import { expect, type APIRequestContext, type Page, type Route } from '@playwright/test';
import { bearer, type Session } from './auth';
import { E2E } from './env';
import { waitForAppReady } from './ready';

// OAuth 2.1 klient AI aplikace pro e2e (D-108): registrace přes DCR s loopback přesměrováním (tak se připojuje Claude Code),
// autorizace s PKCE S256, výměna kódu za tokeny a zachycení návratu na loopback. Protokol mluví ručně, jako integrační testy
// (OAuthClientHelper): žádná SDK, jen to, co klient posílá po drátě.

export const READ_SCOPE = 'tabormat.read';
export const WRITE_SCOPE = 'tabormat.write';

/** Zdroj chráněného zdroje MCP: tak ho API říká v metadatech (RFC 9728) a tak ho klient posílá v `resource`. */
export const MCP_RESOURCE = `${E2E.apiUrl}/mcp`;

/**
 * Loopback adresa, na kterou se aplikace vrací, jako u Claude Code (`http://localhost:{port}/{cesta}`, RFC 8252). Je na originu e2e
 * frontendu: pravidlo loopbacku (`OAuthRedirectUriPolicy`) přijme `localhost` s libovolným portem a cestou, `captureLoopbackReturn` návrat
 * zachytí dřív, než by cestu dostala aplikace, a hlídač cizích požadavků (`support/problems.ts`) tak nemusí nic povolovat.
 */
export const LOOPBACK_ORIGIN = new URL(E2E.baseUrl).origin;
export const LOOPBACK_REDIRECT = `${LOOPBACK_ORIGIN}/e2e-oauth-callback`;

export interface Pkce {
  verifier: string;
  challenge: string;
}

export function newPkce(): Pkce {
  const verifier = randomBytes(48).toString('base64url');
  return { verifier, challenge: createHash('sha256').update(verifier, 'ascii').digest('base64url') };
}

/** Registrace klienta (POST /oauth/register, RFC 7591): veřejný klient s loopback přesměrováním. */
export async function registerClient(
  request: APIRequestContext,
  options: { name: string; redirectUri?: string },
): Promise<{ clientId: string; redirectUri: string; name: string }> {
  const redirectUri = options.redirectUri ?? LOOPBACK_REDIRECT;
  const res = await request.post(`${E2E.apiUrl}/oauth/register`, {
    data: { redirect_uris: [redirectUri], client_name: options.name, token_endpoint_auth_method: 'none' },
  });
  expect(res.status(), `registrace klienta ${options.name}: ${await res.text()}`).toBe(201);
  const body = (await res.json()) as { client_id: string };
  return { clientId: body.client_id, redirectUri, name: options.name };
}

/** Adresa, kterou aplikace otevře v prohlížeči uživatele (GET /oauth/authorize). */
export function authorizeUrl(
  client: { clientId: string; redirectUri: string },
  options: { challenge: string; state: string; scope?: string },
): string {
  const query = new URLSearchParams({
    response_type: 'code',
    client_id: client.clientId,
    redirect_uri: client.redirectUri,
    code_challenge: options.challenge,
    code_challenge_method: 'S256',
    scope: options.scope ?? `${READ_SCOPE} ${WRITE_SCOPE}`,
    state: options.state,
    resource: MCP_RESOURCE,
  });
  return `${E2E.apiUrl}/oauth/authorize?${query.toString()}`;
}

export interface StartedAuthorization {
  /** Id žádosti o souhlas z fragmentu `#request=` (tajemství: do testu ho berou jen volání API a adresa stránky souhlasu). */
  requestId: string;
  pkce: Pkce;
  state: string;
}

/**
 * Aplikace zahájí autorizaci a API ji pošle na stránku souhlasu: tady se přesměrování nenásleduje, jen se z hlavičky `Location`
 * přečte id žádosti (stejné, které dostane prohlížeč uživatele). Jinak než v prohlížeči nemá žádost pod kontrolou nikdo další.
 */
export async function startAuthorization(
  request: APIRequestContext,
  client: { clientId: string; redirectUri: string },
  options: { scope?: string } = {},
): Promise<StartedAuthorization> {
  const pkce = newPkce();
  const state = randomBytes(12).toString('base64url');
  const res = await request.get(authorizeUrl(client, { challenge: pkce.challenge, state, scope: options.scope }), { maxRedirects: 0 });
  expect(res.status(), `autorizace: ${await res.text()}`).toBe(302);
  const location = res.headers()['location'] ?? '';
  expect(location, 'souhlas je na stránce SPA a id žádosti ve fragmentu, ne v query').toMatch(new RegExp(`^${E2E.appUrl}/pripojeni-ai#request=[A-Za-z0-9_-]{43}$`));
  return { requestId: location.split('#request=')[1], pkce, state };
}

export interface LoopbackReturn {
  url: URL;
  /** Hlavička Referer požadavku na loopback (stránka souhlasu ji nesmí poslat). */
  referer: string | undefined;
}

/**
 * Zachytí návrat prohlížeče na loopback aplikace (Playwright `page.route`): požadavek nedojde k aplikaci, dostane prázdnou odpověď 200
 * a test si přečte jeho adresu a hlavičku Referer. Volá se před krokem, který návrat spustí. Slib se vyřeší až po odpovědi a po načtení
 * stránky loopbacku: test pak smí hned navigovat jinam (`page.goto` jinak přerušila ještě rozběhlou navigaci na loopback, D-148).
 */
export function captureLoopbackReturn(page: Page): Promise<LoopbackReturn> {
  return new Promise<LoopbackReturn>((resolve) => {
    void page.route(`${LOOPBACK_REDIRECT}**`, async (route: Route) => {
      const request = route.request();
      const returned = { url: new URL(request.url()), referer: (await request.allHeaders())['referer'] };
      await route.fulfill({ status: 200, contentType: 'text/plain', body: 'Připojeno, okno můžete zavřít.' });
      if (request.isNavigationRequest() && request.frame() === page.mainFrame()) {
        await page.waitForURL((url) => url.href === request.url(), { waitUntil: 'load' });
      }
      resolve(returned);
    });
  });
}

export interface Tokens {
  access_token: string;
  refresh_token: string;
  scope: string;
  token_type: string;
}

/** Výměna kódu za tokeny (POST /oauth/token, formulář). */
export async function exchangeCode(
  request: APIRequestContext,
  client: { clientId: string; redirectUri: string },
  code: string,
  verifier: string,
): Promise<Tokens> {
  const res = await request.post(`${E2E.apiUrl}/oauth/token`, {
    form: {
      grant_type: 'authorization_code',
      code,
      client_id: client.clientId,
      redirect_uri: client.redirectUri,
      code_verifier: verifier,
      resource: MCP_RESOURCE,
    },
  });
  expect(res.status(), `výměna kódu: ${await res.text()}`).toBe(200);
  return (await res.json()) as Tokens;
}

export interface PendingConsent extends StartedAuthorization {
  client: { clientId: string; redirectUri: string; name: string };
}

/** Klient se zaregistruje a zahájí autorizaci: vznikne otevřená žádost o souhlas, kterou má pod kontrolou jen test. */
export async function createConsentRequest(
  request: APIRequestContext,
  options: { name: string; redirectUri?: string; scope?: string },
): Promise<PendingConsent> {
  const client = await registerClient(request, options);
  return { ...(await startAuthorization(request, client, { scope: options.scope })), client };
}

/** Adresa stránky souhlasu tak, jak ji API dává prohlížeči: id žádosti je ve fragmentu. */
export function consentLink(requestId: string): string {
  return `/pripojeni-ai#request=${requestId}`;
}

/** Stránka souhlasu (kořen s `data-consent-state`). */
export function consentPage(page: Page) {
  return page.locator('[data-ai-consent-page]');
}

/**
 * Fokus i viditelnost jsou v headless prohlížeči vždy „ano“: test je přepíná přes `window.__tabormatFocus` a `window.__tabormatVisible`, které si skript stránky
 * souhlasu čte stejnými cestami jako skutečný stav (`document.hasFocus()`, `document.visibilityState`) a pak dostane stejné události. Volá se před `page.goto`;
 * `focused = false` drží stránku ve stavu `data-decisions="waiting"` (D-119), dokud test fokus nevrátí.
 */
export async function useFakeAttention(page: Page, focused: boolean): Promise<void> {
  await page.addInitScript((initiallyFocused) => {
    const w = window as unknown as { __tabormatFocus: boolean; __tabormatVisible: boolean };
    w.__tabormatFocus = initiallyFocused;
    w.__tabormatVisible = true;
    document.hasFocus = () => w.__tabormatFocus;
    Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => (w.__tabormatVisible ? 'visible' : 'hidden') });
  }, focused);
}

/** Přihlášený uživatel přijde na stránku souhlasu odkazem z API a počká na načtenou žádost. */
export async function openConsent(page: Page, requestId: string): Promise<void> {
  await page.goto(consentLink(requestId));
  await waitForAppReady(page);
  await expect(consentPage(page)).toHaveAttribute('data-consent-state', 'ready');
}

/**
 * Schválení žádosti přímo přes API uživatele (stejné volání jako tlačítko na stránce); vrací adresu návratu klienta. Posílá i heslo účtu,
 * jako stránka: čerstvé přihlášení (posledních 15 minut) ho nečte, starší relace nebo token po obnově bez něj schválit nesmí (D-119).
 */
export async function approveViaApi(
  request: APIRequestContext,
  session: Session,
  requestId: string,
  access: 'Read' | 'Write' = 'Read',
): Promise<URL> {
  const res = await request.post(`${E2E.apiUrl}/api/oauth/requests/${requestId}/approve`, {
    headers: bearer(session),
    data: { access, password: session.password },
  });
  expect(res.status(), `schválení žádosti: ${await res.text()}`).toBe(200);
  return new URL(((await res.json()) as { redirectUrl: string }).redirectUrl);
}

/**
 * Relace po obnově tokenu: access token vydaný z refresh tokenu nenese `auth_time` (kdy bylo zadáno heslo), takže schválení žádosti
 * chce heslo účtu; token z přihlášení je čerstvý (D-119). Tak vypadá uživatel, jehož relace běží déle než patnáct minut.
 */
export async function refreshedSession(request: APIRequestContext, session: Session): Promise<Session> {
  const res = await request.post(`${E2E.apiUrl}/api/auth/refresh`, { data: { refreshToken: session.refreshToken } });
  expect(res.status(), `obnova relace: ${await res.text()}`).toBe(200);
  const body = (await res.json()) as { token: string; refreshToken: string };
  return { ...session, token: body.token, refreshToken: body.refreshToken };
}

/**
 * Celé připojení AI aplikace bez prohlížeče (registrace, autorizace, schválení, výměna kódu): vznikne živé připojení uživatele, jen ke čtení,
 * nebo s `access: 'Write'` i k zápisu.
 */
export async function connectViaApi(
  request: APIRequestContext,
  session: Session,
  name: string,
  access: 'Read' | 'Write' = 'Read',
): Promise<{ client: PendingConsent['client']; tokens: Tokens }> {
  const pending = await createConsentRequest(request, { name });
  const returned = await approveViaApi(request, session, pending.requestId, access);
  expect(returned.searchParams.get('state'), 'návrat nese state aplikace').toBe(pending.state);
  const tokens = await exchangeCode(request, pending.client, returned.searchParams.get('code')!, pending.pkce.verifier);
  return { client: pending.client, tokens };
}

/** Odpojí připojené aplikace uživatele přes API (jako tlačítko Odpojit); bez jmen všechny. Úklid testů, které připojují účty sdílené s jinými testy. */
export async function disconnectApps(request: APIRequestContext, session: Session, names?: string[]): Promise<void> {
  const list = await request.get(`${E2E.apiUrl}/api/mcp/grants`, { headers: bearer(session) });
  expect(list.status(), 'seznam připojených aplikací').toBe(200);
  const grants = (await list.json()) as Array<{ id: string; clientName: string }>;
  for (const grant of grants.filter((g) => !names || names.includes(g.clientName))) {
    const res = await request.delete(`${E2E.apiUrl}/api/mcp/grants/${grant.id}`, { headers: bearer(session) });
    expect(res.status(), `odpojení ${grant.clientName}`).toBe(204);
  }
}

/** Přihlášený klient volá MCP server: `initialize` bez relace (bezstavový režim). Vrací stav HTTP. */
export async function mcpInitializeStatus(request: APIRequestContext, accessToken: string): Promise<number> {
  const res = await request.post(MCP_RESOURCE, {
    headers: {
      Authorization: `Bearer ${accessToken}`,
      'Content-Type': 'application/json',
      Accept: 'application/json, text/event-stream',
      'MCP-Protocol-Version': '2025-11-25',
    },
    data: {
      jsonrpc: '2.0',
      id: 1,
      method: 'initialize',
      params: { protocolVersion: '2025-11-25', capabilities: {}, clientInfo: { name: 'e2e', version: '1' } },
    },
  });
  return res.status();
}

interface McpToolAnswer {
  status: number;
  result?: { isError?: boolean; structuredContent?: unknown };
}

/** `tools/call` v bezstavovém režimu. Odpověď serveru je JSON, nebo proud událostí s jednou zprávou `data:`. */
async function mcpToolCall(request: APIRequestContext, accessToken: string, tool: string, args: Record<string, unknown>): Promise<McpToolAnswer> {
  const res = await request.post(MCP_RESOURCE, {
    headers: {
      Authorization: `Bearer ${accessToken}`,
      'Content-Type': 'application/json',
      Accept: 'application/json, text/event-stream',
      'MCP-Protocol-Version': '2025-11-25',
    },
    data: { jsonrpc: '2.0', id: 2, method: 'tools/call', params: { name: tool, arguments: args } },
  });
  const text = await res.text();
  const payload = text.trimStart().startsWith('{') ? text : (text.split('\n').find((line) => line.startsWith('data:')) ?? 'data: {}').slice(5);
  let reply: { result?: McpToolAnswer['result'] } = {};
  try {
    reply = JSON.parse(payload) as typeof reply;
  } catch {
    // Odmítnuté volání nemusí mít tělo JSON: pak je z odpovědi k dispozici jen stav.
  }

  return { status: res.status(), result: reply.result };
}

/** Přihlášený klient zavolá nástroj MCP serveru: vrací stav HTTP a to, zda nástroj ohlásil chybu; obsah dat se tu nečte. */
export async function callMcpTool(
  request: APIRequestContext,
  accessToken: string,
  tool: string,
  args: Record<string, unknown>,
): Promise<{ status: number; isError: boolean }> {
  const { status, result } = await mcpToolCall(request, accessToken, tool, args);
  return { status, isError: result?.isError === true };
}

/** Přihlášený klient zavolá čtecí nástroj MCP serveru a dostane jeho data (`structuredContent`); chyba nástroje test shodí. */
export async function readMcpTool<T>(request: APIRequestContext, accessToken: string, tool: string, args: Record<string, unknown>): Promise<T> {
  const { status, result } = await mcpToolCall(request, accessToken, tool, args);
  expect({ status, isError: result?.isError === true }, `nástroj ${tool}`).toEqual({ status: 200, isError: false });
  expect(result?.structuredContent, `nástroj ${tool} vrací data`).toBeTruthy();
  return result!.structuredContent as T;
}
