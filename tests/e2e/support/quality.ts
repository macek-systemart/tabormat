import AxeBuilder from '@axe-core/playwright';
import { expect, type Page } from '@playwright/test';

// Kvalitativní kontroly obrazovky: přístupnost (axe-core, WCAG 2.1 A/AA) a vodorovné přetečení stránky.

export const AXE_TAGS = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'];

/**
 * Porušení WCAG s dopadem serious/critical jako čitelné řádky „pravidlo [dopad] popis → selektory“.
 * Rámy se sandboxem (`iframe[sandbox]`: HTML přijatého e-mailu, náhled podpisu, náhled šablony) se do axe nevkládají: nemají
 * skripty, axe se do nich nevloží a kontrola by visela do vypršení testu (D-111). `exclude('iframe[sandbox]')` je jediná cesta,
 * jak axe do rámu nepustit (`@axe-core/playwright` nemá přepínač rámu a možnost `iframes: false` nepomáhá: rámy hledá bez ní a
 * kontrola visí stejně), a vyřadí i prvek `iframe`; proto se jeho název (pravidlo `frame-title`) kontroluje tady, při každém volání.
 * Obsah rámů hlídá sanitizér na serveru a testy příslušných stránek. `exclude` vyřadí další prvky (i s obsahem); jen pro cizí
 * obsah, který aplikace neřídí.
 */
export async function seriousA11yViolations(page: Page, options?: { exclude?: string[] }): Promise<string[]> {
  let builder = new AxeBuilder({ page }).withTags(AXE_TAGS).exclude('iframe[sandbox]');
  for (const selector of options?.exclude ?? []) builder = builder.exclude(selector);
  const result = await builder.analyze();
  const violations = result.violations
    .filter((v) => v.impact === 'serious' || v.impact === 'critical')
    .map((v) => {
      const targets = v.nodes
        .slice(0, 8)
        .map((n) => n.target.join(' '))
        .join(' | ');
      const more = v.nodes.length > 8 ? ` (+${v.nodes.length - 8} dalších)` : '';
      return `${v.id} [${v.impact}] ${v.help} → ${targets}${more}`;
    });
  const unnamed = await unnamedSandboxFrames(page);
  if (unnamed.length > 0) violations.push(`frame-title [serious] Frames must have an accessible name → ${unnamed.join(' | ')}`);
  return violations;
}

