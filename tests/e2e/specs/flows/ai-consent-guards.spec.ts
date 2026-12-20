import { e2eName, registerParent } from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import {
  captureLoopbackReturn,
  consentLink,
  consentPage,
  createConsentRequest,
  exchangeCode,
  mcpInitializeStatus,
  openConsent,
  READ_SCOPE,
  refreshedSession,
  useFakeAttention,
} from '../../support/oauth';
import { waitForAppReady } from '../../support/ready';
import { logoutViaMenu } from '../../support/ui';

// Ochrany stránky souhlasu s připojením AI (D-118, D-119), které si zaslouží vlastní zkoušku v prohlížeči:
//  - rozhodnutí se povolí až půl sekundy po tom, co je stránka vidět a má fokus, a po každém návratu fokusu znovu (DoubleClickjacking),
//  - skript `consent-boot.js` odebere id žádosti z adresy při každém tvaru cesty, který router stránky přijme, drží ho i bez sessionStorage
//    a odhlášení ho zahodí.

const STORAGE_KEY = 'tabormat.oauthRequest';

const storedRequestId = (page: import('@playwright/test').Page) => page.evaluate((key) => window.sessionStorage.getItem(key), STORAGE_KEY);

test.describe('DoubleClickjacking: rozhodnutí až po pozornosti uživatele', () => {
  // Fokus a viditelnost se přepínají přes `useFakeAttention` (support/oauth.ts) a tyto dvě funkce.
  const setFocus = (page: import('@playwright/test').Page, focused: boolean) =>
    page.evaluate((value) => {
      (window as unknown as { __tabormatFocus: boolean }).__tabormatFocus = value;
      window.dispatchEvent(new Event(value ? 'focus' : 'blur'));
    }, focused);

  const setVisible = (page: import('@playwright/test').Page, visible: boolean) =>
    page.evaluate((value) => {
      (window as unknown as { __tabormatVisible: boolean }).__tabormatVisible = value;
      document.dispatchEvent(new Event('visibilitychange'));
    }, visible);

  test('tlačítka čekají na fokus, po jeho ztrátě i po skrytí stránky se vypnou a po návratu čekají znovu', async ({ page, request, problems }) => {
    const parent = await registerParent(request);
    await useSession(page, parent);
    await useFakeAttention(page, false);
    const pending = await createConsentRequest(request, { name: e2eName('Nástroj'), scope: READ_SCOPE });
    const returned = captureLoopbackReturn(page);

    await openConsent(page, pending.requestId);
    const actions = page.locator('[data-consent-actions]');
    await expect(actions, 'stránka bez fokusu nepovolí rozhodnutí, ani když je načtená').toHaveAttribute('data-decisions', 'waiting');
    await expect(page.locator('[data-approve]')).toBeDisabled();
    await expect(page.locator('[data-deny]')).toBeDisabled();

    // Tlačítka jsou jen `aria-disabled`: zůstávají na cestě klávesnice (B-402) a Enter na nich nic nepošle.
    await expect(page.locator('[data-approve]')).toHaveAttribute('aria-disabled', 'true');
    await expect(page.locator('[data-approve]')).not.toHaveAttribute('disabled', /.*/);
    const approvals: string[] = [];
    page.on('request', (r) => {
      if (r.method() === 'POST' && r.url().endsWith(`/api/oauth/requests/${pending.requestId}/approve`)) approvals.push(r.url());
    });
    await page.locator('[data-approve]').focus();
    await expect(page.locator('[data-approve]')).toBeFocused();
    await page.keyboard.press('Enter');
    await page.waitForTimeout(300);
    expect(approvals, 'Enter na tlačítku, které čeká, nic neschválil').toEqual([]);

    // Fokus se vrátil: po dobu čekání jsou tlačítka dál vypnutá, pak se zapnou (půl sekundy; dolní mez s rezervou na hodiny prohlížeče a testu).
    const regained = Date.now();
    await setFocus(page, true);
    await expect(actions).toHaveAttribute('data-decisions', 'waiting');
    await expect(page.locator('[data-approve]')).toBeDisabled();
    await expect(actions).toHaveAttribute('data-decisions', 'ready');
    expect(Date.now() - regained, 'rozhodnutí se povolilo dřív než za půl sekundy').toBeGreaterThanOrEqual(400);
    await expect(page.locator('[data-approve]')).toBeEnabled();
    await expect(page.locator('[data-deny]')).toBeEnabled();

    // Ztráta fokusu vypne tlačítka hned, ne po prodlevě.
    await setFocus(page, false);
    await expect(actions).toHaveAttribute('data-decisions', 'waiting');
    await expect(page.locator('[data-approve]')).toBeDisabled();

    // Skrytá stránka (jiná záložka vpředu) je na tom stejně, i když má okno fokus; návrat opět čeká.
    await setFocus(page, true);
    await expect(actions).toHaveAttribute('data-decisions', 'ready');
    await setVisible(page, false);
    await expect(actions).toHaveAttribute('data-decisions', 'waiting');
    await setVisible(page, true);
    await expect(actions).toHaveAttribute('data-decisions', 'waiting');
    await expect(actions).toHaveAttribute('data-decisions', 'ready');

    // Až stránka pozornost má, rozhodnutí projde.
    await page.locator('[data-approve]').click();
    const back = await returned;
    const tokens = await exchangeCode(request, pending.client, back.url.searchParams.get('code')!, pending.pkce.verifier);
    expect(await mcpInitializeStatus(request, tokens.access_token)).toBe(200);
    problems.assertClean();
  });

  test('Enter v poli hesla bez pozornosti stránky nic neschválí, s pozorností schválí', async ({ page, request, problems }) => {
    const parent = await registerParent(request);
    // Pole hesla ukáže jen relace po obnově tokenu (bez `auth_time`): čerstvě přihlášený uživatel žádné nemá.
    await useSession(page, await refreshedSession(request, parent));
    await useFakeAttention(page, false);
    const pending = await createConsentRequest(request, { name: e2eName('Nástroj'), scope: READ_SCOPE });
    const approvals: string[] = [];
    page.on('request', (r) => {
      if (r.method() === 'POST' && r.url().endsWith(`/api/oauth/requests/${pending.requestId}/approve`)) approvals.push(r.url());
    });
    const returned = captureLoopbackReturn(page);

    await openConsent(page, pending.requestId);
    const field = page.locator('[data-consent-password] input');
    await expect(field, 'stará relace chce heslo').toBeVisible();
    await field.fill(parent.password);
    await field.press('Enter');
    await page.waitForTimeout(300);
    expect(approvals, 'Enter bez pozornosti stránky nic neodeslal').toEqual([]);
    await expect(consentPage(page)).toHaveAttribute('data-consent-state', 'ready');

    await setFocus(page, true);
    await expect(page.locator('[data-consent-actions]')).toHaveAttribute('data-decisions', 'ready');
    await field.press('Enter');
    const back = await returned;
    expect(back.url.searchParams.get('code'), 'schválení heslem prošlo').toBeTruthy();
    expect(approvals).toHaveLength(1);
    problems.assertClean();
  });
});

