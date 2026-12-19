// Cíle e2e. Výchozí = lokální docker stack (deploy/e2e/compose.yml).
// E2E_TARGET=demo přepne na veřejné demo demo.tabormat.cz — tam běží jen read-only smoke (specs/demo-smoke.spec.ts), který nic nezakládá,
// nemění ani se nepřihlašuje. Demo je jedna aplikace na jednom originu jako lokální stack; data jsou smyšlená (@tabormat.test) a každou noc
// se znovu seedují. `npm run test:demo` nastaví cíl samo (npm předává jméno skriptu v npm_lifecycle_event), takže funguje i v cmd.exe.
const target = process.env.E2E_TARGET ?? (process.env.npm_lifecycle_event === 'test:demo' ? 'demo' : 'local');

const targets = {
  local: {
    // Jedna aplikace, jeden origin: API servíruje i frontend (deploy/e2e/compose.yml, služba tabormat), takže apiUrl je baseUrl.
    baseUrl: 'http://localhost:15081',
    apiUrl: 'http://localhost:15081',
    // Veřejné demo (Demo__Enabled, služba tabormat-demo): druhá instance téže aplikace s vlastní databází, frontend i API na jednom originu.
    demoUrl: 'http://localhost:15082',
    mailpitUrl: 'http://localhost:18025',
    // Postgres e2e stacku (publikovaný jen na 127.0.0.1, data v tmpfs) — viz support/db.ts.
    dbUrl: 'postgres://tabormat:tabormat-e2e@127.0.0.1:15432/tabormat',
    // Falešný Google stacku (služba fake-google, deploy/e2e/fake-google/server.mjs): stránka výběru účtu, kam aplikace pošle prohlížeč.
    fakeGoogleUrl: 'http://localhost:18090',
  },
  demo: {
    baseUrl: 'https://demo.tabormat.cz',
    apiUrl: 'https://demo.tabormat.cz',
    demoUrl: 'https://demo.tabormat.cz',
    mailpitUrl: '',
    dbUrl: '',
    fakeGoogleUrl: '',
  },
} as const;

if (!(target in targets)) throw new Error(`Neznámý E2E_TARGET „${target}“ (povolené: ${Object.keys(targets).join(', ')}).`);
const selected = targets[target as keyof typeof targets];

export const E2E = {
  target,
  isLocal: target === 'local',
  baseUrl: process.env.E2E_BASE_URL ?? selected.baseUrl,
  // Aplikace, na kterou míří odkazy z API (e-maily). Liší se od baseUrl jen u náhledu
  // z worktree (bash tools/ux-preview.sh <port>): ten sdílí API stacku, které dál odkazuje na aplikaci stacku.
  appUrl: process.env.E2E_APP_URL ?? process.env.E2E_BASE_URL ?? selected.baseUrl,
  apiUrl: process.env.E2E_API_URL ?? selected.apiUrl,
  /** Veřejné demo (projekt `demo`, specs/demo): jiný origin a jiná databáze než baseUrl, vlastní ukázkové účty (DemoAccounts). */
  demoUrl: process.env.E2E_DEMO_URL ?? selected.demoUrl,
  mailpitUrl: process.env.E2E_MAILPIT_URL ?? selected.mailpitUrl,
  dbUrl: process.env.E2E_DB_URL ?? selected.dbUrl,
  fakeGoogleUrl: selected.fakeGoogleUrl,
  password: 'E2e-Heslo-123!',
  // Podpisový klíč JWT e2e stacku (JwtSettings__SecretKey v deploy/e2e/compose.yml) — jen pro vyrobení opravdu
  // prošlého access tokenu (support/auth.ts). Mimo lokální stack se nepoužívá.
  jwtSecret: process.env.E2E_JWT_SECRET ?? 'e2e-only-jwt-secret-key-not-used-anywhere-else-0123456789',
  // Setup token prvního nastavení (Setup__Token v deploy/e2e/compose.yml): chrání `/setup`, flows/setup ho zadává v prvním kroku průvodce.
  setupToken: process.env.E2E_SETUP_TOKEN ?? 'e2e-setup-token-0123456789abcdef',
};

/** Unikátní e-mail pro testovací účet; prefix e2e- je povinný (podle něj se poznají data testů). */
export function uniqueEmail(role: string): string {
  const suffix = `${Date.now().toString(36)}${Math.floor(Math.random() * 1e6).toString(36)}`;
  return `e2e-${role}-${suffix}@tabormat.test`;
}
