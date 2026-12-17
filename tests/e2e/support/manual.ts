import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { expect, type APIRequestContext, type Locator, type Page } from '@playwright/test';
import { useSession, type Session } from './auth';
import { E2E } from './env';
import { waitForAppReady } from './ready';

// Screenshoty uživatelského návodu (web/src/content/docs/dokumentace). Běží jen přes tools/manual-screenshots.sh (projekt `manual`); každý obrázek má
// jeden scénář v specs/manual a jméno doslova v `shot(page, '<jméno>')`, podle toho je páruje tools/manual.mjs.

const REPO = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
const SHOTS = join(REPO, 'web', 'src', 'assets', 'screenshots');
/** Image stacku nemá verzi vydání (0.0.0-dev); na obrázku je ta, kterou popisuje CHANGELOG. */
const VERSION = /^## \[(\d+\.\d+\.\d+)\]/m.exec(readFileSync(join(REPO, 'CHANGELOG.md'), 'utf8'))![1];
/** Co na ostré instalaci není. */
const DEMO_ONLY = [
  '[data-demo-banner], [data-demo-accounts], [data-demo-invitation], nav a[href$="/ukazka/posta"]',
  '[data-delivery-status="Demo"], :has(> * [data-delivery-status="Demo"]) > [data-delivery-hint]',
  '[data-message-delivery="Demo"], [data-thread-message]:has([data-message-delivery="Demo"]) [data-message-delivery-hint]',
].join(', ');

export interface ShotOptions {
  /** Jen tato část stránky (s okrajem), jinak celé okno prohlížeče. */
  of?: Locator;
  /** Prvky, na které krok návodu ukazuje: dostanou barevný rámeček. */
  mark?: Locator | Locator[];
  /** Okraj kolem `of` v px. */
  padding?: number;
  /** Nechat na obrázku pruh, účty a poštu dema (kapitola o ukázce); jinak se schovají, na ostré instalaci nejsou. */
  demo?: boolean;
}

/** Ukázkové účty dema (DemoAccounts). */
export const DEMO = {
  organizer: 'poradatel@tabormat.test',
  /** Rodič se schválenou a zaplacenou přihláškou. */
  parentPaid: 'rodic1@tabormat.test',
  /** Rodič s přihláškou k doplnění. */
  parentToComplete: 'rodic4@tabormat.test',
  password: 'tabormat-demo',
} as const;

/** Přihlásí stránku do dema ukázkovým účtem a otevře `path`; vrací relaci pro přímá volání API. */
export async function openDemo(page: Page, request: APIRequestContext, email: string, path: string): Promise<Session> {
  const response = await request.post(`${E2E.demoUrl}/api/auth/login`, { data: { email, password: DEMO.password } });
  expect(response.status(), `přihlášení ${email} do dema`).toBe(200);
  const session = { ...(await response.json()), email, password: DEMO.password } as Session;
  await useSession(page, session);
  await page.goto(`${E2E.demoUrl}${path}`);
  await waitForAppReady(page);
  return session;
}

/**
 * Uloží obrázek návodu jako WebP. Obrázek ukazuje dokreslenou stránku bez toastů a bez blikajícího kurzoru; co je na něm vidět, jsou smyšlená
 * data dema nebo e2e stacku. Rodné číslo ani zdravotní údaj na obrázek nepatří: `shot` takový obrázek odmítne.
 */
