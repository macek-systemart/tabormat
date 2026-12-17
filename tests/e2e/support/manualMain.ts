import type { Page } from '@playwright/test';
import { useSession, type Session } from './auth';
import { E2E } from './env';
import { waitForAppReady } from './ready';

// Scénáře návodu z hlavní instance stacku: registrace, /setup, nastavení pošty, zálohy, AI a klíče API, které demo nedovolí. Účty jsou tu pokaždé nové
// (druhý běh by na stejnou adresu ověřovací kód nedostal), proto se na obrázku jejich adresy a jiné hodnoty, které se s každým během mění, nahradí
// ukázkovými (`onPicture`).

/** Okno telefonu, pro kroky, které rodič typicky dělá na telefonu. */
export const PHONE = { width: 390, height: 844 } as const;

/** Osoby a organizace na obrázcích, stejné jako v demu. */
export const SAMPLE = {
  organizer: 'poradatel@tabormat.test',
  parent: 'jana.svobodova@tabormat.test',
  organization: 'Táborníci z Vysočiny, z.s.',
} as const;

/**
 * Otevře stránku hlavní instance, s `session` jako přihlášený uživatel. Stack má organizací víc, a proto se představuje jako Tabormat a nabízí
 * první nastavení; na obrázku vypadá jako hotová instalace jedné organizace (mimo samotné /setup).
 */
export async function openMain(page: Page, path: string, session?: Session): Promise<void> {
  if (path !== '/setup') {
    await page.route(/\/api\/system\/instance$/, async (route) => {
      const real = await route.fetch();
      await route.fulfill({ response: real, json: { ...(await real.json()), organizationName: SAMPLE.organization, shortName: 'Táborníci' } });
    });
    await page.route(/\/api\/setup\/status$/, (route) => route.fulfill({ json: { available: false } }));
  }
  if (session) await useSession(page, session);
  await page.goto(`${E2E.baseUrl}${path}`);
  await waitForAppReady(page);
}

/**
 * Přepíše na stránce text (i ve vyplněných polích), který je v každém běhu jiný, na ukázkový; stav aplikace se tím nemění. S e-mailem účtu se změní
 * i jeho první písmeno v kolečku u jména.
 */
export async function onPicture(page: Page, replacements: Record<string, string>): Promise<void> {
  // Vedle rámce s náhledem e-mailu se stránka uklidní až po dalším požadavku, stejně jako v `shot`.
  if (await page.locator('iframe').count()) await page.evaluate(() => fetch('/').then((r) => r.text()));
  await waitForAppReady(page);
  await page.evaluate((pairs) => {
    const initials = new Map(pairs.filter(([from]) => from.includes('@')).map((pair) => pair.map((text) => text[0].toUpperCase()) as [string, string]));
    const replaced = (text: string) => initials.get(text.trim()) ?? pairs.reduce((result, [from, to]) => result.replaceAll(from, to), text);
    const texts = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    while (texts.nextNode()) {
      const text = texts.currentNode.nodeValue ?? '';
      if (replaced(text) !== text) texts.currentNode.nodeValue = replaced(text);
    }
    for (const field of document.querySelectorAll<HTMLInputElement | HTMLTextAreaElement>('input:not([type=file]), textarea')) {
      if (replaced(field.value) !== field.value) field.value = replaced(field.value);
    }
  }, Object.entries(replacements));
}

/** Smyšlené logo oddílu (stan pod stromem) jako PNG. */
export async function sampleLogo(page: Page): Promise<Buffer> {
  const canvas = await page.context().newPage();
  await canvas.setContent(`<body style="margin:0"><svg xmlns="http://www.w3.org/2000/svg" width="256" height="256" viewBox="0 0 64 64">
    <circle cx="32" cy="32" r="31" fill="#1f6f8b"/><path d="M44 12l9 16h-5l7 12H33l7-12h-5z" fill="#bfe3d0"/>
    <path d="M24 22L6 48h36z" fill="#fff"/><path d="M24 30l-8 18h16z" fill="#f2a541"/></svg></body>`);
  const png = await canvas.locator('svg').screenshot({ omitBackground: true });
  await canvas.close();
  return png;
}
