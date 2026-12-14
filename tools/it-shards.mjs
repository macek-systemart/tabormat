#!/usr/bin/env node
// Integrační testy v několika procesech (D-135). Každý shard je samostatný `dotnet test` nad vlastním PostgreSQL kontejnerem
// (PostgresContainer je SetUpFixture na proces), takže izolace zůstává stejná jako u jednoho procesu: databáze se dělí jen s třídami
// téhož shardu, ne s ostatními. Třídy se do shardů dělí podle naměřených časů v tests/Tabormat.Api.IntegrationTests/shard-timings.tsv.
//
//   node tools/it-shards.mjs run [N]        # spustí testy v N procesech (výchozí: IT_SHARDS z tools/hw-profile.mjs, bez něj počet CPU, nejvýš 6), exit 1 při selhání; pod sdíleným zámkem CPU (D-148)
//   node tools/it-shards.mjs run [N] --filter "<filtr NUnit>"   # jen vybrané testy: do 15 tříd jeden proces, víc tříd shardy jen nad nimi (changed-tests.mjs)
//   node tools/it-shards.mjs plan [N]       # vypíše rozdělení tříd do shardů a jejich filtry
//   node tools/it-shards.mjs update [trx…]  # obnoví shard-timings.tsv z TRX posledního běhu (výchozí TestResults/it-shards/*.trx)
//   node tools/it-shards.mjs verify [N]     # ověří přes --list-tests, že shardy dohromady pokrývají všechny testy, každý právě jednou
//
// Úplnost je zaručená stavbou: shard 1..N-1 spouští jen třídy ze svého seznamu, poslední shard navíc všechno, co v seznamu není (negace
// všech známých tříd), takže nová třída bez záznamu v souboru se spustí v posledním shardu a žádný test se neztratí. Výstup každého
// shardu je v TestResults/it-shards/shard-<k>.log (+ .trx), složka je gitignored. Předpoklad: Release build existuje (gate.sh ho dělá).
// Zaseknutí: test, který běží déle než 10 min, ukončí `--blame-hang` (bez dumpu); celý běh ukončí IT_TIMEOUT_MIN minut (výchozí 30, krát
// TABORMAT_TIMEOUT_FACTOR) s exit 124.
import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const PROJECT = 'tests/Tabormat.Api.IntegrationTests';
const TIMINGS = path.join(ROOT, PROJECT, 'shard-timings.tsv');
const OUT = path.join(ROOT, 'TestResults', 'it-shards');
const NAMESPACE = 'Tabormat.Api.IntegrationTests.';
const MAX_SHARDS = 6;
const SINGLE_PROCESS_CLASSES = 15; // vybraných tříd (--filter), které stojí za jeden proces; víc tříd se dělí do shardů
const DEFAULT_SECONDS = 5; // cena třídy bez záznamu v shard-timings.tsv

function shardCount(arg) {
  const wanted = Number(arg ?? process.env.IT_SHARDS ?? Math.min(os.cpus().length, MAX_SHARDS));
  return Number.isInteger(wanted) && wanted >= 1 ? wanted : 1;
}

function readTimings() {
  if (!fs.existsSync(TIMINGS)) return [];
  return fs
    .readFileSync(TIMINGS, 'utf8')
    .split(/\r?\n/)
    .filter((line) => line && !line.startsWith('#'))
    .map((line) => {
      const [name, seconds] = line.split('\t');
      return { name, seconds: Number(seconds) };
    });
}

/** Rozdělí třídy do N košů (nejtěžší první do nejlehčího); poslední koš navíc dostane vše neznámé. */
function plan(n) {
  const classes = readTimings().sort((a, b) => b.seconds - a.seconds || a.name.localeCompare(b.name));
  const bins = Array.from({ length: n }, () => ({ classes: [], seconds: 0 }));
  for (const c of classes) {
    const lightest = bins.reduce((best, bin) => (bin.seconds < best.seconds ? bin : best), bins[0]);
    lightest.classes.push(c.name);
    lightest.seconds += c.seconds;
  }
  const known = classes.map((c) => c.name);
  const contains = (name) => `FullyQualifiedName~${name}.`;
  const filters = bins.map((bin, index) => {
    const own = bin.classes.map(contains).join('|');
    if (n === 1) return null;
    if (index < n - 1) return own || null;
    const unknown = known.map((name) => `FullyQualifiedName!~${name}.`).join('&');
    const parts = [own && `(${own})`, unknown && `(${unknown})`].filter(Boolean);
    return parts.join('|') || null;
  });
  return bins.map((bin, index) => ({ index: index + 1, classes: bin.classes, seconds: bin.seconds, filter: filters[index] }));
}