export async function shot(page: Page, name: string, { of, mark = [], padding = 16, demo = false }: ShotOptions = {}): Promise<void> {
  // Po vložení rámce s náhledem e-mailu (srcdoc) Playwright občas nepovažuje stránku za klidnou, dokud její hlavní rámec nepošle další požadavek.
  if (await page.locator('iframe').count()) await page.evaluate(() => fetch('/').then((r) => r.text()));
  await waitForAppReady(page);
  await expect(page.locator('[data-toast]')).toHaveCount(0, { timeout: 20_000 });
  const hidden = demo ? null : await page.addStyleTag({ content: `${DEMO_ONLY} { display: none !important }` });
  await page.evaluate((version) => {
    const texts = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    while (texts.nextNode()) {
      const text = texts.currentNode.nodeValue ?? '';
      if (text.includes('0.0.0-dev')) texts.currentNode.nodeValue = text.replace('0.0.0-dev', version);
    }
  }, VERSION);
  if (of) await of.scrollIntoViewIfNeeded();
  await page.evaluate(() => document.fonts.ready.then(() => undefined));

  const marks = [];
  for (const locator of [mark].flat()) marks.push(await locator.boundingBox());
  expect(marks, `${name}: označený prvek je vidět`).not.toContain(null);
  await page.evaluate((boxes) => {
    for (const box of boxes) {
      const ring = document.createElement('div');
      ring.dataset.manualMark = '';
      ring.style.cssText = `position:fixed;z-index:2147483647;pointer-events:none;border:3px solid #e8590c;border-radius:10px;
        left:${box!.x - 6}px;top:${box!.y - 6}px;width:${box!.width + 12}px;height:${box!.height + 12}px;box-shadow:0 0 0 3px rgb(255 255 255 / .85)`;
      document.body.append(ring);
    }
  }, marks);

  try {
    const view = page.viewportSize()!;
    const box = of ? await of.boundingBox() : { x: 0, y: 0, ...view };
    expect(box, `${name}: část stránky pro obrázek je vidět`).not.toBeNull();
    const pad = of ? padding : 0;
    const x = Math.max(0, box!.x - pad);
    const y = Math.max(0, box!.y - pad);
    const clip = { x, y, width: Math.min(view.width, box!.x + box!.width + pad) - x, height: Math.min(view.height, box!.y + box!.height + pad) - y };
    await expectNoSensitiveText(page, name, clip);

    // Playwright ukládá jen PNG a JPEG, na WebP (zhruba třetina velikosti PNG) ho převede prohlížeč. Snímek přímo přes CDP po sobě vypne
    // emulaci ostrosti (každý další by byl 1×) a výřez počítá od začátku dokumentu, ne od okna.
    const png = await page.screenshot({ clip, animations: 'disabled' });
    const data = await page.evaluate(async (base64) => {
      const bytes = Uint8Array.from(atob(base64), (c) => c.charCodeAt(0));
      const image = await createImageBitmap(new Blob([bytes], { type: 'image/png' }));
      const canvas = document.createElement('canvas');
      canvas.width = image.width;
      canvas.height = image.height;
      canvas.getContext('2d')!.drawImage(image, 0, 0);
      return canvas.toDataURL('image/webp', 0.88).split(',')[1];
    }, png.toString('base64'));
    mkdirSync(SHOTS, { recursive: true });
    writeFileSync(join(SHOTS, `${name}.webp`), Buffer.from(data, 'base64'));
  } finally {
    await page.evaluate(() => document.querySelectorAll('[data-manual-mark]').forEach((ring) => ring.remove()));
    await hidden?.evaluate((style) => (style as HTMLElement).remove());
  }
}

/** Rodné číslo ve výřezu, v textu i ve vyplněném poli. */
async function expectNoSensitiveText(page: Page, name: string, clip: { x: number; y: number; width: number; height: number }): Promise<void> {
  const found = await page.evaluate(({ x, y, width, height }) => {
    const birthNumber = /(^|\D)\d{6}\s?\/\s?\d{3,4}(\D|$)/;
    const inside = (r: DOMRect) => r.width > 0 && r.right > x && r.left < x + width && r.bottom > y && r.top < y + height;
    const texts = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    while (texts.nextNode()) {
      const range = document.createRange();
      range.selectNodeContents(texts.currentNode);
      if (birthNumber.test(texts.currentNode.nodeValue ?? '') && inside(range.getBoundingClientRect())) return true;
    }
    return [...document.querySelectorAll('input, textarea')].some(
      (field) => birthNumber.test((field as HTMLInputElement).value) && inside(field.getBoundingClientRect()),
    );
  }, clip);
  expect(found, `${name}: na obrázku návodu je rodné číslo`).toBe(false);
}
