#!/usr/bin/env node
// Výběr testů podle změn (gate.sh changed): z diffu vůči poslednímu zelenému běhu vybere integrační třídy, e2e specy, drifty a strážce.
// Unit a bUnit se v `changed` pouštějí vždy celé (s paralelizací jsou levné), výběr se týká integračních a e2e testů.
//
//   node tools/changed-tests.mjs [--base <ref>] [--it <filtr NUnit>] [--e2e "<argumenty playwright test>"] [--json | --shell]
//   node tools/changed-tests.mjs --files <soubor>… [--json | --shell]      # bez gitu: seznam změněných souborů zadáš sám (testy)
//   node tools/changed-tests.mjs --script-tests                            # všechny testy skriptů serveru (gate.sh full)
// Výstup: čitelný výpis důvodů (výchozí; s --shell na stderr), --json = JSON, --shell = `export CT_…=…` řádky pro eval v bashi.
//
// Báze (diff = `git diff --name-only <báze>` pracovního stromu + nesledované soubory): --base; jinak SHA z nejnovější značky zeleného běhu
// `changed-*` / `full-*` (adresář tabormat-gate v git common dir, zapisuje gate.sh), pokud je předkem HEAD; jinak
// origin/main; bez báze se bere všechno.
//
// Zásady: shoda podle jmen (tokeny ze jména souboru ↔ jména IT tříd a e2e specu) je odhad, proto je výběr „fail-closed“: backendový soubor bez
// jediné shody → všechny integrační testy, frontendový soubor bez shody → celá matice obrazovek (specs/screens.spec.ts v desktop-light).
// Strážci (autorizační matice, MCP matice, migrace, routes-coverage, drifty EF a OpenAPI) běží vždy, když se sáhne na to, co hlídají.
// Testy skriptů bez Dockeru (SCRIPT_TESTS, hlásí se samy hlavičkou) běží, když se změní skript, který pokrývají, nebo test sám.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const IT_DIR = 'tests/Tabormat.Api.IntegrationTests';
const E2E_DIR = 'tests/e2e';
const BACKEND = ['Api', 'Application', 'Domain', 'Infrastructure', 'ServiceDefaults'].map((p) => `src/Tabormat.${p}/`);
const MIN_TOKEN = 4;
const LISTED = 12; // nejvýš tolik položek se důvodů vypíše (zbytek je v JSON)

// Slova bez významu pro shodu (přípony tříd, obecné pojmy); „tabormat“ je v každém jmenném prostoru.
const STOP = new Set(
  'service services controller controllers repository repositories configuration config tests test dto dtos page pages tab tabs tabormat extensions extension options base helper helpers interface model models request response async impl razor spec generated index list detail view component components validator handler factory provider'.split(' '),
);