function summaryOf(log) {
  const match = /(Passed|Failed)!\s+-\s+Failed:\s*(\d+),\s*Passed:\s*(\d+),\s*Skipped:\s*(\d+),\s*Total:\s*(\d+),\s*Duration:\s*([^-\r\n]+)/.exec(log);
  if (!match) return null;
  return { ok: match[1] === 'Passed', failed: +match[2], passed: +match[3], skipped: +match[4], total: +match[5], duration: match[6].trim() };
}

/** Plně kvalifikovaná jména tříd, které filtr vybere (z `--list-tests`); null, když výpis selhal. */
function classesOf(filter) {
  // NUnit3TestAdapter vypisuje výchozí zobrazované jméno (jen metoda), třída s jmenným prostorem je až ve FullName.
  const args = ['test', PROJECT, '-c', 'Release', '--no-build', '--nologo', '--list-tests', '--filter', filter, '--', 'NUnit.DisplayName=FullName'];
  const result = spawnSync('dotnet', args, { cwd: ROOT, encoding: 'utf8', maxBuffer: 256 * 1024 * 1024 });
  const lines = result.stdout.split(/\r?\n/);
  if (result.status !== 0) {
    console.error(lines.slice(-30).join('\n'));
    return null;
  }
  const start = lines.findIndex((l) => l.startsWith('The following Tests are available'));
  const classes = new Set();
  for (const line of start < 0 ? [] : lines.slice(start + 1)) {
    if (!line.startsWith('    ')) continue;
    const head = line.trim().split('(')[0]; // parametry testu mohou obsahovat tečky
    const dot = head.lastIndexOf('.');
    if (dot > 0) classes.add(head.slice(0, dot));
  }
  return [...classes].sort();
}

/** Vybrané třídy: do SINGLE_PROCESS_CLASSES jeden proces s filtrem, víc tříd se dělí do shardů jen nad nimi (cena z timings, neznámá DEFAULT_SECONDS). */
function planSelected(classes, n, filter) {
  const cost = new Map(readTimings().map((t) => [t.name, t.seconds]));
  const sorted = classes.map((name) => ({ name, seconds: cost.get(name) ?? DEFAULT_SECONDS })).sort((a, b) => b.seconds - a.seconds || a.name.localeCompare(b.name));
  const count = classes.length <= SINGLE_PROCESS_CLASSES ? 1 : Math.min(n, classes.length);
  const bins = Array.from({ length: count }, () => ({ classes: [], seconds: 0 }));
  for (const c of sorted) {
    const lightest = bins.reduce((best, bin) => (bin.seconds < best.seconds ? bin : best), bins[0]);
    lightest.classes.push(c.name);
    lightest.seconds += c.seconds;
  }
  return bins.map((bin, index) => ({
    index: index + 1,
    classes: bin.classes,
    seconds: bin.seconds,
    filter: count === 1 ? filter : `(${filter})&(${bin.classes.map((c) => `FullyQualifiedName~${c}.`).join('|')})`,
  }));
}

/** Ukončí `dotnet test` i s testhostem (na Windows taskkill /T, jinak TERM a po 30 s KILL). */
function killTree(child) {
  if (process.platform === 'win32') spawnSync('taskkill', ['/PID', String(child.pid), '/T', '/F']);
  else {
    child.kill('SIGTERM');
    setTimeout(() => child.kill('SIGKILL'), 30_000).unref();
  }
}