/** Rámy se sandboxem bez názvu (title, aria-label, aria-labelledby), které axe nevidí (viz `seriousA11yViolations`). */
async function unnamedSandboxFrames(page: Page): Promise<string[]> {
  return page.locator('iframe[sandbox]').evaluateAll((frames) =>
    frames
      .filter((frame) => {
        const name = frame.getAttribute('aria-label') || frame.getAttribute('title');
        const labelledBy = (frame.getAttribute('aria-labelledby') ?? '')
          .split(/\s+/)
          .map((id) => document.getElementById(id)?.textContent ?? '')
          .join('');
        return !(name?.trim() || labelledBy.trim());
      })
      .map((frame) => `iframe${frame.id ? `#${frame.id}` : ''}[sandbox]`),
  );
}

export interface Overflow {
  /**
   * Šířka obsahu: dokument, nebo viewport + přetečení scrolleru AppShellu (`[data-app-scroll]`), hlavičky či sidebaru,
   * nebo viewport + o kolik vyčnívá obsah oříznutý kartou s overflow-hidden.
   */
  scrollWidth: number;
  /** Šířka viewportu projektu (page.viewportSize), ne window.innerWidth. */
  viewportWidth: number;
  /** Prvky, které přesahují pravý okraj viewportu (max. 8). */
  offenders: string[];
}

/**
 * Vodorovné přetečení obrazovky. Měří se proti šířce viewportu projektu: na mobilu (isMobile) se layout viewport
 * roztáhne podle obsahu, takže window.innerWidth i scrollWidth dokumentu rostou spolu a přetečení by nebylo vidět.
 * AppShell posouvá obsah ve vlastním scrolleru (h-screen + overflow-hidden), proto se měří i jeho scrollWidth (a zvlášť
 * hlavička a postranní panel mimo něj) a jeho ani jeho předků se kontrola „oříznuto předkem“ netýká. Záměrné posuvné
 * oblasti (overflow-x-auto u tabulek) zůstávají výjimkou: jejich obsah smí přetékat, oblast samotná ne. Přetečením je
 * i obsah, který nepřeteče stránku, ale ořízne ho kontejner s overflow-hidden (tabulka nebo sloupec akcí v kartě).
 */
export async function horizontalOverflow(page: Page): Promise<Overflow> {
  const viewportWidth = page.viewportSize()?.width ?? (await page.evaluate(() => window.innerWidth));
  return page.evaluate((viewportWidth) => {
    const describe = (el: Element) => {
      const id = el.id ? `#${el.id}` : '';
      const cls = typeof el.className === 'string' && el.className.trim() ? `.${el.className.trim().split(/\s+/).slice(0, 3).join('.')}` : '';
      return `${el.tagName.toLowerCase()}${id}${cls}`;
    };
    const scroller = document.querySelector('[data-app-scroll]');
    const overflows = (el: Element) => el.getBoundingClientRect().right > viewportWidth + 1;
    const clippedByAncestor = (el: Element) => {
      for (let a = el.parentElement; a && a !== document.body; a = a.parentElement) {
        // Scroller AppShellu a jeho předci (overflow-hidden kostra) nejsou záměrná posuvná oblast.
        if (scroller && a.contains(scroller)) continue;
        if (['auto', 'scroll', 'hidden', 'clip'].includes(getComputedStyle(a).overflowX)) return true;
      }
      return false;
    };
    const offenders: string[] = [];
    for (const el of Array.from(document.body.querySelectorAll('*'))) {
      if (el.getBoundingClientRect().width === 0 || !overflows(el) || clippedByAncestor(el)) continue;
      // Jen nejvnějšnější přesahující prvek (jeho rodič se do viewportu vejde).
      if (el.parentElement && el.parentElement !== document.body && overflows(el.parentElement)) continue;
      offenders.push(`${describe(el)} (right=${Math.round(el.getBoundingClientRect().right)})`);
      if (offenders.length >= 8) break;
    }
    const scrollerOverflow = scroller ? Math.max(0, scroller.scrollWidth - scroller.clientWidth) : 0;
    // Hlavička a postranní panel AppShellu leží mimo scroller: jejich přetečení ořízne kostra (overflow-hidden), takže
    // nezvětší scrollWidth dokumentu ani scrolleru a postranní panel ani nesahá k pravému okraji viewportu. Měří se
    // proto samy, i s posuvnými oblastmi uvnitř (menu je overflow-y-auto, široká položka by v něm přetekla do strany).
    const main = scroller?.closest('main');
    const chromeRoots = [main?.querySelector(':scope > header'), main?.parentElement?.querySelector(':scope > aside')].filter(
      (el): el is Element => !!el,
    );
    let chromeOverflow = 0;
    for (const root of chromeRoots) {
      const scrollAreas = Array.from(root.querySelectorAll('*')).filter((el) => ['auto', 'scroll'].includes(getComputedStyle(el).overflowX));
      for (const el of [root, ...scrollAreas]) {
        const over = el.scrollWidth - el.clientWidth;
        if (over <= 1 || el.getClientRects().length === 0) continue;
        chromeOverflow = Math.max(chromeOverflow, over);
        if (offenders.length < 8) offenders.push(`${describe(el)} (přetéká o ${over} px)`);
      }
    }
    // Obsah oříznutý uvnitř stránky: karta s overflow-hidden (zaoblené rohy) skryje tabulku nebo tlačítko, které se do ní
    // nevejde — stránka sama nepřeteče, ale sloupec Akce nebo část tabulky je pryč. Hlásí se kontejner s overflow-x
    // hidden/clip, ze kterého vpravo vyčnívá text nebo ovládací prvek. Záměrné ořezy se nehlásí: `truncate` (výpustka),
    // sr-only (1 px), dekorace (aria-hidden, prvky bez textu), obsah vnořené posuvné oblasti (overflow-x-auto) a prvky,
    // které ořez neovlivní (fixed, absolute s obsahujícím blokem mimo kontejner).
    const clips = (el: Element) => ['hidden', 'clip'].includes(getComputedStyle(el).overflowX);
    const clipsOrScrolls = (el: Element) => ['hidden', 'clip', 'auto', 'scroll'].includes(getComputedStyle(el).overflowX);
    const escapesBox = (el: Element, box: Element) => {
      for (let e: Element | null = el; e && e !== box; e = e.parentElement) {
        const position = getComputedStyle(e).position;
        if (position === 'fixed') return true;
        if (position === 'absolute') {
          // Obsahující blok = nejbližší umístěný předek; leží-li vně kontejneru, ořez kontejneru se prvku netýká.
          let cb = e.parentElement;
          while (cb && cb !== box && getComputedStyle(cb).position === 'static') cb = cb.parentElement;
          if (cb === box) return getComputedStyle(box).position === 'static';
          if (!cb || !box.contains(cb)) return true;
        }
      }
      return false;
    };
    const hasOwnText = (el: Element) => Array.from(el.childNodes).some((n) => n.nodeType === Node.TEXT_NODE && n.textContent?.trim());
    const isContent = (el: Element) => el.matches('a, button, input, select, textarea, table, img, video, [role="button"]') || hasOwnText(el);
    let clippedOverflow = 0;
    for (const box of Array.from(document.body.querySelectorAll('*'))) {
      if (!clips(box) || box.clientWidth <= 1 || box.getClientRects().length === 0) continue;
      if (box.scrollWidth <= box.clientWidth + 1) continue;
      const style = getComputedStyle(box);
      if (style.textOverflow === 'ellipsis') continue;
      // Kostra AppShellu (h-screen overflow-hidden) a jeho scroller se měří výše.
      if (scroller && (box === scroller || box.contains(scroller))) continue;
      const edge = box.getBoundingClientRect().right - parseFloat(style.borderRightWidth || '0');
      for (const el of Array.from(box.querySelectorAll('*'))) {
        const rect = el.getBoundingClientRect();
        if (rect.width === 0 || rect.right <= edge + 1 || !isContent(el)) continue;
        if (el.closest('[aria-hidden="true"]') && box.contains(el.closest('[aria-hidden="true"]'))) continue;
        let nested = false;
        for (let a = el.parentElement; a && a !== box; a = a.parentElement) if (clipsOrScrolls(a)) nested = true;
        if (nested || escapesBox(el, box)) continue;
        const over = Math.round(rect.right - edge);
        clippedOverflow = Math.max(clippedOverflow, over);
        if (offenders.length < 8) offenders.push(`${describe(el)} oříznutý v ${describe(box)} (o ${over} px)`);
        break;
      }
    }
    const scrollWidth = Math.max(
      document.documentElement.scrollWidth,
      viewportWidth + scrollerOverflow,
      viewportWidth + chromeOverflow,
      viewportWidth + clippedOverflow,
    );
    return { scrollWidth, viewportWidth, offenders };
  }, viewportWidth);
}

/** Aserce nad `horizontalOverflow`: stránka se na šířku viewportu projektu vejde (zpráva říká, co přesahuje). */
export async function expectNoHorizontalOverflow(page: Page, where: string): Promise<void> {
  const overflow = await horizontalOverflow(page);
  expect(
    overflow.scrollWidth,
    `${where}: vodorovné přetečení (obsah ${overflow.scrollWidth} px > viewport ${overflow.viewportWidth} px); přesahují: ${overflow.offenders.join(', ')}`,
  ).toBeLessThanOrEqual(overflow.viewportWidth + 1);
}
