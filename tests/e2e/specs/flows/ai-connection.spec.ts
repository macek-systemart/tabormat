import { e2eName, registerParent, uid } from '../../support/api';
import { useSession } from '../../support/auth';
import { E2E } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { scaled } from '../../support/timeouts';
import {
  approveViaApi,
  authorizeUrl,
  captureLoopbackReturn,
  connectViaApi,
  consentLink,
  consentPage,
  createConsentRequest,
  exchangeCode,
  LOOPBACK_REDIRECT,
  mcpInitializeStatus,
  newPkce,
  openConsent,
  READ_SCOPE,
  refreshedSession,
  registerClient,
  WRITE_SCOPE,
} from '../../support/oauth';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';

// Připojení AI aplikace od začátku do konce (D-108, D-118, D-119): aplikace se zaregistruje (DCR, loopback jako Claude Code), pošle
// uživatele na stránku souhlasu, ten rozhodne, prohlížeč se vrátí na adresu aplikace (zachycenou `page.route`, nikdo na ní neposlouchá),
// aplikace vymění kód za tokeny, volá MCP a uživatel ji v záložce AI asistent odpojí. Každý test má vlastní účet rodiče: připojení
// jsou účtová a strop deseti připojení by jinak závisel na tom, co se připojilo jinde.

// Datum za `days` dní v pražském čase jako `dd.MM.yyyy`, tak jak ho píše seznam připojených aplikací.
function pragueDateIn(days: number): string {
  const parts = new Intl.DateTimeFormat('cs-CZ', { timeZone: 'Europe/Prague', day: '2-digit', month: '2-digit', year: 'numeric' }).formatToParts(
    new Date(Date.now() + days * 24 * 60 * 60 * 1000),
  );
  const part = (type: string) => parts.find((p) => p.type === type)!.value;
  return `${part('day')}.${part('month')}.${part('year')}`;
}