async function run(n, filter = null) {
  fs.mkdirSync(OUT, { recursive: true });
  for (const f of fs.readdirSync(OUT)) fs.rmSync(path.join(OUT, f), { recursive: true, force: true });
  let shards;
  if (filter) {
    const classes = classesOf(filter);
    if (classes === null) return 1;
    if (classes.length === 0) {
      console.error(`filtr „${filter}“ nevybral žádný integrační test`);
      return 1;
    }
    shards = planSelected(classes, n, filter);
  } else {
    shards = plan(n);
    if (n > 1 && readTimings().length === 0) {
      console.error(`shard-timings.tsv chybí nebo je prázdný: integrační testy poběží v jednom procesu (node tools/it-shards.mjs update ho obnoví)`);
      return run(1);
    }
  }
  const limitMinutes = Number(process.env.IT_TIMEOUT_MIN ?? 30) * Number(process.env.TABORMAT_TIMEOUT_FACTOR ?? 1);
  let timedOut = false;
  console.log(`integrační testy: ${shards.length} shardů${filter ? ` (vybraných tříd: ${shards.reduce((sum, s) => sum + s.classes.length, 0)})` : ''}`);
  const started = Date.now();
  const results = await Promise.all(
    shards.map(
      (shard) =>
        new Promise((resolve) => {
          const begin = Date.now();
          const logPath = path.join(OUT, `shard-${shard.index}.log`);
          const log = fs.createWriteStream(logPath);
          // --blame-hang: test, který běží déle než 10 min, ukončí testhost (bez dumpu, ten má stovky MB) a log řekne, který to byl.
          const args = ['test', PROJECT, '-c', 'Release', '--no-build', '--nologo', '--blame-hang', '--blame-hang-timeout', '10m', '--blame-hang-dump-type', 'none'];
          args.push('--logger', `trx;LogFileName=shard-${shard.index}.trx`, '--results-directory', OUT);
          if (shard.filter) args.push('--filter', shard.filter);
          const child = spawn('dotnet', args, { cwd: ROOT, stdio: ['ignore', 'pipe', 'pipe'] });
          child.stdout.pipe(log, { end: false });
          child.stderr.pipe(log, { end: false });
          const timer = setTimeout(() => {
            timedOut = true;
            killTree(child);
          }, limitMinutes * 60_000);
          child.on('close', (code) => {
            clearTimeout(timer);
            // Log se čte až po dopsání na disk, jinak by poslední řádky (souhrn) mohly chybět.
            log.end(() => {
              const text = fs.readFileSync(logPath, 'utf8');
              resolve({ shard, code, seconds: (Date.now() - begin) / 1000, summary: summaryOf(text), logPath });
            });
          });
        }),
    ),
  );
  let failed = false;
  let total = 0;
  console.log('shard  třídy  testů   výsledek  čas');
  for (const r of results) {
    const s = r.summary;
    const ok = r.code === 0 && s?.ok === true;
    failed ||= !ok;
    total += s?.total ?? 0;
    const empty = !s && r.shard.classes.length > 0 ? ' (shard nespustil žádný test)' : '';
    console.log(
      `${String(r.shard.index).padStart(5)}  ${String(r.shard.classes.length).padStart(5)}  ${String(s?.total ?? 0).padStart(5)}   ${ok ? 'OK      ' : 'SELHAL  '}  ${r.seconds.toFixed(0)} s (plán ${r.shard.seconds.toFixed(0)} s)${empty}`,
    );
    if (!ok) {
      const text = fs.readFileSync(r.logPath, 'utf8');
      const lines = text.split(/\r?\n/);
      const failures = lines.filter((l) => /^\s+Failed /.test(l));
      console.error(`\n--- shard ${r.shard.index} (${path.relative(ROOT, r.logPath)}) ---`);
      console.error(failures.length > 0 ? failures.join('\n') : lines.slice(-60).join('\n'));
    }
  }
  const skipped = results.reduce((sum, r) => sum + (r.summary?.skipped ?? 0), 0);
  console.log(`Integrační testy celkem: ${total} testů, přeskočeno ${skipped}, ${((Date.now() - started) / 1000).toFixed(0)} s, ${failed ? 'SELHALY' : 'zelené'}`);
  if (timedOut) {
    console.error(`integrační testy překročily limit ${limitMinutes} min (IT_TIMEOUT_MIN × TABORMAT_TIMEOUT_FACTOR) a byly ukončeny`);
    return 124;
  }
  return failed || skipped > 0 ? 1 : 0;
}

/** Cena třídy = čas od konce předchozí třídy do konce její poslední zkoušky (zahrnuje její OneTimeSetUp), ze sekvenčního běhu jednoho procesu. */
function classCostsOf(trxFile) {
  const xml = fs.readFileSync(trxFile, 'utf8');
  const classOf = new Map();
  for (const m of xml.matchAll(/<UnitTest [^>]*?\bid="([^"]+)"[^>]*>[\s\S]*?<TestMethod [^>]*?className="([^"]+)"/g)) classOf.set(m[1], m[2]);
  const byClass = new Map();
  for (const m of xml.matchAll(/<UnitTestResult [^>]*?>/g)) {
    const tag = m[0];
    const id = /\btestId="([^"]+)"/.exec(tag)?.[1];
    const start = Date.parse(/\bstartTime="([^"]+)"/.exec(tag)?.[1] ?? '');
    const end = Date.parse(/\bendTime="([^"]+)"/.exec(tag)?.[1] ?? '');
    const cls = classOf.get(id);
    if (!cls || Number.isNaN(start) || Number.isNaN(end)) continue;
    const entry = byClass.get(cls) ?? { first: start, last: end };
    entry.first = Math.min(entry.first, start);
    entry.last = Math.max(entry.last, end);
    byClass.set(cls, entry);
  }
  const ordered = [...byClass.entries()].sort((a, b) => a[1].last - b[1].last);
  let previousEnd = Math.min(...ordered.map(([, e]) => e.first));
  return ordered.map(([name, e]) => {
    const seconds = Math.max((e.last - previousEnd) / 1000, 0.1);
    previousEnd = e.last;
    return { name, seconds };
  });
}

