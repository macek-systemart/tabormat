import type { Browser, Locator, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { E2E } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { scaled } from '../../support/timeouts';
import { waitForMail, type MailDetail } from '../../support/mailpit';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { allowSandboxFrameNotice } from '../../support/sandboxFrame';
import { toast } from '../../support/ui';

// D-107, D-110 (etapa P): pořadatel si v „Nastavení pošty“ upraví podpis e-mailů (editor i HTML), vidí náhled s ukázkovou akcí,
// uloží ho a rodič ho dostane v e-mailu spolu s blokem akce. Editor je vlastní (`TmRichTextEditor`, contenteditable +
// wwwroot/js/rich-text.js, bez knihovny a CDN), takže tenhle soubor je jeho jediná zkouška v prohlížeči: formát, odkaz, barva,
// vložení z Gmailu a ovládání klávesnicí. Text e-mailu a blok akce v e-mailu ověřují dál integrační testy (EmailSignatureTests).

const card = (page: Page) => page.locator('[data-mail-signature-card]');
const surface = (page: Page) => card(page).getByRole('textbox', { name: 'Podpis e-mailů', exact: true });
const htmlField = (page: Page) => card(page).getByLabel('Podpis e-mailů (HTML)');
const tool = (page: Page, name: string) => card(page).getByRole('toolbar', { name: 'Formát textu' }).getByRole('button', { name });
const preview = (page: Page) => page.frameLocator('[data-signature-preview]');
const saveButton = (page: Page) => card(page).getByRole('button', { name: 'Uložit', exact: true });
const eventBlockSwitch = (page: Page) => card(page).getByRole('switch', { name: 'Přidat blok akce' });
const unsaved = (page: Page) => card(page).locator('[data-signature-unsaved]');
const UNSAVED = 'Změny zatím nejsou uložené.';

/**
 * Náhled je `iframe sandbox=""` bez skriptů, takže výšku jeho obsahu nejde změřit v něm: změří se kopie dokumentu (`srcdoc`)
 * v samostatné stránce o šířce rámu. Výchozí podpis s blokem akce se do rámu musí vejít celý (UX review P: poslední řádek
 * s kontakty byl uříznutý, na telefonu celý podpis pořadatele, a rám se klávesnicí neposouvá).
 */
async function expectPreviewShowsAll(page: Page, browser: Browser, where: string) {
  const frame = page.locator('[data-signature-preview]');
  const srcdoc = (await frame.getAttribute('srcdoc')) ?? '';
  const box = (await frame.boundingBox())!;
  const context = await browser.newContext({ viewport: { width: Math.floor(box.width) - 2, height: 200 } });
  try {
    const copy = await context.newPage();
    await copy.setContent(srcdoc);
    const needs = await copy.evaluate(() => document.documentElement.scrollHeight);
    expect(needs, `${where}: náhled ukáže celý výchozí podpis (obsah ${needs} px, rám ${Math.round(box.height)} px)`).toBeLessThanOrEqual(
      Math.round(box.height) - 2,
    );
  } finally {
    await context.close();
  }
}

/** Přepínač je skrytý `sr-only` input, proto se klikne na jeho štítek (jako u přepínače Registrace). */
async function setEventBlock(page: Page, on: boolean) {
  // `has` se vyhodnocuje uvnitř štítku: vnitřní lokátor proto nesmí začínat od karty.
  await card(page)
    .locator('label')
    .filter({ has: page.getByRole('switch', { name: 'Přidat blok akce' }) })
    .click();
  if (on) {
    await expect(eventBlockSwitch(page)).toBeChecked();
  } else {
    await expect(eventBlockSwitch(page)).not.toBeChecked();
  }
}

/**
 * Blok akce v e-mailu poznáme podle štítků „Termín:“ a „Místo:“, které text e-mailu (šablona) sám nenese, a to v HTML i v textové
 * části; na vzhled bloku (inline styl) se test neváže. Název akce v něm být nemusí dokazovat nic: nese ho i tělo šablony.
 */
function expectEventBlock(mail: MailDetail, camp: api.CampSeed, where: string) {
  expect(mail.HTML, `${where}: blok akce v HTML (termín)`).toContain('Termín:');
  expect(mail.HTML, `${where}: blok akce v HTML (místo)`).toContain('Místo: Sázava, Středočeský kraj');
  expect(mail.Text, `${where}: blok akce v textu (termín)`).toContain('Termín:');
  expect(mail.Text, `${where}: blok akce v textu (místo)`).toContain('Místo: Sázava, Středočeský kraj');
  expect(mail.HTML, `${where}: blok akce nese název akce`).toContain(camp.name);
}

function expectNoEventBlock(mail: MailDetail, where: string) {
  for (const label of ['Termín:', 'Místo:']) {
    expect(mail.HTML, `${where}: v HTML není ${label}`).not.toContain(label);
    expect(mail.Text, `${where}: v textu není ${label}`).not.toContain(label);
  }
}

/**
 * Řádek adresy z fakturačních údajů (registrace v support/api.ts): nese ho jen výchozí podpis. Jméno organizace by nedokázalo nic,
 * to je v e-mailu i jinde.
 */
const DEFAULT_SIGNATURE_ADDRESS = 'Testovací 42, 11000 Praha';

async function openMailSettings(page: Page) {
  await page.goto('/organizer/mail-settings');
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: 'Nastavení pošty' })).toBeVisible();
  await expect(card(page)).toBeVisible();
  await expect(surface(page)).toBeVisible();
  // Plocha bere psaní až po načtení modulu editoru: dřív modul text napsaný mezitím přepsal i s výběrem.
  await expect(surface(page)).toBeEditable();
}