const git = (...args) => spawnSync('git', args, { cwd: ROOT, encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
const gitOut = (...args) => {
  const r = git(...args);
  return r.status === 0 ? r.stdout.trim() : null;
};
const posix = (p) => p.replaceAll('\\', '/');

/** Jmenné tokeny souboru: bez přípon (vše za první tečkou), rozdělené na slova (PascalCase, kebab, podtržítka), malými písmeny, bez stop slov a čísel. */
function tokensOf(file) {
  const base = posix(file).split('/').pop().split('.')[0];
  const words = base.split(/[-_\s]+/).flatMap((w) => w.split(/(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])/));
  const tokens = new Set();
  for (const w of words.map((x) => x.toLowerCase())) {
    if (w.length < MIN_TOKEN || /^\d+$/.test(w) || STOP.has(w)) continue;
    tokens.add(w);
    if (w.length > MIN_TOKEN && w.endsWith('s')) tokens.add(w.slice(0, -1)); // camps → camp
  }
  return [...tokens];
}

function walk(dir, accept) {
  const out = [];
  const full = path.join(ROOT, dir);
  if (!fs.existsSync(full)) return out;
  for (const entry of fs.readdirSync(full, { withFileTypes: true })) {
    if (['bin', 'obj', 'node_modules', 'test-results', 'playwright-report'].includes(entry.name)) continue;
    const rel = `${dir}/${entry.name}`;
    if (entry.isDirectory()) out.push(...walk(rel, accept));
    else if (accept(rel)) out.push(rel);
  }
  return out;
}

const read = (rel) => {
  const full = path.join(ROOT, rel);
  return fs.existsSync(full) ? fs.readFileSync(full, 'utf8') : null;
};

/** Integrační třídy `*Tests` (plně kvalifikovaná jména) po souborech. */
function integrationClasses() {
  const byFile = new Map();
  for (const file of walk(IT_DIR, (f) => f.endsWith('.cs'))) {
    const text = read(file);
    const ns = /^\s*namespace\s+([\w.]+)/m.exec(text)?.[1];
    const names = [...text.matchAll(/^\s*(?:(?:public|internal|sealed|static|abstract|partial)\s+)*class\s+(\w+Tests)\b/gm)].map((m) => (ns ? `${ns}.${m[1]}` : m[1]));
    byFile.set(file, names);
  }
  return byFile;
}

const e2eSpecs = () => walk(`${E2E_DIR}/specs`, (f) => f.endsWith('.spec.ts')).map((f) => f.slice(E2E_DIR.length + 1));
// Specy projektu demo (DEMO v tests/e2e/playwright.config.ts): veřejné demo, druhá instance stacku; desktop-light je vynechává.
const demoSpec = /^specs\/demo\//;

/** Soubory e2e importující (i nepřímo) daný soubor: jen relativní importy uvnitř tests/e2e. */
function importersOf(target) {
  const files = walk(E2E_DIR, (f) => f.endsWith('.ts'));
  const imports = new Map();
  for (const file of files) {
    const dir = path.posix.dirname(file);
    const resolved = [];
    for (const m of (read(file) ?? '').matchAll(/(?:from|import)\s*\(?\s*['"](\.[^'"]+)['"]/g)) {
      const base = path.posix.normalize(`${dir}/${m[1]}`);
      resolved.push(...[`${base}.ts`, `${base}/index.ts`, base].filter((c) => files.includes(c)));
    }
    imports.set(file, resolved);
  }
  const result = new Set();
  const visit = (file) => {
    for (const [importer, deps] of imports) {
      if (deps.includes(file) && !result.has(importer)) {
        result.add(importer);
        visit(importer);
      }
    }
  };
  visit(target);
  return [...result];
}

const regexEscape = (s) => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

/** Posledních zelených SHA ze značek bránu `changed-*` a `full-*`, která jsou předky HEAD. */
function baseFromMarkers() {
  const common = gitOut('rev-parse', '--path-format=absolute', '--git-common-dir');
  if (!common) return null;
  const dir = path.join(common, 'tabormat-gate');
  if (!fs.existsSync(dir)) return null;
  let best = null;
  for (const name of fs.readdirSync(dir).filter((n) => /^(changed|full)-/.test(n))) {
    const text = fs.readFileSync(path.join(dir, name), 'utf8');
    const sha = /sha=(\S+)/.exec(text)?.[1];
    const time = /time=(\S+)/.exec(text)?.[1] ?? '';
    if (!sha || git('merge-base', '--is-ancestor', sha, 'HEAD').status !== 0) continue;
    if (!best || time > best.time) best = { sha, time, name };
  }
  return best ? { ref: best.sha, why: `poslední zelený běh (${best.name}, ${best.time})` } : null;
}

function resolveBase(explicit) {
  if (explicit) return { ref: explicit, why: '--base' };
  const marker = baseFromMarkers();
  if (marker) return marker;
  const ref = 'origin/main';
  return gitOut('rev-parse', '--verify', '--quiet', ref) ? { ref, why: `žádný zelený běh na této větvi, báze ${ref}` } : null;
}

function changedFiles(base) {
  const lines = (r) => (r.status === 0 ? r.stdout.split(/\r?\n/).filter(Boolean) : []);
  const tracked = lines(git('diff', '--name-only', '--no-renames', base));
  const untracked = lines(git('ls-files', '--others', '--exclude-standard'));
  return [...new Set([...tracked, ...untracked].map(posix))].sort();
}

// Testy skriptů bez Dockeru (bash s podvrženými nástroji, sekundy) se hlásí samy řádkem v souboru test-*.sh: `# changed-tests: <soubor>…`
// (cesty od kořene repa, které pokrývá; test sám se rozumí), `# changed-tests linux: …`, když běží jen na Linuxu (jinde zůstane poznámka).
// gate.sh changed pustí ty, jejichž soubor se změnil, full všechny. Ostatní tools/test-*.sh (Docker, minuty) jsou mimo bránu.
function scriptTests() {
  const r = git('ls-files', '--cached', '--others', '--exclude-standard', '--', '*test-*.sh');
  if (r.status !== 0) return [];
  const tests = [];
  for (const test of r.stdout.split(/\r?\n/).map(posix).filter((f) => /(^|\/)test-[^/]*\.sh$/.test(f))) {
    const m = /^# changed-tests( linux)?: (.+)$/m.exec(read(test) ?? '');
    if (m) tests.push({ test, covers: [test, ...m[2].trim().split(/\s+/)], runs: !m[1] || process.platform === 'linux' });
  }
  return tests;
}
const SCRIPT_TESTS = scriptTests();

const IGNORED = [/^docs\//, /\.md$/i, /^web\//, /^\.github\//, /^\.claude\//, /^Dockerfile\./, /^\.(gitignore|gitattributes|editorconfig)$/, /^LICENSE/i, /^src\/Tabormat\.AppHost\//];
const BUILD_WIDE = [/^Tabormat\.slnx$/, /^Directory\.[\w.]+\.(props|targets)$/, /^global\.json$/, /^dotnet-tools\.json$/, /\.(csproj|props|targets)$/];

function select({ files, base = null, it = null, e2e = null }) {
  const itByFile = integrationClasses();
  const itClasses = [...itByFile.values()].flat();
  const specs = e2eSpecs();

  const itSelected = new Map(); // třída → důvody
  const specSelected = new Map(); // spec → důvody
  const scriptSelected = new Map(); // test skriptu → důvody
  const routes = new Map(); // šablona routy → důvody
  const notes = [];
  const flags = { itAll: false, matrix: false, e2eAll: false, routesCoverage: false, ef: false, openapi: false };
  const why = (map, key, reason) => map.set(key, [...(map.get(key) ?? []), reason]);
  const failClosed = {};
  const addIt = (cls, reason) => why(itSelected, cls, reason);
  const addSpec = (spec, reason) => why(specSelected, spec, reason);
  // Shoda = společný token (celé slovo jména, ne podřetězec: „quest“ z QuestPdf nepatří do „Request“).
  const shared = (tokens, name) => tokensOf(name).filter((t) => tokens.includes(t));
  const byToken = (tokens) => ({
    it: itClasses.filter((c) => shared(tokens, c.split('.').pop()).length > 0),
    specs: specs.filter((s) => shared(tokens, s).length > 0),
  });
  const itNamed = (name) => itClasses.filter((c) => c.endsWith(`.${name}`) || c === name);
  // Flow a journey specy, které na routu chodí: adresa bez parametrů doslova v textu specu, ukončená uvozovkou, `?` nebo `#` (ne delší routa).
  // Matice obrazovek a inventář rout se vybírají zvlášť (--grep, meta).
  const specText = new Map();
  const specsUsingRoute = (route) => {
    if (route.length < 2 || route.includes('{')) return [];
    const re = new RegExp(`${regexEscape(route)}['"\`?#]`);
    return specs.filter((s) => {
      if (/^specs\/(screens|spa\/screens|routes-coverage|demo-smoke)\.spec\.ts$/.test(s)) return false;
      if (!specText.has(s)) specText.set(s, read(`${E2E_DIR}/${s}`) ?? '');
      return re.test(specText.get(s));
    });
  };

  for (const file of files) {
    const tokens = tokensOf(file);
    if (IGNORED.some((re) => re.test(file))) {
      notes.push(`${file}: dokumentace, nasazení, landing nebo AppHost mimo testy, nic nespouští`);
      continue;
    }
    if (BUILD_WIDE.some((re) => re.test(file))) {
      flags.itAll = flags.matrix = flags.ef = flags.openapi = true;
      failClosed[file] = 'sestavení celého řešení → všechny integrační testy, matice obrazovek, drifty';
      continue;
    }
    const scripts = SCRIPT_TESTS.filter((t) => t.covers.includes(file));
    if (scripts.length > 0) {
      for (const t of scripts) {
        if (t.runs) why(scriptSelected, t.test, `změněný ${file}`);
        else notes.push(`${file}: test ${t.test} běží jen na Linuxu, tady ho brána nespustí`);
      }
      continue;
    }

    if (file.startsWith('src/Tabormat.Shared/')) {
      flags.itAll = flags.e2eAll = flags.openapi = true;
      failClosed[file] = 'Shared → všechno';
      continue;
    }

    if (file.startsWith('src/Tabormat.Frontend/')) {
      let matched = false;
      if (file.endsWith('.razor') && file.includes('/Pages/')) flags.routesCoverage = true;
      for (const m of (file.endsWith('.razor') ? (read(file) ?? '') : '').matchAll(/^@page\s+"([^"]+)"/gm)) {
        why(routes, m[1], `@page v ${file}`);
        matched = true;
        for (const s of specsUsingRoute(m[1])) addSpec(s, `používá routu ${m[1]} (${file})`);
      }
      if (/\/ApiClient\//.test(file)) flags.openapi = true;
      const found = byToken(tokens).specs;
      for (const s of found) addSpec(s, `token ${shared(tokens, s).join(',')} (${file})`);
      if (!matched && found.length === 0) {
        flags.matrix = true;
        failClosed[file] = 'frontend bez shody → matice obrazovek (specs/screens.spec.ts, desktop-light)';
      }
      continue;
    }

    if (BACKEND.some((p) => file.startsWith(p))) {
      const project = file.split('/')[1];
      const isMigration = /\/Migrations\//.test(file);
      if (isMigration) {
        const migrationTests = itClasses.filter((c) => /Migration/.test(c.split('.').pop()));
        for (const c of migrationTests) addIt(c, `strážce: migrace (${file})`);
      } else {
        const found = byToken(tokens).it;
        for (const c of found) addIt(c, `token ${shared(tokens, c.split('.').pop()).join(',')} (${file})`);
        if (found.length === 0) {
          flags.itAll = true;
          failClosed[file] = 'backend bez shody s integrační třídou → všechny integrační testy';
        }
      }
      if (project === 'Tabormat.Api' && /\/Controllers\//.test(file)) {
        for (const c of itNamed('AuthorizationMatrixTests')) addIt(c, `strážce: kontrolery (${file})`);
      }
      if (project === 'Tabormat.Api' && /\/Mcp\//.test(file)) {
        for (const n of ['McpReadToolMatrixTests', 'McpWriteToolMatrixTests', 'McpTextChannelSweepTests']) for (const c of itNamed(n)) addIt(c, `strážce: MCP (${file})`);
      }
      if (!isMigration && ['Tabormat.Application', 'Tabormat.Domain', 'Tabormat.Infrastructure'].includes(project)) {
        // The demo is seeded through the services, so a change of them or of the model can break the seed of the demo and its nightly reset
        // (a migration alone runs the migration classes; the change of the model that comes with it runs this guard). A trial organization runs the same
        // services in one open transaction, which the seed does not.
        for (const n of ['DemoSeederTests', 'DemoOrganizersTests']) for (const c of itNamed(n)) addIt(c, `strážce: data dema (${file})`);
      }
      if (['Tabormat.Domain', 'Tabormat.Infrastructure'].includes(project)) flags.ef = true;
      if (project === 'Tabormat.Api') flags.openapi = true;
      if (project === 'Tabormat.Api' && (/\/Controllers\//.test(file) || /\/contract\//.test(file))) {
        for (const s of byToken(tokens).specs) addSpec(s, `token ${shared(tokens, s).join(',')} (${file})`);
      }
      continue;
    }

    if (file.startsWith(`${IT_DIR}/`)) {
      if (file.endsWith('shard-timings.tsv')) {
        notes.push(`${file}: časy shardů, nic nespouští`);
        continue;
      }
      const own = file.endsWith('.cs') ? (itByFile.get(file) ?? []) : [];
      if (own.length > 0) for (const c of own) addIt(c, `změněný test (${file})`);
      else if (read(file) === null) notes.push(`${file}: smazaný soubor, nic ke spuštění`);
      else {
        flags.itAll = true;
        failClosed[file] = 'společný kód integračních testů bez vlastní třídy → všechny integrační testy';
      }
      continue;
    }

    if (file.startsWith(`${E2E_DIR}/`)) {
      const rel = file.slice(E2E_DIR.length + 1);
      if (rel.endsWith('.spec.ts')) {
        addSpec(rel, `změněný spec (${file})`);
        continue;
      }
      // Inventář rout importuje skoro každý spec kvůli `resolveRoute`; matici tvoří jen ty, které čtou `ROUTES`.
      const importers = importersOf(file)
        .map((f) => f.slice(E2E_DIR.length + 1))
        .filter((f) => f.endsWith('.spec.ts') && (rel !== 'routes.ts' || /\bROUTES\b/.test(read(`${E2E_DIR}/${f}`) ?? '')));
      for (const s of importers) addSpec(s, `importuje ${rel}`);
      if (importers.length === 0) {
        flags.matrix = true;
        failClosed[file] = 'e2e soubor, který žádný spec neimportuje (konfigurace, seed) → matice obrazovek';
      }
      continue;
    }

    // Dockerfile a .dockerignore: image, ze kterého je i e2e stack (deploy/e2e/compose.yml staví z kořenového Dockerfile) i produkce. Ze stejného
    // image běží i veřejné demo stacku (služba tabormat-demo), proto i jeho specy.
    if (file.startsWith('deploy/e2e/') || file === 'Dockerfile' || file === '.dockerignore' || file === 'tools/e2e-stack.sh' || file === 'tools/e2e-forward.mjs') {
      flags.matrix = true;
      for (const s of specs.filter((x) => demoSpec.test(x))) addSpec(s, `infrastruktura e2e: veřejné demo stacku (${file})`);
      failClosed[file] = 'infrastruktura e2e → celá matice obrazovek (desktop-light) a specy dema';
      continue;
    }

    if (file.startsWith('tests/Tabormat.Tests/') || file.startsWith('tests/Tabormat.Frontend.Tests/') || file.startsWith('tools/') || file.startsWith('deploy/')) {
      notes.push(/^tools\/test-[^/]*\.sh$/.test(file) ? `${file}: test mimo bránu (Docker), spouští se ručně (docs/TESTING.md §2)` : `${file}: pokryjí unit a bUnit, které běží vždy`);
      continue;
    }

    // Neznámý soubor: fail-closed.
    flags.itAll = flags.matrix = true;
    failClosed[file] = 'neznámý soubor → všechny integrační testy a matice obrazovek';
  }

  // --it a --e2e doplňují výběr.
  const itFilters = it ? [it] : [];

  const itMode = flags.itAll ? 'all' : itSelected.size > 0 || itFilters.length > 0 ? 'filter' : 'none';
  const itFilter =
    itMode === 'filter'
      ? [...(itSelected.size > 0 ? [[...itSelected.keys()].sort().map((c) => `FullyQualifiedName~${c}.`).join('|')] : []), ...itFilters].map((f) => `(${f})`).join('|')
      : null;

  const runs = [];
  // Specy projektu platform-wide (PLATFORM_WIDE v tests/e2e/playwright.config.ts): mění nastavení celé instance, běží až po ostatních.
  const platformWideSpec = /flows\/(one-day-event|ai-settings|google-sign-in-settings)\.spec\.ts$/;
  const desktopSpecs = specs.filter(
    (s) => !/^specs\/(spa\/screens|demo-smoke|routes-coverage)\.spec\.ts$/.test(s) && !platformWideSpec.test(s) && !demoSpec.test(s),
  );
  const inDesktop = [];
  const mobileSpa = [];
  const platformWide = [];
  const demo = [];
  for (const s of specSelected.keys()) {
    if (s === 'specs/routes-coverage.spec.ts') flags.routesCoverage = true;
    else if (s === 'specs/demo-smoke.spec.ts') notes.push(`${s}: běží jen proti veřejnému demu (E2E_TARGET=demo)`);
    else if (s === 'specs/spa/screens.spec.ts') mobileSpa.push(s);
    else if (platformWideSpec.test(s)) platformWide.push(s);
    else if (demoSpec.test(s)) demo.push(s);
    else inDesktop.push(s);
  }
  if (flags.matrix && !inDesktop.includes('specs/screens.spec.ts')) inDesktop.push('specs/screens.spec.ts');
  const collapse = flags.e2eAll || desktopSpecs.every((s) => inDesktop.includes(s));
  const routeList = [...routes.keys()].sort();
  const routeGrep = routeList.length > 0 ? `(obrazovka|na) (${routeList.map(regexEscape).join('|')}) ` : null;

  if (collapse) runs.push({ args: ['--project=desktop-light'], why: flags.e2eAll ? 'Shared → všechny e2e specy v desktop-light' : 'všechny specy vybrány → celý desktop-light' });
  else if (inDesktop.length > 0) runs.push({ args: ['--project=desktop-light', ...inDesktop.sort()], why: 'vybrané specy' });
  if (routeGrep && !collapse) {
    // Jen specy, které první běh nepouští celé. Veřejná routa v access-control žádný test nemá, proto prázdný běh není chyba.
    const own = ['specs/screens.spec.ts', 'specs/access-control.spec.ts'].filter((s) => !inDesktop.includes(s));
    if (own.length > 0) {
      const args = ['--project=desktop-light', ...own, '--grep', routeGrep, ...(own.includes('specs/screens.spec.ts') ? [] : ['--pass-with-no-tests'])];
      runs.push({ args, why: `routy ${routeList.join(', ')} v matici obrazovek a přístupových právech` });
    }
  }
  if (routeGrep) runs.push({ args: ['--project=mobile-dark', '--grep', routeGrep], why: `routy ${routeList.join(', ')} v mobilním tmavém projektu` });
  if (mobileSpa.length > 0) runs.push({ args: ['--project=mobile-dark', ...mobileSpa], why: 'změněný spec matice SPA' });
  if (platformWide.length > 0) runs.push({ args: ['--project=platform-wide', '--no-deps', ...platformWide.sort()], why: 'spec platformního projektu' });
  if (flags.e2eAll) runs.push({ args: ['--project=demo'], why: 'Shared → i veřejné demo (projekt demo)' });
  else if (demo.length > 0) runs.push({ args: ['--project=demo', ...demo.sort()], why: 'spec veřejného dema (projekt demo, vlastní instance stacku)' });
  if (flags.routesCoverage) runs.push({ args: ['--project=meta', 'specs/routes-coverage.spec.ts'], why: 'strážce: změna @page nebo nová stránka (inventář rout)' });
  if (e2e) runs.push({ args: splitArgs(e2e), why: '--e2e' });

  return {
    base,
    files,
    unit: true,
    it: {
      mode: itMode,
      classes: [...itSelected.keys()].sort(),
      filter: itFilter,
      reasons: [...itSelected.entries()].map(([item, r]) => ({ item, why: r })),
      explicit: it,
    },
    e2e: { runs, specs: [...specSelected.keys()].sort(), routes: routeList, reasons: [...specSelected.entries()].map(([item, r]) => ({ item, why: r })) },
    drift: { ef: flags.ef, openapi: flags.openapi },
    scripts: [...scriptSelected.keys()].sort(),
    failClosed,
    notes,
  };
}

/** Rozdělí řetězec argumentů jako shell (jednoduché a dvojité uvozovky). */
function splitArgs(text) {
  return [...text.matchAll(/"([^"]*)"|'([^']*)'|(\S+)/g)].map((m) => m[1] ?? m[2] ?? m[3]);
}

const shellQuote = (s) => `'${String(s).replaceAll("'", "'\\''")}'`;

function describe(sel) {
  const out = [];
  out.push(`báze: ${sel.base ? `${sel.base.ref} (${sel.base.why})` : '(žádná, bere se všechno)'}`);
  out.push(`změněných souborů: ${sel.files.length}`);
  out.push('unit a bUnit: vždy celé');
  const listed = (items, line) => {
    for (const item of items.slice(0, LISTED)) out.push(line(item));
    if (items.length > LISTED) out.push(`  … a dalších ${items.length - LISTED}`);
  };
  out.push(`integrační testy: ${sel.it.mode === 'all' ? 'VŠECHNY' : sel.it.mode === 'none' ? 'žádné' : `${sel.it.classes.length} tříd${sel.it.explicit ? ' + --it' : ''}`}`);
  if (sel.it.mode !== 'all') listed(sel.it.reasons, (r) => `  ${r.item.split('.').pop()}: ${r.why.join('; ')}`);
  out.push(`e2e: ${sel.e2e.runs.length === 0 ? 'žádné' : `${sel.e2e.runs.length} běhů`}`);
  for (const run of sel.e2e.runs) out.push(`  test ${run.args.join(' ')}   [${run.why}]`);
  listed(sel.e2e.reasons, (r) => `  spec ${r.item}: ${r.why.join('; ')}`);
  out.push(`drift: EF ${sel.drift.ef ? 'ano' : 'ne'}, OpenAPI ${sel.drift.openapi ? 'ano' : 'ne'}`);
  out.push(`testy skriptů: ${sel.scripts.length === 0 ? 'žádné' : sel.scripts.join(' ')}`);
  for (const [file, reason] of Object.entries(sel.failClosed)) out.push(`  fail-closed ${file}: ${reason}`);
  for (const n of sel.notes) out.push(`  ${n}`);
  return out.join('\n');
}

function toShell(sel) {
  const lines = [
    `export CT_FILES=${sel.files.length}`,
    `export CT_IT_MODE=${sel.it.mode}`,
    `export CT_IT_FILTER=${shellQuote(sel.it.filter ?? '')}`,
    `export CT_IT_CLASSES=${sel.it.classes.length}`,
    `export CT_EF_DRIFT=${sel.drift.ef ? 1 : 0}`,
    `export CT_OPENAPI_DRIFT=${sel.drift.openapi ? 1 : 0}`,
    `export CT_E2E_RUNS=${sel.e2e.runs.length}`,
    `export CT_SCRIPTS=${shellQuote(sel.scripts.join(' '))}`,
  ];
  sel.e2e.runs.forEach((run, i) => lines.push(`export CT_E2E_RUN_${i + 1}=${shellQuote(run.args.map(shellQuote).join(' '))}`));
  return lines.join('\n');
}

function main(argv) {
  const opts = { files: null, base: null, it: null, e2e: null, format: 'text' };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a === '--json') opts.format = 'json';
    else if (a === '--shell') opts.format = 'shell';
    else if (a === '--script-tests') {
      // Všechny testy skriptů serveru (gate.sh full), jeden na řádek.
      console.log(SCRIPT_TESTS.filter((t) => t.runs).map((t) => t.test).join('\n'));
      return 0;
    }
    else if (a === '--base') opts.base = argv[++i];
    else if (a === '--it') opts.it = argv[++i];
    else if (a === '--e2e') opts.e2e = argv[++i];
    else if (a === '--files') {
      opts.files = [];
      while (i + 1 < argv.length && !argv[i + 1].startsWith('--')) opts.files.push(posix(argv[++i]));
    } else {
      console.error(`neznámý argument: ${a}`);
      return 2;
    }
  }
  let base = null;
  let files = opts.files;
  if (!files) {
    base = resolveBase(opts.base);
    if (!base) {
      console.error('žádná báze (ani zelený běh, ani origin/main): bere se všechno');
      files = ['Tabormat.slnx'];
    } else {
      const check = git('rev-parse', '--verify', '--quiet', `${base.ref}^{commit}`);
      if (check.status !== 0) {
        console.error(`báze ${base.ref} neexistuje`);
        return 2;
      }
      files = changedFiles(base.ref);
    }
  }
  const sel = select({ files, base, it: opts.it, e2e: opts.e2e });
  if (opts.format === 'json') console.log(JSON.stringify(sel, null, 2));
  else if (opts.format === 'shell') {
    console.error(describe(sel));
    console.log(toShell(sel));
  } else console.log(describe(sel));
  return 0;
}

process.exit(main(process.argv.slice(2)));
