// Inventář všech rout frontendu (src/Tabormat.Frontend/**/*.razor, direktivy @page).
// specs/routes-coverage.spec.ts selže, když tu některá routa chybí nebo přebývá — každá obrazovka tak má
// povinně e2e pokrytí (specs/screens.spec.ts projde všechny routy ve všech viewportech a tématech).

export type Role = 'anonymous' | 'organizer' | 'parent';

/** Klíče parametrů, které dodá seed (support/world.ts). */
export type ParamKey = 'CampId' | 'ApplicationId' | 'OrganizerId' | 'EmailId';

export interface RouteSpec {
  /** Šablona přesně jako v @page (včetně constraintů, např. {CampId:guid}). */
  template: string;
  role: Role;
  /** Krátký popis obrazovky (do názvu testu a reportu). */
  title: string;
  /** Query string nebo fragment přidaný při návštěvě (např. `#token=…` pro reset hesla). */
  query?: string;
  /** Stará adresa přejmenované stránky: obrazovka skončí na této routě (s query, bez nové položky historie). */
  redirectsTo?: string;
  /**
   * Stránka patří každému přihlášenému uživateli bez ohledu na roli (`[Authorize]` bez rolí): `role` je jen to, jak se matice
   * obrazovek přihlásí. Přístupová spec ji nezkouší z cizí role („Přístup odepřen“ tu nevzniká).
   */
  anyRole?: boolean;
}