test.describe('consent-boot.js: id žádosti v adrese a v úložišti', () => {
  test('cesta bez ohledu na velikost písmen a s koncovým lomítkem odebere id z adresy', async ({ page, request, problems }) => {
    test.slow(); // D-148: trvá přes 30 s i v klidu (4 workery), limit 60 s by při cizí zátěži nemíval rezervu
    const parent = await registerParent(request);
    await useSession(page, parent);
    const pending = await createConsentRequest(request, { name: e2eName('Nástroj'), scope: READ_SCOPE });

    for (const path of ['/pripojeni-ai', '/pripojeni-ai/', '/Pripojeni-AI', '/PRIPOJENI-AI/']) {
      await page.goto('/ai-asistent');
      await waitForAppReady(page);
      await page.evaluate((key) => window.sessionStorage.removeItem(key), STORAGE_KEY);

      await page.goto(`${path}#request=${pending.requestId}`);
      await waitForAppReady(page);

      await expect(consentPage(page), `cesta ${path}`).toHaveAttribute('data-consent-state', 'ready');
      expect(page.url(), `cesta ${path}: id zmizelo z adresy`).not.toContain(pending.requestId);
      expect(new URL(page.url()).hash, `cesta ${path}: fragment je pryč`).toBe('');
      expect(await storedRequestId(page), `cesta ${path}: id drží jen úložiště záložky`).toBe(pending.requestId);
    }
    problems.assertClean();
  });

  test('id zapsané procentovými kódy se přečte, rozbité procentové kódování se zahodí i s fragmentem', async ({ page, request, problems }) => {
    test.slow(); // D-148: trvá přes 30 s i v klidu (4 workery), limit 60 s by při cizí zátěži nemíval rezervu
    const parent = await registerParent(request);
    await useSession(page, parent);
    const pending = await createConsentRequest(request, { name: e2eName('Nástroj'), scope: READ_SCOPE });
    const encoded = Array.from(pending.requestId)
      .map((c) => `%${c.charCodeAt(0).toString(16).toUpperCase().padStart(2, '0')}`)
      .join('');

    await page.goto(`/pripojeni-ai#request=${encoded}`);
    await waitForAppReady(page);
    await expect(consentPage(page), 'každý znak id zapsaný jako %XX').toHaveAttribute('data-consent-state', 'ready');
    expect(new URL(page.url()).hash).toBe('');
    expect(await storedRequestId(page)).toBe(pending.requestId);

    for (const fragment of ['#request=%E0%A4%A', '#request=%', '#request=%ZZ' + 'x'.repeat(40)]) {
      await page.goto('/ai-asistent');
      await waitForAppReady(page);
      await page.evaluate((key) => window.sessionStorage.removeItem(key), STORAGE_KEY);
      await page.goto(`/pripojeni-ai${fragment}`);
      await waitForAppReady(page);
      await expect(consentPage(page), `fragment ${fragment.slice(0, 18)}`).toHaveAttribute('data-consent-state', 'no-request');
      expect(new URL(page.url()).hash, 'fragment s cizím obsahem je z adresy pryč').toBe('');
      expect(await storedRequestId(page)).toBeNull();
    }
    problems.assertClean();
  });

  test('bez sessionStorage drží id paměť stránky: žádost přežije i přihlášení, jen ne znovunačtení', async ({ page, request, problems }) => {
    const parent = await registerParent(request);
    await page.addInitScript(() => {
      Object.defineProperty(window, 'sessionStorage', {
        configurable: true,
        get() {
          throw new DOMException('The operation is insecure.', 'SecurityError');
        },
      });
    });
    const pending = await createConsentRequest(request, { name: e2eName('Nástroj'), scope: READ_SCOPE });

    await page.goto(consentLink(pending.requestId));
    await waitForAppReady(page);
    await expect(page, 'nepřihlášený uživatel jde přihlásit a adresa id nenese').toHaveURL(/\/auth\/login\?returnUrl=%2Fpripojeni-ai$/);
    expect(page.url()).not.toContain(pending.requestId);

    await page.getByLabel(/^E-mail/).fill(parent.email);
    await page.getByLabel(/^Heslo/).fill(parent.password);
    await page.getByRole('button', { name: 'Přihlásit se', exact: true }).click();
    await expect(page).toHaveURL(/\/pripojeni-ai$/);
    await waitForAppReady(page);
    await expect(consentPage(page), 'paměť skriptu přežila přihlášení v téže stránce').toHaveAttribute('data-consent-state', 'ready');

    await page.reload();
    await waitForAppReady(page);
    await expect(consentPage(page), 'bez úložiště znovunačtení id zapomene').toHaveAttribute('data-consent-state', 'no-request');
    problems.assertClean();
  });

  test('odhlášení zahodí otevřenou žádost záložky', async ({ page, request, problems }) => {
    const parent = await registerParent(request);
    await useSession(page, parent);
    const pending = await createConsentRequest(request, { name: e2eName('Nástroj'), scope: READ_SCOPE });

    await openConsent(page, pending.requestId);
    expect(await storedRequestId(page), 'žádost je v záložce').toBe(pending.requestId);

    await logoutViaMenu(page);

    // Menu přejde na přihlášení hned a odhlášení (odvolání refresh tokenu, pak smazání relace i žádosti) doběhne za ním, proto se čeká, ne čte jednou.
    await expect
      .poll(() => storedRequestId(page), { message: 'po odhlášení v záložce nic nezůstalo: další uživatel ji nezdědí' })
      .toBeNull();
    problems.assertClean();
  });
});
