import { ROUTES, resolveRoute } from '../../routes';
import { test } from '../../support/fixtures';
import { allowSandboxFrameNotice } from '../../support/sandboxFrame';
import { checkScreen, checkScreenFromDeepLink } from '../../support/screenChecks';

// Matice obrazovek v projektu mobile-dark (D-148): tytéž routy a tytéž kontroly jako specs/screens.spec.ts
// (čistá konzole a síť, WCAG 2.1 AA, bez vodorovného přetečení, nadpis h1, screenshot), ale s jedním startem aplikace na workera a roli:
// první obrazovka role se otevře startem z hlubokého odkazu, další přechodem uvnitř SPA (support/screenHost.ts). Start každé routy z hlubokého
// odkazu zkouší desktop-light v specs/screens.spec.ts. Názvy testů jsou stejné jako tam (jiný soubor, stejná matice).
// Obrazovky, které potřebují vlastní seed nebo start (ai-consent-screens, ai-assistant-screens), zůstávají na startu z hlubokého odkazu.

// Obrazovky, jejichž obsah závisí na stavu Fluxoru z předchozích obrazovek, zůstávají na startu z hlubokého odkazu (D-148). Párový pokus (tatáž
// role a svět: obrazovka přechodem uvnitř SPA a hned potom týž odkaz startem v novém kontextu; jeden worker, čtyři workery, obě pořadí) našel
// jediný rozdíl: drobečková navigace podstránek tábora ukazuje po startu z odkazu „Detail tábora“, po přechodu z jiné stránky téhož tábora jeho
// jméno (ze `CampDetailState`). Takový test by viděl jiný obsah podle toho, kterou obrazovku worker otevřel před ní (B-488).
const DEEP_LINK_ONLY = new Set<string>([
  '/organizer/camps/{CampId:guid}/edit',
  '/organizer/camps/{CampId:guid}/custom-fields',
  '/organizer/camps/{CampId:guid}/email-templates',
  '/organizer/camps/{CampId:guid}/invoices',
  '/organizer/camps/{CampId:guid}/participants/{ApplicationId:guid}',
]);

for (const route of ROUTES) {
  const title = `obrazovka ${route.template} – ${route.title} [${route.role}]`;
  if (DEEP_LINK_ONLY.has(route.template)) {
    test(title, async ({ page, world, problems }, testInfo) => {
      await checkScreenFromDeepLink(page, world, problems, route, testInfo);
    });
    continue;
  }
  test(title, async ({ screenHost, world }, testInfo) => {
    const target = resolveRoute(route, world.params);
    const { page, problems } = await screenHost.visit(route, target, (watcher) => {
      // Nastavení pošty vykresluje náhled podpisu v rámu se sandboxem (viz support/sandboxFrame.ts).
      if (route.template === '/organizer/mail-settings') allowSandboxFrameNotice(watcher);
    });
    let threw = true;
    try {
      await checkScreen(page, route, target, testInfo, problems);
      threw = false;
    } finally {
      // Kontext je na worker, ne na test, takže Playwright k pádu nepřipojí stopu ani snímek: snímek obrazovky se přiloží tady
      // (i při neúspěšné měkké kontrole, která test neukončí výjimkou).
      if (threw || testInfo.errors.length > 0) {
        await testInfo.attach('obrazovka', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' });
      }
    }
  });
}