export const ROUTES: RouteSpec[] = [
  // Veřejné
  { template: '/', role: 'anonymous', title: 'Úvod' },
  { template: '/auth/login', role: 'anonymous', title: 'Přihlášení' },
  { template: '/auth/register', role: 'anonymous', title: 'Registrace' },
  { template: '/auth/forgot-password', role: 'anonymous', title: 'Zapomenuté heslo' },
  // Návrat od Googlu: bez lístku a vazby záložky stránka řekne, že přihlášení tu dokončit nejde; celé přihlášení projde flows/google-sign-in.
  { template: '/auth/google', role: 'anonymous', title: 'Přihlášení přes Google' },
  // Token odkazu na reset hesla nese fragment (#), který prohlížeč serveru neposílá (B-155).
  { template: '/auth/reset-password', role: 'anonymous', title: 'Nové heslo', query: '#token=e2e-invalid-token' },
  { template: '/auth/accept-invitation', role: 'anonymous', title: 'Pozvánka do týmu', query: '#token=e2e-invalid-token' },
  // Odkaz z e-mailu s kódem registrace (D-059): e-mail a kód nese fragment (#), bez něj stránka řekne, že je odkaz neúplný;
  // ověření odkazem projde flows/email-verification.
  { template: '/auth/verify-email', role: 'anonymous', title: 'Ověření e-mailu' },
  // První nastavení instance (průvodce): e2e stack má `AllowMultipleOrganizers`, takže je otevřené a obrazovka ukazuje první krok;
  // celý průvodce projde flows/setup.
  { template: '/setup', role: 'anonymous', title: 'První nastavení instance' },
  // Vlastní pořadatel veřejné ukázky: mimo demo jen hláška bez volání API; průvodce projde specs/demo.
  { template: '/ukazka/novy-poradatel', role: 'anonymous', title: 'Vlastní pořadatel (ukázka; mimo demo hláška)' },
  { template: '/zasady-ochrany-osobnich-udaju', role: 'anonymous', title: 'Zásady ochrany osobních údajů' },
  // O aplikaci: verze, licence a podpora pro každého; sekci Aktualizace pořadatele a správce projde flows/about.
  { template: '/o-aplikaci', role: 'anonymous', title: 'O aplikaci' },
  { template: '/not-found', role: 'anonymous', title: 'Stránka nenalezena' },
  // Vývojářská stránka: mimo prostředí Development (e2e, demo, produkce) vykreslí 404 (viz access-control.spec.ts).
  { template: '/design-tokens', role: 'anonymous', title: 'Design tokeny (mimo Development 404)' },

  // Pořadatel
  { template: '/auth/change-password', role: 'organizer', title: 'Změna hesla' },
  // Souhlas s připojením AI aplikace (D-108): bez žádosti v záložce řekne, že není co schvalovat; skutečnou žádost (varianty
  // ověřená / neověřená / jméno výrobce, čtení / zápis, vypršela) zkouší specs/ai-consent-screens.spec.ts a flows/ai-connection.
  { template: '/pripojeni-ai', role: 'organizer', title: 'Připojení AI aplikace (souhlas)', anyRole: true },
  // Záložka AI asistent (D-108, D-119): v menu rodiče i pořadatele; návod, připojené aplikace, ukázkové pokyny podle role
  // (flows/ai-assistant zkouší obě role).
  { template: '/ai-asistent', role: 'organizer', title: 'AI asistent', anyRole: true },
  // Nastavení AI asistenta instance: hlavní vypínač, automatické použití návrhů a nástroje; jen pořadatel (flows/ai-settings).
  { template: '/ai-asistent/nastroje', role: 'organizer', title: 'AI asistent – nástroje a nastavení' },
  // Odeslaná pošta veřejné ukázky: mimo demo (e2e stack, produkce) jen hláška bez volání API; seznam, detail
  // a kdo co vidí zkouší bUnit a integrační DemoMailTests.
  { template: '/ukazka/posta', role: 'organizer', title: 'Odeslaná pošta (ukázka; mimo demo hláška)', anyRole: true },
  { template: '/organizer/dashboard', role: 'organizer', title: 'Přehled pořadatele' },
  { template: '/organizer/camps', role: 'organizer', title: 'Seznam táborů' },
  { template: '/organizer/camps/create', role: 'organizer', title: 'Nový tábor' },
  { template: '/organizer/camps/{CampId:guid}', role: 'organizer', title: 'Detail tábora' },
  { template: '/organizer/camps/{CampId:guid}/edit', role: 'organizer', title: 'Úprava tábora' },
  { template: '/organizer/camps/{CampId:guid}/custom-fields', role: 'organizer', title: 'Vlastní pole' },
  { template: '/organizer/camps/{CampId:guid}/email-templates', role: 'organizer', title: 'E-mailové šablony' },
  { template: '/organizer/camps/{CampId:guid}/invoices', role: 'organizer', title: 'Faktury' },
  { template: '/organizer/camps/{CampId:guid}/participants/{ApplicationId:guid}', role: 'organizer', title: 'Detail přihlášky' },
  // Přehledy napříč tábory (B-032): přihlášky (menu), dokumenty ke kontrole, žádosti o opravu (D-144) a neuhrazené faktury (dlaždice přehledu).
  { template: '/organizer/applications', role: 'organizer', title: 'Přihlášky napříč tábory' },
  { template: '/organizer/documents', role: 'organizer', title: 'Dokumenty ke kontrole' },
  { template: '/organizer/messages', role: 'organizer', title: 'Zprávy' },
  { template: '/organizer/change-requests', role: 'organizer', title: 'Žádosti o opravu' },
  { template: '/organizer/invoices', role: 'organizer', title: 'Neuhrazené faktury' },
  { template: '/organizer/profile', role: 'organizer', title: 'Profil pořadatele' },
  { template: '/organizer/team', role: 'organizer', title: 'Tým' },
  { template: '/organizer/inbox', role: 'organizer', title: 'Pošta' },
  { template: '/organizer/inbox/{EmailId:guid}', role: 'organizer', title: 'Detail zprávy' },
  { template: '/organizer/mail-settings', role: 'organizer', title: 'Nastavení pošty' },
  // Zálohy instance: stažení celé instance vlastníkem; celý tok projde flows/backups.
  { template: '/organizer/backups', role: 'organizer', title: 'Zálohy' },
  // Klíče REST API: založení, volání klíčem a odvolání projde flows/api-keys.
  { template: '/organizer/api', role: 'organizer', title: 'REST API' },
  // Přihlášení rodičů přes Google: Client ID a secret projektu Google organizace; uložení a vypnutí projde flows/google-sign-in-settings.
  { template: '/organizer/sign-in', role: 'organizer', title: 'Přihlášení rodičů' },
  { template: '/organizer/privacy-policy', role: 'organizer', title: 'Zásady pořadatele' },

  // Rodič
  { template: '/parent/camps', role: 'parent', title: 'Katalog táborů' },
  { template: '/parent/camps/{CampId:guid}', role: 'parent', title: 'Detail tábora (rodič)' },
  { template: '/parent/camps/{CampId:guid}/apply', role: 'parent', title: 'Přihláška – průvodce' },
  { template: '/parent/applications', role: 'parent', title: 'Moje přihlášky' },
  { template: '/parent/applications/{ApplicationId:guid}', role: 'parent', title: 'Detail přihlášky (rodič)' },
  { template: '/parent/children', role: 'parent', title: 'Moje děti' },
];

/** Dosadí parametry do šablony routy ({CampId:guid} → hodnota). */
export function resolveRoute(route: RouteSpec, params: Record<ParamKey, string>): string {
  const path = route.template.replace(/\{(\w+)(?::\w+)?\}/g, (_, key: ParamKey) => {
    const value = params[key];
    if (!value) throw new Error(`Chybí parametr ${key} pro ${route.template}`);
    return value;
  });
  return path + (route.query ?? '');
}