async function showHtml(page: Page): Promise<Locator> {
  await card(page).getByRole('tab', { name: 'HTML' }).click();
  await expect(htmlField(page)).toBeVisible();
  return htmlField(page);
}

async function showEditor(page: Page) {
  await card(page).getByRole('tab', { name: 'Editor' }).click();
  await expect(surface(page)).toBeVisible();
}

/** Nahradí celý text v editoru napsaným textem (kurzor v editoru, vybrat vše, psát). */
async function typeOver(page: Page, text: string) {
  await surface(page).click();
  await page.keyboard.press('Control+A');
  await page.keyboard.type(text);
}

async function save(page: Page) {
  await saveButton(page).click();
  await expect(toast(page, 'Podpis e-mailů je uložený.', 'success')).toBeVisible();
  await expect(saveButton(page), 'fokus zůstane na tlačítku').toBeFocused();
  await expect(unsaved(page), 'po uložení nic neuloženého nezbývá').toHaveText('');
}

// Náhled je `iframe sandbox=""` (jako formátovaný pohled schránky): axe do něj vložit nejde, rám nese jen vykreslený podpis bez
// skriptů a jeho title a sandbox hlídají aserce testu. Zbytek stránky axe kontroluje.
async function expectPageIsClean(page: Page, where: string) {
  expect(await seriousA11yViolations(page), `axe-core: ${where}`).toEqual([]);
  await expectNoHorizontalOverflow(page, where);
}

/**
 * Nebezpečné vzorky nesou `<img src="x" onerror=…>`: obrázek je povolený (logo), jen ovladač musí pryč. Adresa `x` se proto vrátí jako
 * opravdový obrázek, ať načtení nehlásí chybu sítě (kontrola `problems` se kvůli tomu nerozšiřuje).
 */
async function servePixelAsX(page: Page) {
  await page.route('**/x', (route) =>
    route.fulfill({ status: 200, contentType: 'image/gif', body: Buffer.from('R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7', 'base64') }),
  );
}

/** Modul plochy (wwwroot/js/rich-text.js), který komponenta načítá; test ho volá přímo na prvku plochy. */
type RichTextModule = { setHtml(element: HTMLElement, html: string): void };

const POSITIONING = ['position', 'z-index', 'top', 'left', 'right', 'bottom'];

/**
 * Vlastnosti stylu prvků plochy (po rozkladu na jednotlivé vlastnosti). Porovnává se po vlastnostech, ne podle podřetězce:
 * background-position, border-left a padding-left jsou rozvržení, které pošta potřebuje.
 */
async function surfaceStyleProperties(locator: Locator): Promise<string[]> {
  return locator.evaluate((root) => Array.from(root.querySelectorAll('[style]')).flatMap((element) => Array.from((element as HTMLElement).style)));
}

function expectNoPositioning(properties: string[], where: string) {
  const positioning = properties.filter((property) => POSITIONING.includes(property) || property.startsWith('inset'));
  expect(positioning, `${where}: styl bez polohování`).toEqual([]);
}