function update(files) {
  const trx = files.length > 0 ? files : fs.existsSync(OUT) ? fs.readdirSync(OUT).filter((f) => f.endsWith('.trx')).map((f) => path.join(OUT, f)) : [];
  if (trx.length === 0) {
    console.error('žádné TRX (spusť nejdřív `node tools/it-shards.mjs run`)');
    return 1;
  }
  const costs = new Map();
  for (const file of trx) for (const c of classCostsOf(file)) costs.set(c.name, c.seconds);
  const lines = [...costs.entries()]
    .sort((a, b) => a[0].localeCompare(b[0]))
    .map(([name, seconds]) => `${name}\t${seconds.toFixed(1)}`);
  const header = [
    '# Cena tříd integračních testů v sekundách (OneTimeSetUp + testy), podle které tools/it-shards.mjs dělí třídy do procesů.',
    '# Obnova: bash tools/gate.sh full (nebo node tools/it-shards.mjs run), pak node tools/it-shards.mjs update. Třída bez záznamu poběží',
    '# v posledním shardu, takže soubor nemusí být úplný; zastaralý jen zhorší vyvážení, ne pokrytí.',
  ];
  fs.writeFileSync(TIMINGS, [...header, ...lines].join('\n') + '\n');
  console.log(`${path.relative(ROOT, TIMINGS)}: ${lines.length} tříd, ${[...costs.values()].reduce((a, b) => a + b, 0).toFixed(0)} s celkem`);
  return 0;
}

function countTests(filter) {
  const args = ['test', PROJECT, '-c', 'Release', '--no-build', '--nologo', '--list-tests'];
  if (filter) args.push('--filter', filter);
  const result = spawnSync('dotnet', args, { cwd: ROOT, encoding: 'utf8', maxBuffer: 256 * 1024 * 1024 });
  const lines = result.stdout.split(/\r?\n/);
  const start = lines.findIndex((l) => l.startsWith('The following Tests are available'));
  return start < 0 ? 0 : lines.slice(start + 1).filter((l) => l.startsWith('    ')).length;
}

function verify(n) {
  const all = countTests(null);
  const shards = plan(n);
  const counts = shards.map((s) => countTests(s.filter));
  const sum = counts.reduce((a, b) => a + b, 0);
  console.log(`všechny testy ${all}; shardy ${counts.join(' + ')} = ${sum}`);
  return all > 0 && all === sum ? 0 : 1;
}

const argv = process.argv.slice(2);
const filterAt = argv.indexOf('--filter');
const filter = filterAt >= 0 ? argv[filterAt + 1] : null;
if (filterAt >= 0) argv.splice(filterAt, 2);
const [command = 'run', arg, ...rest] = argv;
switch (command) {
  case 'run': {
    // Zámek CPU (D-148, tools/cpu-lock.sh): shardy jsou dalších N procesů a nesmějí běžet vedle cizího Playwrightu. Skript zámek drží
    // po celou dobu běhu a spustí tento příkaz znovu (TABORMAT_IT_SHARDS_LOCKED zabrání nekonečnému vnoření, když zámek není k dispozici).
    if (!process.env.TABORMAT_IT_SHARDS_LOCKED) {
      const again = spawn('bash', ['tools/cpu-lock.sh', 'shared', 'it-shards', '--', process.execPath, fileURLToPath(import.meta.url), ...process.argv.slice(2)], {
        cwd: ROOT,
        stdio: 'inherit',
        env: { ...process.env, TABORMAT_IT_SHARDS_LOCKED: '1' },
      });
      // Přerušení se předá skriptu se zámkem (jinak by čekající nebo běžící potomek přežil tento proces).
      for (const signal of ['SIGINT', 'SIGTERM']) process.on(signal, () => again.kill(signal));
      process.exit(await new Promise((resolve) => again.on('close', (code, signal) => resolve(code ?? (signal ? 128 : 1)))));
    }
    process.exit(await run(shardCount(arg), filter));
  }
  case 'plan':
    for (const s of plan(shardCount(arg))) console.log(`shard ${s.index}: ${s.classes.length} tříd, plán ${s.seconds.toFixed(0)} s\n  ${s.filter ?? '(bez filtru: všechno)'}`);
    break;
  case 'update':
    process.exit(update([arg, ...rest].filter(Boolean)));
  case 'verify':
    process.exit(verify(shardCount(arg)));
  default:
    console.error('usage: node tools/it-shards.mjs run [N] [--filter "<filtr NUnit>"] | plan|update|verify [N | trx…]');
    process.exit(2);
}