test.describe('připojení AI aplikace', () => {
  test('souhlas, návrat do aplikace, MCP a Odpojit', async ({ page, request, problems }) => {
    const parent = await registerParent(request);
    await useSession(page, parent);
    const name = e2eName('Nástroj');
    const pending = await createConsentRequest(request, { name, scope: `${READ_SCOPE} ${WRITE_SCOPE}` });
    const returned = captureLoopbackReturn(page);

    await openConsent(page, pending.requestId);
    expect(page.url(), 'id žádosti zmizelo z adresy dřív, než se stránka vykreslila').not.toContain(pending.requestId);
    // Aplikace žádá čtení i zápis, výchozí je čtení: uživatel nic nezmění a schválí.
    await expect(page.locator('[data-access-option="Read"]')).toBeChecked();
    await page.locator('[data-approve]').click();

    const back = await returned;
    expect(back.url.origin + back.url.pathname, 'prohlížeč se vrátil na adresu aplikace').toBe(LOOPBACK_REDIRECT);
    expect(back.url.searchParams.get('state'), 'state aplikace se vrátil beze změny').toBe(pending.state);
    expect(back.url.searchParams.get('iss'), 'RFC 9207: vydavatel autorizačního serveru').toBe(E2E.apiUrl);
    expect(back.referer, 'stránka souhlasu neposílá Referer cizí aplikaci').toBeUndefined();
    const code = back.url.searchParams.get('code');
    expect(code, 'kód k výměně').toBeTruthy();

    const tokens = await exchangeCode(request, pending.client, code!, pending.pkce.verifier);
    expect(tokens.scope.split(' '), 'uživatel povolil jen čtení, i když aplikace chtěla i zápis').toEqual([READ_SCOPE]);
    expect(await mcpInitializeStatus(request, tokens.access_token), 'MCP s tokenem připojení').toBe(200);

    await page.goto('/ai-asistent');
    await waitForAppReady(page);
    const row = page.locator('[data-grant]').filter({ hasText: name });
    await expect(row, 'připojená aplikace je v seznamu').toHaveCount(1);
    await expect(row.locator('[data-grant-access]')).toHaveText('Jen čtení');
    await expect(row.locator('[data-grant-last-used]'), 'volání MCP se zapsalo jako poslední použití').toContainText('naposledy použito');
    // D-119: seznam říká to, co stránka souhlasu: aplikace se zaregistrovala sama, takže je neověřená; kód šel do tohoto počítače; připojení má konec.
    await expect(row.locator('[data-grant-unverified]')).toHaveText('Neověřená aplikace');
    await expect(row.locator('[data-grant-origin]')).toContainText('zaregistrovala sama');
    await expect(row.locator('[data-grant-return]')).toHaveText('Po souhlasu se vrací na: tento počítač');
    await expect(row.locator('[data-grant-valid-until]'), 'připojení platí 180 dní od souhlasu').toHaveText(`Platí do ${pragueDateIn(180)}`);

    await row.getByRole('button', { name: `Odpojit aplikaci ${name}` }).click();
    await expect(page.getByRole('dialog')).toContainText(`Aplikace ${name} ztratí přístup`);
    await page.getByRole('dialog').locator('[data-confirm]').click();
    await expect(toast(page, `Aplikace ${name} byla odpojena.`, 'success')).toBeVisible();
    await expect(row, 'odpojená aplikace zmizela ze seznamu').toHaveCount(0);
    // Tlačítko odpojené aplikace zmizelo: fokus nespadne na stránku, ale na nadpis seznamu (UX review M4).
    await expect(page.getByRole('heading', { name: 'Připojené aplikace' })).toBeFocused();
    await expect(page.locator('[data-connected-apps-empty]')).toBeVisible();

    expect(await mcpInitializeStatus(request, tokens.access_token), 'odpojená aplikace ztratila přístup okamžitě').toBe(401);
    problems.assertClean();
  });

  // Celá cesta tak, jak ji projde uživatel: aplikace pošle prohlížeč na /oauth/authorize, uživatel není přihlášený, přihlásí se formulářem
  // (přihlášení uprostřed toku je čerstvé: stránka heslo nechce), schválí Jen čtení, prohlížeč se vrátí na loopback aplikace, ta vymění
  // kód a volá MCP, uživatel ji v záložce AI asistent odpojí a MCP skončí 401. Id žádosti smí v adrese dokumentu být jen při příchodu.
  test('celá cesta v prohlížeči: autorizace, přihlášení formulářem, souhlas bez hesla, návrat, MCP a Odpojit', async ({ page, request, problems }) => {
    const parent = await registerParent(request);
    const name = e2eName('Celá cesta');
    const client = await registerClient(request, { name });
    const pkce = newPkce();
    const state = uid();
    const seen: Array<{ method: string; type: string; url: string }> = [];
    page.on('request', (r) => {
      if (r.method() !== 'OPTIONS') seen.push({ method: r.method(), type: r.resourceType(), url: r.url() });
    });
    const returned = captureLoopbackReturn(page);

    await page.goto(authorizeUrl(client, { challenge: pkce.challenge, state, scope: READ_SCOPE }));
    await waitForAppReady(page);
    await expect(page).toHaveURL(/\/auth\/login\?returnUrl=%2Fpripojeni-ai$/);
    await page.getByLabel(/^E-mail/).fill(parent.email);
    await page.getByLabel(/^Heslo/).fill(parent.password);
    await page.getByRole('button', { name: 'Přihlásit se', exact: true }).click();
    await expect(page).toHaveURL(/\/pripojeni-ai$/);
    await waitForAppReady(page);
    await expect(consentPage(page)).toHaveAttribute('data-consent-state', 'ready');
    await expect(page.locator('[data-consent-password]'), 'přihlášení uprostřed toku je čerstvé: heslo se nechce').toHaveCount(0);
    await expect(page.locator('[data-access-option="Read"]'), 'aplikace žádá jen čtení').toHaveCount(0);
    await page.locator('[data-approve]').click();

    const back = await returned;
    expect(back.url.origin + back.url.pathname).toBe(LOOPBACK_REDIRECT);
    expect(back.url.searchParams.get('state'), 'state aplikace se vrátil beze změny').toBe(state);
    expect(back.referer).toBeUndefined();
    const tokens = await exchangeCode(request, client, back.url.searchParams.get('code')!, pkce.verifier);
    expect(tokens.scope.split(' ')).toEqual([READ_SCOPE]);
    expect(await mcpInitializeStatus(request, tokens.access_token)).toBe(200);

    // Co všechno viselo na id žádosti: jen dvě volání API stránky souhlasu a příchod s fragmentem (ten prohlížeč serveru neposílá).
    const id = seen.map((r) => /\/api\/oauth\/requests\/([A-Za-z0-9_-]{43})$/.exec(r.url)?.[1]).find((v) => v)!;
    expect(id, 'stránka souhlasu žádost načetla').toBeTruthy();
    const withId = seen.filter((r) => r.url.includes(id));
    const arrival = withId.filter((r) => r.type === 'document');
    expect(
      arrival.every((r) => r.url === `${E2E.appUrl}/pripojeni-ai#request=${id}`),
      `dokument s id žádosti smí být jen příchod z API (ve fragmentu): ${arrival.map((r) => r.url).join(', ')}`,
    ).toBe(true);
    expect(arrival.length, 'příchod je jeden').toBeLessThanOrEqual(1);
    expect(
      withId.filter((r) => r.type !== 'document').map((r) => `${r.method} ${r.url}`),
      'id poslala stránka jen API: načtení a schválení',
    ).toEqual([`GET ${E2E.apiUrl}/api/oauth/requests/${id}`, `POST ${E2E.apiUrl}/api/oauth/requests/${id}/approve`]);

    await page.goto('/ai-asistent');
    await waitForAppReady(page);
    const row = page.locator('[data-grant]').filter({ hasText: name });
    await expect(row, 'připojená aplikace je v seznamu').toHaveCount(1);
    await expect(row.locator('[data-grant-access]')).toHaveText('Jen čtení');
    await row.getByRole('button', { name: `Odpojit aplikaci ${name}` }).click();
    await page.getByRole('dialog').locator('[data-confirm]').click();
    await expect(toast(page, `Aplikace ${name} byla odpojena.`, 'success')).toBeVisible();
    await expect(row).toHaveCount(0);
    expect(await mcpInitializeStatus(request, tokens.access_token), 'odpojená aplikace ztratila přístup okamžitě').toBe(401);
    problems.assertClean();
  });

  // D-119: relace po obnově tokenu (starší než patnáct minut, token bez `auth_time`) schválení bez hesla neprojde: stránka pole hesla ukáže hned,
  // prázdné heslo se na server neodešle a správné schválení dokončí. Špatné heslo se tu záměrně nezkouší: počítá se do zámku přihlášení
  // sítě e2e stacku, který sdílí všechny testy; odmítnutí zkouší integrační testy (`McpFreshAuthTests`).
  test('stará relace: pole hesla, prázdné heslo se neodešle, správné schválení dokončí', async ({ page, request, problems }) => {
    const parent = await registerParent(request);
    await useSession(page, await refreshedSession(request, parent));
    const pending = await createConsentRequest(request, { name: e2eName('Nástroj'), scope: READ_SCOPE });
    const approvals: string[] = [];
    page.on('request', (r) => {
      if (r.method() === 'POST' && r.url().endsWith('/approve')) approvals.push(r.url());
    });
    const returned = captureLoopbackReturn(page);

    await openConsent(page, pending.requestId);
    const field = page.locator('[data-consent-password] input');
    await expect(field, 'stará relace chce heslo hned, ne až po odmítnutí').toBeVisible();
    await expect(page.locator('[data-consent-password]')).toContainText(`Pro potvrzení zadejte heslo k účtu ${parent.email}`);

    await page.locator('[data-approve]').click();
    await expect(page.locator('[data-consent-password]'), 'prázdné heslo stránka odmítne sama').toContainText('Zadejte heslo k účtu.');
    expect(approvals, 'prázdné heslo se na server neodeslalo').toEqual([]);

    await field.fill(parent.password);
    await page.locator('[data-approve]').click();
    const back = await returned;
    const tokens = await exchangeCode(request, pending.client, back.url.searchParams.get('code')!, pending.pkce.verifier);
    expect(await mcpInitializeStatus(request, tokens.access_token), 'schválení heslem připojilo aplikaci').toBe(200);
    expect(approvals, 'heslo šlo na server jednou, při schválení').toHaveLength(1);
    await expect(field, 'heslo po odeslání pole nezůstává').toHaveCount(0);
    problems.assertClean();
  });

  test('nepřihlášený uživatel schválí po přihlášení a id žádosti je jen v cestě volání API', async ({ page, request, problems }) => {
    const parent = await registerParent(request);
    const pending = await createConsentRequest(request, { name: e2eName('Nástroj'), scope: READ_SCOPE });
    const calls: string[] = [];
    page.on('request', (r) => {
      // Dokument s fragmentem (`#request=`) a předběžné dotazy CORS (OPTIONS) nejsou volání stránky.
      if (r.resourceType() !== 'document' && r.method() !== 'OPTIONS' && r.url().includes(pending.requestId)) calls.push(`${r.method()} ${r.url()}`);
    });
    const returned = captureLoopbackReturn(page);

    await page.goto(consentLink(pending.requestId));
    await waitForAppReady(page);
    // Stráž přihlášení staví returnUrl z adresy: bez odebraného fragmentu by v něm bylo id (query jde na server a do jeho logu).
    await expect(page).toHaveURL(/\/auth\/login\?returnUrl=%2Fpripojeni-ai$/);
    expect(page.url()).not.toContain(pending.requestId);
    await expect(page.locator('[data-login-subtitle]'), 'přihlášení říká, proč tu uživatel je').toHaveText(
      'Přihlaste se k účtu, ke kterému chcete připojit AI aplikaci.',
    );

    await page.getByLabel(/^E-mail/).fill(parent.email);
    await page.getByLabel(/^Heslo/).fill(parent.password);
    await page.getByRole('button', { name: 'Přihlásit se', exact: true }).click();
    await expect(page).toHaveURL(/\/pripojeni-ai$/);
    await waitForAppReady(page);
    await expect(consentPage(page), 'žádost přežila přihlášení').toHaveAttribute('data-consent-state', 'ready');
    await expect(page.locator('[data-account]')).toContainText(parent.email);

    // Zamítnutí se vrátí aplikaci jako access_denied, bez kódu.
    await page.locator('[data-deny]').click();
    const back = await returned;
    expect(back.url.searchParams.get('error')).toBe('access_denied');
    expect(back.url.searchParams.get('state')).toBe(pending.state);
    expect(back.url.searchParams.get('iss')).toBe(E2E.apiUrl);
    expect(back.url.searchParams.has('code'), 'zamítnutí nenese kód').toBe(false);
    expect(back.referer).toBeUndefined();

    expect(calls, 'id žádosti poslala stránka jen API: načtení a zamítnutí').toEqual([
      `GET ${E2E.apiUrl}/api/oauth/requests/${pending.requestId}`,
      `POST ${E2E.apiUrl}/api/oauth/requests/${pending.requestId}/deny`,
    ]);
    problems.assertClean();
  });

  test('aplikace s jménem výrobce: Zamítnout je hlavní tlačítko, „Přesto schválit“ připojení dokončí', async ({ page, request, problems }) => {
    const parent = await registerParent(request);
    await useSession(page, parent);
    const name = `Claude Code e2e ${uid()}`;
    const pending = await createConsentRequest(request, { name, scope: READ_SCOPE });
    const returned = captureLoopbackReturn(page);

    await openConsent(page, pending.requestId);
    await expect(page.locator('[data-vendor-name-warning]')).toBeVisible();
    await expect(page.locator('[data-primary-action]')).toHaveText('Zamítnout');
    await page.locator('[data-approve]').click();

    const back = await returned;
    const tokens = await exchangeCode(request, pending.client, back.url.searchParams.get('code')!, pending.pkce.verifier);
    expect(await mcpInitializeStatus(request, tokens.access_token)).toBe(200);
    problems.assertClean();
  });

  test('obnovení stránky žádost zachová, cizí tvar fragmentu se zahodí a id není v úložišti prohlížeče napořád', async ({ page, request, problems }) => {
    const parent = await registerParent(request);
    await useSession(page, parent);
    const pending = await createConsentRequest(request, { name: e2eName('Nástroj'), scope: READ_SCOPE });

    await openConsent(page, pending.requestId);
    expect(await page.evaluate(() => window.sessionStorage.getItem('tabormat.oauthRequest')), 'id drží jen záložka (sessionStorage)').toBe(pending.requestId);
    expect(
      await page.evaluate((id) => Object.values(window.localStorage).some((v) => v.includes(id)), pending.requestId),
      'id není v localStorage, který by přežil zavření záložky',
    ).toBe(false);

    await page.reload();
    await waitForAppReady(page);
    await expect(consentPage(page), 'po obnovení stránky žádost žije dál').toHaveAttribute('data-consent-state', 'ready');
    expect(page.url()).not.toContain(pending.requestId);

    // Fragment, který stránka nezná (jiný tvar id, další parametr), se zahodí i s předchozí žádostí: stránka pak nemá co schvalovat.
    for (const fragment of ['#request=short', `#request=${pending.requestId}&x=1`]) {
      await page.goto('/ai-asistent');
      await waitForAppReady(page);
      await page.goto(`/pripojeni-ai${fragment}`);
      await waitForAppReady(page);
      await expect(consentPage(page), `fragment ${fragment.slice(0, 15)}… se zahodí`).toHaveAttribute('data-consent-state', 'no-request');
      expect(new URL(page.url()).hash).toBe('');
    }
    await expect(page.locator('[data-consent-no-request]')).toContainText('Není co schvalovat');
    problems.assertClean();
  });

  test('rozhodnutá žádost se nedá rozhodnout podruhé', async ({ page, request, problems }) => {
    const parent = await registerParent(request);
    await useSession(page, parent);
    const pending = await createConsentRequest(request, { name: e2eName('Nástroj'), scope: READ_SCOPE });
    await approveViaApi(request, parent, pending.requestId);

    // API na rozhodnutou žádost odpovídá 404 stejně jako na vypršelou a neznámou; stránka z toho udělá větu.
    problems.allowStatus('/api/oauth/requests/', 404);
    await page.goto(consentLink(pending.requestId));
    await waitForAppReady(page);

    await expect(consentPage(page)).toHaveAttribute('data-consent-state', 'gone');
    await expect(page.locator('[data-approve]')).toHaveCount(0);
    problems.assertClean();
  });

  test('strop připojení: stránka zůstane otevřená a po odpojení jiné aplikace jde připojení potvrdit', async ({ page, context, request, problems }) => {
    test.setTimeout(scaled(120_000));
    const parent = await registerParent(request);
    // Deset živých připojení k různým aplikacím je strop (Mcp:MaxGrantsPerUser, D-112); připojení vzniká jen výměnou kódu, proto celé přes API.
    const connected: string[] = [];
    for (let i = 0; i < 10; i++) {
      const name = e2eName(`Nástroj ${i}`);
      await connectViaApi(request, parent, name);
      connected.push(name);
    }
    await useSession(page, parent);
    const pending = await createConsentRequest(request, { name: e2eName('Jedenáctý'), scope: READ_SCOPE });
    const returned = captureLoopbackReturn(page);
    problems.allowStatus('/approve', 409);

    await openConsent(page, pending.requestId);
    await page.locator('[data-approve]').click();
    await expect(page.locator('[data-consent-action-error]'), 'server říká česky, proč to nejde').toContainText('nejvyšší povolené množství aplikací (10)');
    await expect(consentPage(page), 'žádost zůstala otevřená').toHaveAttribute('data-consent-state', 'ready');
    await expect(page.locator('[data-approve]'), 'fokus se vrátil na stisknuté tlačítko (UX review M4)').toBeFocused();
    const manage = page.locator('[data-too-many-connections] a');
    await expect(manage).toHaveAttribute('href', '/ai-asistent');
    await expect(manage).toHaveAttribute('target', '_blank');

    // Správa v nové záložce: odpojit jednu aplikaci, vrátit se a potvrdit znovu.
    const tab = await context.newPage();
    await useSession(tab, parent);
    await tab.goto('/ai-asistent');
    await waitForAppReady(tab);
    await expect(tab.locator('[data-grant]'), 'všech deset připojení je v seznamu').toHaveCount(10);
    await tab.getByRole('button', { name: `Odpojit aplikaci ${connected[0]}` }).click();
    await tab.getByRole('dialog').locator('[data-confirm]').click();
    await expect(tab.locator('[data-grant]')).toHaveCount(9);
    await tab.close();

    await page.locator('[data-approve]').click();
    const back = await returned;
    const tokens = await exchangeCode(request, pending.client, back.url.searchParams.get('code')!, pending.pkce.verifier);
    expect(await mcpInitializeStatus(request, tokens.access_token)).toBe(200);
    problems.assertClean();
  });
});
