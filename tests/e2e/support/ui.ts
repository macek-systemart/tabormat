import { readFile } from 'node:fs/promises';
import { expect, type Download, type Locator, type Page, type Response } from '@playwright/test';
import { E2E } from './env';
import { waitForAppReady } from './ready';

// Společné UI kroky (přihlášení formulářem, odhlášení, toasty, stahování souborů).

/** Přihlášení přes formulář /auth/login; čeká na cílovou routu role. */
export async function loginViaForm(page: Page, email: string, password: string, expectedPath: RegExp | string) {
  await page.goto('/auth/login');
  await waitForAppReady(page);
  await page.getByLabel(/^E-mail/).fill(email);
  await page.getByLabel(/^Heslo/).fill(password);
  await page.getByRole('button', { name: 'Přihlásit se', exact: true }).click();
  await expect(page).toHaveURL(typeof expectedPath === 'string' ? new RegExp(`${expectedPath}$`) : expectedPath);
  await waitForAppReady(page);
}

/**
 * Zadá ověřovací kód registrace (D-059) do formuláře s kódem (registrace, krok průvodce, přihlášení neověřeného účtu,
 * stránka odkazu) a potvrdí „Ověřit a přihlásit se“. `scope` = část stránky s formulářem (výchozí celá stránka).
 */
export async function enterVerificationCode(page: Page, code: string, scope: Locator | Page = page) {
  await scope.getByLabel(/^Ověřovací kód/).fill(code);
  await scope.getByRole('button', { name: 'Ověřit a přihlásit se' }).click();
}

/** Odhlášení přes uživatelské menu v hlavičce AppShellu. */
export async function logoutViaMenu(page: Page) {
  await page.getByRole('button', { name: 'Uživatelské menu' }).click();
  await page.getByRole('menu').getByRole('menuitem', { name: /Odhlásit se/ }).click();
  await expect(page).toHaveURL(/\/auth\/login$/);
}

/**
 * Klik na položku hlavní navigace AppShellu. Na úzkém viewportu (pod lg) je postranní panel zavřený: otevře ho tlačítko
 * „Otevřít menu“ v hlavičce; na desktopu je navigace vidět stále.
 */
export async function openMenuLink(page: Page, name: string | RegExp) {
  const menuButton = page.getByRole('button', { name: 'Otevřít menu' });
  if (await menuButton.isVisible()) await menuButton.click();
  await page.getByRole('navigation', { name: 'Hlavní navigace' }).getByRole('link', { name }).click();
}

/** Toast (ToastHost v App.razor: [data-toast][data-toast-level]) s daným textem. */
export function toast(page: Page, text: string | RegExp, level?: 'success' | 'error' | 'warning' | 'info'): Locator {
  const selector = level ? `[data-toast][data-toast-level="${level}"]` : '[data-toast]';
  return page.locator(selector).filter({ hasText: text }).first();
}

export interface CapturedFile {
  response: Response;
  contentType: string;
  body: Buffer;
  download?: Download;
}

/**
 * Klikne na prvek, který stahuje soubor (FileDownloadService → fetch na API → blob → <a download>),
 * a vrátí odpověď API (content-type, tělo) i událost download.
 */
export async function captureDownload(page: Page, apiUrlPart: string | RegExp, trigger: () => Promise<void>): Promise<CapturedFile> {
  const matches = (url: string) =>
    // Jen volání API: aplikace a API jsou jeden origin, takže `startsWith(E2E.apiUrl)` by chytilo i dokument stránky (její adresa může obsahovat `/files/` apod.).
    url.startsWith(`${E2E.apiUrl}/api/`) && (typeof apiUrlPart === 'string' ? url.toLowerCase().includes(apiUrlPart.toLowerCase()) : apiUrlPart.test(url));
  const [response, download] = await Promise.all([
    page.waitForResponse((r) => matches(r.url()) && r.request().method() !== 'OPTIONS', { timeout: 20_000 }),
    page.waitForEvent('download', { timeout: 20_000 }),
    trigger(),
  ]);
  expect(response.status(), `stažení ${response.url()}`).toBe(200);
  // Obsah bereme ze staženého souboru, tedy z toho, co uživatel opravdu dostane. Tělo HTTP odpovědi tu spolehlivé není:
  // autentizované odpovědi API mají Cache-Control: no-store (D-041) a Chromium jejich tělo pro DevTools nedrží.
  const body = await readFile(await download.path());
  return { response, contentType: response.headers()['content-type'] ?? '', body, download };
}

/**
 * Řádek faktury (InvoiceManagementPanel) má v řádku jen Stáhnout PDF, Odeslat e-mailem a Zaznamenat platbu; Náhled PDF,
 * Odeslat upomínku, Stornovat a Vrátit platbu jsou v menu ⋯ (B-103), se stejnými `title`, a v DOM jsou jen při otevřeném
 * menu. Otevře menu řádku (je-li zavřené); položky pak najde `row.getByTitle(...)` jako dřív tlačítka.
 */
export async function openInvoiceMenu(row: Locator): Promise<void> {
  const trigger = row.locator('[data-invoice-more]');
  if ((await trigger.getAttribute('aria-expanded')) !== 'true') await trigger.click();
  await expect(row.getByRole('menu')).toBeVisible();
}

/** Zavře otevřené menu ⋯ řádku faktury (Escape), aby jeho průhledné pozadí nepřekrylo další kliknutí. */
export async function closeInvoiceMenu(row: Locator): Promise<void> {
  await row.locator('[data-invoice-more]').press('Escape');
  await expect(row.getByRole('menu')).toHaveCount(0);
}

/**
 * Titulky akcí řádku faktury v řádku i v menu ⋯ (B-103): menu otevře, přečte a zavře. Pro tvrzení „akce tu není“,
 * která by při zavřeném menu platila vždy.
 */
export async function invoiceRowActions(row: Locator): Promise<string[]> {
  await openInvoiceMenu(row);
  const titles = await row.locator('button[title]:not([data-invoice-more])').evaluateAll((buttons) => buttons.map((b) => b.getAttribute('title') ?? ''));
  await closeInvoiceMenu(row);
  return titles;
}

/** Datum pro <input type=date>: yyyy-MM-dd. */
export function isoDate(d: Date): string {
  return d.toISOString().slice(0, 10);
}