test.describe('podpis e-mailů pořadatele', () => {
  test('úprava, náhled, uložení, podpis v e-mailu rodiči a návrat k výchozímu', async ({ browser, page, problems, request }) => {
    test.setTimeout(scaled(240_000));
    allowSandboxFrameNotice(problems);
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);

    await useSession(page, org);
    await openMailSettings(page);

    await test.step('výchozí podpis je z profilu a náhled ukazuje ukázkovou akci', async () => {
      await expect(surface(page)).toContainText(org.organizationName);
      await expect(preview(page).locator('body')).toContainText(org.organizationName);
      await expect(preview(page).locator('body')).toContainText('Název vaší akce');
      await expect(eventBlockSwitch(page)).toBeChecked();
      await expect(page.locator('[data-signature-preview]'), 'náhled je rám bez skriptů a bez klikacích odkazů').toHaveAttribute('sandbox', '');
      await expect(page.locator('[data-signature-preview]')).toHaveAttribute('title', 'Náhled podpisu');
      await expect(unsaved(page), 'načtený podpis nemá neuložené změny').toHaveText('');
      await expectPageIsClean(page, 'nastavení pošty s kartou podpisu');
    });

    await test.step('náhled ukáže celý výchozí podpis s blokem akce na počítači i na telefonu', async () => {
      await expectPreviewShowsAll(page, browser, '1440 px');
      await page.setViewportSize({ width: 390, height: 844 });
      await expect(card(page)).toBeVisible();
      await expectPreviewShowsAll(page, browser, '390 px');
      await page.setViewportSize({ width: 1440, height: 900 });
    });

    await test.step('formát: tučně, odkaz a barva z nástrojů, jak je nese HTML', async () => {
      await typeOver(page, 'Orlíci z. s. podpis e2e');
      await page.keyboard.press('Control+A');

      await tool(page, 'Tučně').click();
      await expect(tool(page, 'Tučně')).toHaveAttribute('aria-pressed', 'true');

      await tool(page, 'Odkaz').click();
      await expect(card(page).getByLabel('Adresa odkazu')).toBeFocused();
      await card(page).getByLabel('Adresa odkazu').fill('slovo');
      await card(page).getByRole('button', { name: 'Vložit odkaz' }).click();
      await expect(card(page).locator('[data-rte-link-error]')).toContainText('Zadejte adresu odkazu');
      await card(page).getByLabel('Adresa odkazu').fill('www.orlici.example');
      await card(page).getByRole('button', { name: 'Vložit odkaz' }).click();
      await expect(card(page).locator('[data-rte-link-form]')).toHaveCount(0);

      await page.keyboard.press('Control+A');
      await tool(page, 'Barva textu').click();
      await card(page).getByRole('button', { name: 'Barva textu: Červená' }).click();
      await expect(card(page).locator('[data-rte-palette]')).toHaveCount(0);

      const html = await showHtml(page);
      await expect(html).toHaveValue(/<(b|strong)[ >]/);
      await expect(html).toHaveValue(/<a href="https:\/\/www\.orlici\.example\/?"/);
      await expect(html).toHaveValue(/color: ?rgb\(185, 28, 28\)/);
      await showEditor(page);
    });

    await test.step('karta HTML upravuje tentýž text a editor ho převezme', async () => {
      const html = await showHtml(page);
      await html.fill('<p>Podpis e2e <b>tučně</b> <a href="https://www.orlici.example">web</a></p>');
      await showEditor(page);
      await expect(surface(page)).toContainText('Podpis e2e tučně web');
      await expect(surface(page).locator('b')).toHaveText('tučně');
    });

    await test.step('náhled sleduje text i přepínač bloku akce', async () => {
      await expect(preview(page).locator('body')).toContainText('Podpis e2e tučně web');
      await expect(preview(page).locator('body')).toContainText('Název vaší akce');

      await setEventBlock(page, false);
      await expect(preview(page).locator('body')).not.toContainText('Název vaší akce');
      await expect(preview(page).locator('body')).toContainText('Podpis e2e tučně web');

      await setEventBlock(page, true);
      await expect(preview(page).locator('body')).toContainText('Název vaší akce');
      await expect(unsaved(page), 'text i přepínač jsou koncept, dokud se neuloží').toHaveText(UNSAVED);
    });

    await test.step('uložení a po obnovení stránky platí uložený podpis', async () => {
      await save(page);
      await expectPageIsClean(page, 'karta podpisu po uložení');

      await page.reload();
      await waitForAppReady(page);
      await expect(surface(page)).toContainText('Podpis e2e tučně web');
      await expect(eventBlockSwitch(page)).toBeChecked();
      await expect(preview(page).locator('body')).toContainText('Podpis e2e tučně web');
    });

    await test.step('rodič dostane podpis a blok akce, v textu s odkazem v závorce', async () => {
      const application = await api.seedSubmittedApplication(request, camp);
      const mail = await waitForMail(request, application.parent.email, 'Přihláška přijata ke zpracování');

      expect(mail.HTML, 'podpis pořadatele').toContain('Podpis e2e');
      expect(mail.HTML, 'tučně z editoru').toMatch(/<(b|strong)[ >]tučně<\/(b|strong)>/);
      expect(mail.HTML, 'odkaz z editoru').toMatch(/<a href="https:\/\/www\.orlici\.example\/?"/);
      expect(mail.HTML, 'vlastní podpis nahradil výchozí').not.toContain(DEFAULT_SIGNATURE_ADDRESS);
      expectEventBlock(mail, camp, 'blok zapnutý');
      expect(mail.Text, 'text e-mailu: podpis a odkaz s adresou').toMatch(/Podpis e2e tučně web \(https:\/\/www\.orlici\.example\/?\)/);
    });

    await test.step('bez bloku akce nese e-mail jen podpis', async () => {
      await setEventBlock(page, false);
      await save(page);

      const application = await api.seedSubmittedApplication(request, camp);
      const mail = await waitForMail(request, application.parent.email, 'Přihláška přijata ke zpracování');
      expect(mail.HTML, 'podpis v HTML').toContain('Podpis e2e');
      expect(mail.Text, 'podpis v textu').toContain('Podpis e2e tučně web');
      expectNoEventBlock(mail, 'blok vypnutý');
    });

    await test.step('Obnovit výchozí se zeptá, vrátí podpis z profilu a po uložení se k němu e-maily drží', async () => {
      await card(page).getByRole('button', { name: 'Obnovit výchozí' }).click();
      const dialog = page.getByRole('dialog', { name: 'Obnovit výchozí podpis?' });
      await expect(dialog).toBeVisible();
      await dialog.getByRole('button', { name: 'Zrušit' }).click();
      await expect(surface(page)).toContainText('Podpis e2e tučně web');

      await card(page).getByRole('button', { name: 'Obnovit výchozí' }).click();
      await page.getByRole('dialog', { name: 'Obnovit výchozí podpis?' }).getByRole('button', { name: 'Obnovit výchozí' }).click();
      await expect(surface(page)).toContainText(org.organizationName);
      await expect(surface(page)).toContainText(DEFAULT_SIGNATURE_ADDRESS);
      await expect(surface(page)).not.toContainText('Podpis e2e');

      await setEventBlock(page, true);
      await save(page);

      const application = await api.seedSubmittedApplication(request, camp);
      const mail = await waitForMail(request, application.parent.email, 'Přihláška přijata ke zpracování');
      expect(mail.HTML, 'výchozí podpis z profilu (řádek adresy z fakturačních údajů)').toContain(DEFAULT_SIGNATURE_ADDRESS);
      expect(mail.Text, 'výchozí podpis v textu').toContain(DEFAULT_SIGNATURE_ADDRESS);
      expect(mail.HTML, 'výchozí podpis nese řádek kontaktů').toMatch(/E: <a href="mailto:/);
      expect(mail.Text, 'řádek kontaktů v textu').toMatch(/E: \S+@\S+/);
      expect(mail.HTML).not.toContain('Podpis e2e');
      expect(mail.Text).not.toContain('Podpis e2e');
      expectEventBlock(mail, camp, 'blok znovu zapnutý');
    });

    problems.assertClean();
  });

  test('vložení z Gmailu zachová formát a zahodí skripty, ovladače, zastřené odkazy a polohování', async ({ page, problems, request }) => {
    allowSandboxFrameNotice(problems);
    await servePixelAsX(page);
    const org = await api.registerOrganizer(request);
    await useSession(page, org);
    await openMailSettings(page);

    // Schránka Gmailu: obálka s komentáři, tučné, odkaz, barva, a to, co v podpisu být nesmí.
    const gmail =
      '<meta charset="utf-8"><!--StartFragment--><div id="x" class="gmail_default" onclick="alert(1)">' +
      '<b style="color: rgb(185, 28, 28);">Gmail podpis</b> ' +
      '<a href="https://example.com/" onmouseover="alert(2)">odkaz</a> ' +
      '<a href="javascript:alert(3)">zlý odkaz</a>' +
      '<script>alert(4)</script><style>b{color:red}</style>' +
      // Zastřená schémata: mezera před schématem, jiná velikost písmen, tabulátor uvnitř (entita), data:.
      '<a href=" javascript:alert(5)">odkaz s mezerou</a>' +
      '<a href="JaVaScRiPt:alert(6)">odkaz s velkými písmeny</a>' +
      '<a href="java&#x09;script:alert(7)">odkaz s tabulátorem</a>' +
      '<a href="data:text/html,<b>x</b>">odkaz data</a>' +
      '<img src="x" onerror="alert(8)" alt="obrázek"><svg onload="alert(9)"><circle r="5"></circle></svg>' +
      '<form action="https://evil.example/"><input name="q" value="v"><button>Odeslat</button></form>' +
      // Vložený text nesmí vystoupit z plochy editoru a překrýt stránku (position, z-index, odsazení).
      '<span style="position: fixed; top: 0px; left: 0px; z-index: 9999; color: rgb(30, 58, 95);">Pokrývá stránku</span>' +
      '<span style="position: absolute; inset: 0px;">Jen poloha</span>' +
      // Rozvržení, které pošta potřebuje a které jen obsahuje jméno polohovací vlastnosti, zůstává. (Zarovnání je na střed: `insertHTML`
      // zahodí zbytečné `text-align: left`, které se shoduje s okolím; že ho čistič ponechává, ukazuje `setHtml` v testu níže.)
      '<div style="padding-left: 12px; text-align: center; border-left: 3px solid rgb(30, 58, 95); background-position: left top;">Zachované styly</div>' +
      '</div><!--EndFragment-->';

    await surface(page).click();
    await page.keyboard.press('Control+A');
    await surface(page).evaluate((element, html) => {
      const data = new DataTransfer();
      data.setData('text/html', html);
      data.setData('text/plain', 'Gmail podpis odkaz zlý odkaz');
      element.dispatchEvent(new ClipboardEvent('paste', { clipboardData: data, bubbles: true, cancelable: true }));
    }, gmail);

    await expect(surface(page)).toContainText('Gmail podpis odkaz zlý odkaz');
    // Plocha editoru má vlastní kontext vykreslování: i co by čistič přehlédl, nepřekryje stránku kolem.
    const containment = await surface(page).evaluate((element) => {
      const style = getComputedStyle(element);
      return { contain: style.contain, isolation: style.isolation };
    });
    expect(containment.contain).toContain('paint');
    expect(containment.isolation).toBe('isolate');

    const hrefs = await surface(page).evaluate((root) => Array.from(root.querySelectorAll('a')).map((a) => a.getAttribute('href')));
    expect(hrefs.filter((href) => href !== null), 'jediný odkaz, který zůstal s adresou, je ten bezpečný').toEqual(['https://example.com/']);
    await expect(surface(page).locator('svg, form, input, button'), 'svg a formulář nezůstaly').toHaveCount(0);
    expectNoPositioning(await surfaceStyleProperties(surface(page)), 'po vložení z Gmailu');
    const kept = await surface(page).evaluate((root) => {
      const element = Array.from(root.querySelectorAll<HTMLElement>('div')).find((e) => e.textContent === 'Zachované styly');
      return element
        ? {
            paddingLeft: element.style.paddingLeft,
            textAlign: element.style.textAlign,
            borderLeftStyle: element.style.borderLeftStyle,
            backgroundPositionX: element.style.backgroundPositionX,
          }
        : null;
    });
    expect(kept, 'rozvržení pošty (padding-left, text-align, border-left, background-position) zůstalo').toEqual({
      paddingLeft: '12px',
      textAlign: 'center',
      borderLeftStyle: 'solid',
      backgroundPositionX: 'left',
    });

    const html = await showHtml(page);
    await expect(html).toHaveValue(/<b style="color: rgb\(185, 28, 28\);">Gmail podpis<\/b>/);
    await expect(html).toHaveValue(/<a href="https:\/\/example\.com\/">odkaz<\/a>/);
    await expect(html).toHaveValue(/<span style="color: rgb\(30, 58, 95\);">Pokrývá stránku<\/span>/);
    await expect(html, 'text prvku, který měl jen polohu, zůstane').toHaveValue(/Jen poloha/);
    const value = await html.inputValue();
    for (const forbidden of [
      '<script', 'alert(', 'onclick', 'onmouseover', 'onerror', 'onload', 'javascript:', 'data:text', 'StartFragment', '<style', 'gmail_default', '<svg', '<form', '<input',
    ]) {
      expect(value, `vložený HTML nesmí obsahovat ${forbidden}`).not.toContain(forbidden);
    }

    problems.assertClean();
  });

  test('HTML, které se do plochy dostane z uložení nebo ze záložky HTML, se čistí, a náhled ho nese vyčištěné', async ({ page, problems, request }) => {
    allowSandboxFrameNotice(problems);
    await servePixelAsX(page);
    const org = await api.registerOrganizer(request);
    await useSession(page, org);
    await openMailSettings(page);
    const url = page.url();
    const title = await page.title();

    // setHtml je cesta, kterou jde do plochy uložený podpis i text ze záložky HTML. Volá se na skutečné ploše, takže co by z konceptu
    // zůstalo (styl skrývající stránku, rám, přesměrování, ovladač), by se projevilo hned.
    const payloads: Array<{ name: string; html: string; gone: string[] }> = [
      { name: 'styl, který skryje stránku', html: '<style>body{display:none}</style><p>Text</p>', gone: ['<style', 'display'] },
      { name: 'rám s data: adresou', html: '<iframe src="data:text/html,<script>alert(1)</script>"></iframe><p>Text</p>', gone: ['<iframe', 'data:', 'alert('] },
      { name: 'meta refresh', html: '<meta http-equiv="refresh" content="0;url=https://evil.example/"><p>Text</p>', gone: ['<meta', 'refresh', 'evil.example'] },
      { name: 'obrázek s ovladačem chyby', html: '<img src="x" onerror="document.title=\'hacked\'"><p>Text</p>', gone: ['onerror', 'hacked'] },
      { name: 'odkaz se zastřeným schématem', html: '<a href=" jav&#x09;ascript:alert(1)">Text</a>', gone: ['javascript', 'jav', 'alert('] },
      { name: 'prvek přes celou stránku', html: '<div style="position:fixed;inset:0">Text</div>', gone: ['position', 'inset'] },
      { name: 'skript a formulář', html: '<script>alert(1)</script><form action="https://evil.example/"><input name="q"></form><p>Text</p>', gone: ['<script', '<form', '<input', 'evil.example'] },
    ];
    for (const { name, html, gone } of payloads) {
      const result = await page.evaluate(
        async (markup) => {
          const path = '/js/rich-text.js';
          const module = (await import(path)) as RichTextModule;
          const element = document.querySelector('[data-rte-surface]') as HTMLElement;
          module.setHtml(element, markup);
          return {
            inner: element.innerHTML,
            properties: Array.from(element.querySelectorAll('[style]')).flatMap((e) => Array.from((e as HTMLElement).style)),
            bodyDisplay: getComputedStyle(document.body).display,
            title: document.title,
          };
        },
        html,
      );
      for (const part of gone) {
        expect(result.inner, `${name}: v ploše nesmí zůstat ${part}`).not.toContain(part);
      }
      expectNoPositioning(result.properties, name);
      expect(result.bodyDisplay, `${name}: stránka je vidět`).not.toBe('none');
      expect(result.title, `${name}: ovladač se nespustil`).toBe(title);
      expect(page.url(), `${name}: stránka se nepřesměrovala`).toBe(url);
      await expect(page.locator('body')).toBeVisible();
    }

    // Rozvržení pošty zůstává (padding-left, text-align, float, background-position, border-top-left-radius, list-style-position).
    const kept = await page.evaluate(async () => {
      const path = '/js/rich-text.js';
      const module = (await import(path)) as RichTextModule;
      const element = document.querySelector('[data-rte-surface]') as HTMLElement;
      module.setHtml(
        element,
        '<div style="padding-left: 12px; text-align: left; float: left; background-position: left top; border-top-left-radius: 4px; list-style-position: inside;">Zachovat</div>',
      );
      return Array.from((element.querySelector('div') as HTMLElement).style);
    });
    expect(kept, 'rozvržení pošty zůstalo').toEqual(
      expect.arrayContaining(['padding-left', 'text-align', 'float', 'background-position-x', 'border-top-left-radius', 'list-style-position']),
    );

    // Náhled ukazuje koncept, jak ho vykreslil server: bez skriptu a ovladačů, i když je koncept z textu HTML plný nebezpečí.
    const html = await showHtml(page);
    await html.fill(
      '<p>Koncept s nebezpečím</p><script>alert(1)</script><img src="x" onerror="alert(2)"><a href="javascript:alert(3)" onclick="alert(4)">odkaz</a><svg onload="alert(5)"></svg>',
    );
    await expect(page.locator('[data-signature-preview]')).toHaveAttribute('srcdoc', /Koncept s nebezpečím/);
    const srcdoc = (await page.locator('[data-signature-preview]').getAttribute('srcdoc')) ?? '';
    expect(srcdoc, 'náhled nenese skript').not.toMatch(/<script/i);
    expect(srcdoc, 'náhled nenese ovladač události').not.toMatch(/[\s"'/]on[a-z]+\s*=/i);
    expect(srcdoc, 'náhled nenese javascript:').not.toMatch(/javascript:/i);
    expect(srcdoc, 'náhled nenese svg').not.toMatch(/<svg/i);

    problems.assertClean();
  });

  test('nástroje a pole odkazu se ovládají klávesnicí', async ({ page, problems, request }) => {
    allowSandboxFrameNotice(problems);
    const org = await api.registerOrganizer(request);
    await useSession(page, org);
    await openMailSettings(page);

    await tool(page, 'Tučně').focus();
    await page.keyboard.press('ArrowRight');
    await expect(tool(page, 'Kurzíva')).toBeFocused();
    await page.keyboard.press('End');
    await expect(tool(page, 'Vymazat formátování')).toBeFocused();
    await page.keyboard.press('ArrowRight');
    await expect(tool(page, 'Tučně'), 'na konci se začíná znovu').toBeFocused();
    await expect(card(page).locator('[role="toolbar"] button[tabindex="0"]'), 'v nástrojích je jediná zastávka Tabu').toHaveCount(1);

    await tool(page, 'Odkaz').focus();
    await page.keyboard.press('Enter');
    await expect(card(page).getByLabel('Adresa odkazu')).toBeFocused();
    await page.keyboard.press('Escape');
    await expect(card(page).locator('[data-rte-link-form]')).toHaveCount(0);
    await expect(tool(page, 'Odkaz'), 'po zavření se fokus vrátí na tlačítko').toBeFocused();

    await tool(page, 'Barva textu').focus();
    await page.keyboard.press('Enter');
    await expect(card(page).locator('[data-rte-palette]')).toBeVisible();
    await page.keyboard.press('Tab');
    await page.keyboard.press('Escape');
    await expect(card(page).locator('[data-rte-palette]')).toHaveCount(0);
    await expect(tool(page, 'Barva textu')).toBeFocused();

    // Escape zavře paletu i pole odkazu, i když fokus zůstal na nástroji (Enter je otevře a fokus nechá na něm).
    await page.keyboard.press('Enter');
    await expect(card(page).locator('[data-rte-palette]')).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(card(page).locator('[data-rte-palette]'), 'Escape na nástroji zavře paletu').toHaveCount(0);
    await expect(tool(page, 'Barva textu')).toBeFocused();
    await tool(page, 'Odkaz').click();
    await expect(card(page).getByLabel('Adresa odkazu')).toBeFocused();
    await tool(page, 'Odkaz').focus();
    await page.keyboard.press('Escape');
    await expect(card(page).locator('[data-rte-link-form]'), 'Escape na nástroji zavře pole odkazu').toHaveCount(0);

    // Dělicí čára je prostá <hr> (s hodnotou null z ní byl <hr id="null">).
    await surface(page).click();
    await page.keyboard.press('Control+End');
    await tool(page, 'Dělicí čára').click();
    const html = await showHtml(page);
    await expect(html).toHaveValue(/<hr>/);
    expect(await html.inputValue(), 'čára bez id').not.toContain('id=');
    await showEditor(page);

    // Obnovit výchozí klávesnicí: tlačítko je během načítání vypnuté a fokus z něj padal na stránku.
    const restore = card(page).getByRole('button', { name: 'Obnovit výchozí' });
    await restore.focus();
    const restored = page.waitForResponse((response) => response.url().endsWith('/mail-settings/signature/default'));
    await page.keyboard.press('Enter');
    await page.getByRole('dialog', { name: 'Obnovit výchozí podpis?' }).getByRole('button', { name: 'Obnovit výchozí' }).press('Enter');
    await restored;
    await expect(surface(page).locator('hr'), 'výchozí podpis má jedinou čáru').toHaveCount(1);
    await expect(restore, 'po obnovení je fokus zpět na tlačítku').toBeFocused();

    problems.assertClean();
  });

  test('odkaz: Enter v poli ho vloží na vybraný text bez řádku navíc, Enter na „Zrušit“ nic nevloží', async ({ page, problems, request }) => {
    allowSandboxFrameNotice(problems);
    const org = await api.registerOrganizer(request);
    await useSession(page, org);
    await openMailSettings(page);
    const address = card(page).getByLabel('Adresa odkazu');
    const linkForm = card(page).locator('[data-rte-link-form]');
    const link = surface(page).locator('a');
    const markup = () => surface(page).evaluate((element) => element.innerHTML);
    const lineBreaks = (html: string) => (html.match(/<br>/g) ?? []).length;

    await test.step('vybraný text, Odkaz, adresa, Enter: text je v odkazu a fokus je v ploše', async () => {
      await typeOver(page, 'Orlíci z. s. web');
      const textBefore = await surface(page).textContent();
      const breaksBefore = lineBreaks(await markup());
      await page.keyboard.press('Control+A');
      await tool(page, 'Odkaz').click();
      await expect(address).toBeFocused();
      await address.fill('www.orlici.example');
      await page.keyboard.press('Enter');

      await expect(linkForm).toHaveCount(0);
      await expect(surface(page), 'fokus je po Enteru v ploše').toBeFocused();
      await expect(link, 'jediný odkaz').toHaveCount(1);
      await expect(link, 'odkaz obaluje vybraný text').toHaveText('Orlíci z. s. web');
      await expect(link).toHaveAttribute('href', /^https:\/\/www\.orlici\.example\/?$/);
      expect(await surface(page).textContent(), 'text plochy se nezměnil').toBe(textBefore);
      const html = await markup();
      expect(html, 'Enter nepřidal prázdný řádek').not.toContain('<div><br></div>');
      expect(lineBreaks(html), 'ani zalomení').toBe(breaksBefore);
    });

    await test.step('Enter v poli bez výběru vloží adresu jako odkaz a text před ním zůstane', async () => {
      await typeOver(page, 'Kontakt: ');
      await page.keyboard.press('Control+End');
      await tool(page, 'Odkaz').click();
      await address.fill('www.orlici.example');
      await page.keyboard.press('Enter');

      await expect(linkForm).toHaveCount(0);
      await expect(surface(page)).toBeFocused();
      await expect(link, 'adresa je odkaz').toHaveCount(1);
      await expect(link).toContainText('orlici.example');
      await expect(surface(page), 'text před odkazem zůstal').toContainText('Kontakt:');
      expect(await markup(), 'Enter nepřidal prázdný řádek').not.toContain('<div><br></div>');
    });

    await test.step('Enter na „Zrušit“ pole zavře a nic nevloží', async () => {
      await typeOver(page, 'Druhý text');
      const textBefore = await surface(page).textContent();
      await page.keyboard.press('Control+A');
      await tool(page, 'Odkaz').click();
      await address.fill('www.orlici.example');
      await card(page).getByRole('button', { name: 'Zrušit' }).focus();
      await page.keyboard.press('Enter');

      await expect(linkForm).toHaveCount(0);
      await expect(link, 'Zrušit nic nevložilo').toHaveCount(0);
      expect(await surface(page).textContent(), 'text plochy se nezměnil').toBe(textBefore);
      await expect(tool(page, 'Odkaz'), 'fokus se vrátí na nástroj').toBeFocused();
    });

    problems.assertClean();
  });

  test('klávesnicí: výběr zůstane, když fokus odejde do nástrojů, a tučně i odkaz platí na vybraný text', async ({ page, problems, request }) => {
    allowSandboxFrameNotice(problems);
    const org = await api.registerOrganizer(request);
    await useSession(page, org);
    await openMailSettings(page);

    await typeOver(page, 'Vybraný text');
    await page.keyboard.press('Control+A');
    await page.keyboard.press('Shift+Tab');
    await expect(tool(page, 'Tučně'), 'Shift+Tab z plochy vede na zastávku nástrojů').toBeFocused();
    await page.keyboard.press('Enter');
    await expect(surface(page), 'po příkazu je fokus zpět v ploše').toBeFocused();
    await expect(surface(page).locator('b, strong'), 'tučně platí na celý výběr').toHaveText('Vybraný text');
    await expect(tool(page, 'Tučně')).toHaveAttribute('aria-pressed', 'true');

    await page.keyboard.press('Shift+Tab');
    await expect(tool(page, 'Tučně')).toBeFocused();
    for (let i = 0; i < 3; i++) await page.keyboard.press('ArrowRight');
    await expect(tool(page, 'Odkaz')).toBeFocused();
    await page.keyboard.press('Enter');
    await card(page).getByLabel('Adresa odkazu').fill('www.orlici.example');
    await page.keyboard.press('Enter');

    await expect(surface(page)).toBeFocused();
    await expect(surface(page).locator('a'), 'odkaz obaluje vybraný text').toHaveText('Vybraný text');
    await expect(surface(page).locator('a')).toHaveAttribute('href', /^https:\/\/www\.orlici\.example\/?$/);
    await expect(surface(page).locator('b, strong'), 'tučně zůstalo').toHaveText('Vybraný text');

    problems.assertClean();
  });

  test('příkaz platí na výběr, o kterém plocha ještě nedostala zprávu (selectionchange přijde až po příkazu)', async ({ page, problems, request }) => {
    allowSandboxFrameNotice(problems);
    const org = await api.registerOrganizer(request);
    await useSession(page, org);
    await openMailSettings(page);

    // Na vytíženém stroji dá prohlížeč přednost klávesám a klikům: příkaz proběhne dřív, než doběhne selectionchange po Ctrl+A.
    // Test tu zprávu zadrží do konce příkazu, takže plocha z ní zná jen kurzor za napsaným textem.
    const holdSelectionChange = () =>
      page.evaluate(() => {
        const hold = (event: Event) => event.stopImmediatePropagation();
        (window as unknown as { __holdSelectionChange: typeof hold }).__holdSelectionChange = hold;
        document.addEventListener('selectionchange', hold, true);
      });
    const releaseSelectionChange = () =>
      page.evaluate(() => {
        const hold = (window as unknown as { __holdSelectionChange: (event: Event) => void }).__holdSelectionChange;
        document.removeEventListener('selectionchange', hold, true);
      });

    await test.step('tučně z klávesnice (fokus na nástroji)', async () => {
      await typeOver(page, 'Vybraný text');
      await holdSelectionChange();
      await page.keyboard.press('Control+A');
      await page.keyboard.press('Shift+Tab');
      await expect(tool(page, 'Tučně')).toBeFocused();
      await page.keyboard.press('Enter');
      await expect(surface(page), 'po příkazu je fokus zpět v ploše').toBeFocused();
      await releaseSelectionChange();

      await expect(surface(page).locator('b, strong'), 'tučně platí na celý výběr, ne na kurzor').toHaveText('Vybraný text');
      await expect(tool(page, 'Tučně')).toHaveAttribute('aria-pressed', 'true');
    });

    await test.step('kurzíva myší (fokus zůstane v ploše)', async () => {
      await typeOver(page, 'Třetí text');
      await holdSelectionChange();
      await page.keyboard.press('Control+A');
      await tool(page, 'Kurzíva').click();
      await expect(surface(page), 'klik na nástroj fokus z plochy nebere').toBeFocused();
      await releaseSelectionChange();

      await expect(surface(page).locator('i, em'), 'kurzíva platí na celý výběr, ne na kurzor').toHaveText('Třetí text');
    });

    await test.step('odkaz myší (fokus v poli adresy)', async () => {
      await typeOver(page, 'Druhý text');
      await holdSelectionChange();
      await page.keyboard.press('Control+A');
      await tool(page, 'Odkaz').click();
      await card(page).getByLabel('Adresa odkazu').fill('www.orlici.example');
      await page.keyboard.press('Enter');
      await expect(surface(page), 'po vložení je fokus zpět v ploše').toBeFocused();
      await releaseSelectionChange();

      await expect(surface(page).locator('a'), 'odkaz obaluje celý výběr, ne kurzor').toHaveText('Druhý text');
    });

    problems.assertClean();
  });

  test('přetažení HTML do plochy se čistí jako vložení z Gmailu, přesun textu uvnitř plochy zůstane přesunem', async ({ page, problems, request }) => {
    allowSandboxFrameNotice(problems);
    const org = await api.registerOrganizer(request);
    await useSession(page, org);
    await openMailSettings(page);

    await test.step('cizí HTML se po upuštění vyčistí', async () => {
      await typeOver(page, 'Základ podpisu');
      // Zdroj přetažení vyrábí HTML jako web nebo Gmail: s třídami, polohováním a formulářem.
      await page.evaluate(() => {
        const source = document.createElement('div');
        source.id = 'dnd-source';
        source.draggable = true;
        source.textContent = 'Přetáhni mě';
        source.style.cssText = 'position: fixed; right: 16px; bottom: 16px; z-index: 100; padding: 8px; background: #fde68a; color: #1f2937';
        source.addEventListener('dragstart', (event) => {
          event.dataTransfer!.setData(
            'text/html',
            '<div class="fixed inset-0" style="position: fixed; top: 0px; inset: 0px; color: rgb(185, 28, 28);">Upuštěný text' +
              '<form action="https://evil.example/"><input name="q" value="v"></form></div>',
          );
          event.dataTransfer!.setData('text/plain', 'Upuštěný text');
          event.dataTransfer!.effectAllowed = 'copy';
        });
        document.body.append(source);
      });

      await page.locator('#dnd-source').dragTo(surface(page));

      await expect(surface(page), 'upuštěný text je v ploše').toContainText('Upuštěný text');
      const html = await surface(page).evaluate((element) => element.innerHTML);
      for (const forbidden of ['fixed', 'inset', '<form', '<input', 'evil.example']) {
        expect(html, `upuštěný HTML nesmí obsahovat ${forbidden}`).not.toContain(forbidden);
      }
      expectNoPositioning(await surfaceStyleProperties(surface(page)), 'po přetažení');
      expect(html, 'barva z upuštěného HTML zůstala').toMatch(/color: rgb\(185, 28, 28\)/);
    });

    await test.step('text přetažený uvnitř plochy se přesune, ne zkopíruje ani neztratí', async () => {
      await typeOver(page, 'Alfa Beta Gama');
      await page.keyboard.press('Control+Home');
      for (let i = 0; i < 4; i++) await page.keyboard.press('Shift+ArrowRight');
      const from = await surface(page).evaluate(() => {
        const rect = getSelection()!.getRangeAt(0).getBoundingClientRect();
        return { x: rect.x + rect.width / 2, y: rect.y + rect.height / 2 };
      });
      const box = (await surface(page).boundingBox())!;
      await page.mouse.move(from.x, from.y);
      await page.mouse.down();
      await page.mouse.move(from.x + 8, from.y, { steps: 4 });
      await page.mouse.move(box.x + box.width - 12, from.y, { steps: 12 });
      await page.mouse.up();

      const text = (await surface(page).innerText()).replace(/\s+/g, ' ').trim();
      expect(text.match(/Alfa/g) ?? [], 'Alfa je v ploše jednou').toHaveLength(1);
      expect(text, 'ostatní text zůstal').toContain('Beta');
      expect(text.indexOf('Alfa'), 'Alfa se přesunula za Gama').toBeGreaterThan(text.indexOf('Gama'));
    });

    problems.assertClean();
  });

  test('logo organizace se vloží do podpisu, načte se v editoru, náhledu i e-mailu', async ({ page, problems, request }) => {
    test.setTimeout(scaled(180_000));
    allowSandboxFrameNotice(problems);
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    await api.call(request, 'POST', `/api/organizers/${org.organizerId}/logo`, {
      session: org,
      multipart: { file: { name: 'logo.jpg', mimeType: 'image/jpeg', buffer: api.exifJpeg() } },
    });

    await useSession(page, org);
    await openMailSettings(page);

    await card(page).getByRole('button', { name: 'Vložit logo' }).click();
    const logoUrl = `${E2E.apiUrl}/api/organizers/${org.organizerId}/logo`;
    await expect(surface(page).locator('img')).toHaveAttribute('src', logoUrl);
    await expect.poll(() => surface(page).locator('img').evaluate((img: HTMLImageElement) => img.naturalWidth), { message: 'logo se v editoru načetlo' }).toBeGreaterThan(0);
    await expect(preview(page).locator('img')).toHaveAttribute('src', logoUrl);
    await expect.poll(() => preview(page).locator('img').evaluate((img: HTMLImageElement) => img.naturalWidth), { message: 'logo se v náhledu načetlo' }).toBeGreaterThan(0);

    await save(page);
    const application = await api.seedSubmittedApplication(request, camp);
    const mail = await waitForMail(request, application.parent.email, 'Přihláška přijata ke zpracování');
    expect(mail.HTML, 'logo je v e-mailu adresou API').toContain(`<img src="${logoUrl}"`);

    problems.assertClean();
  });
});
