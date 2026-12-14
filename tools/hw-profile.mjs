#!/usr/bin/env node
// Profil stroje: jediné místo, které určuje paralelismus testů (brána, shardy integračních testů, Playwright, NUnit).
//
//   eval "$(node tools/hw-profile.mjs)"      # řádky `export NAME=hodnota` pro bash
//   node tools/hw-profile.mjs --json         # totéž pro lidi a testy (vstupy, výsledky, odkud která hodnota je)
//
// Proměnné (co už je v prostředí nastavené, se nepřepisuje: ruční přebití):
//   IT_SHARDS                 procesy integračních testů: min(CPU Dockeru, paměť Dockeru / 1,5 GB, 6), nejméně 1 (každý shard má vlastní PostgreSQL)
//   E2E_WORKERS               workeři Playwrightu v kontejneru: min(CPU Dockeru, paměť Dockeru − 4 GB, 6), nejméně 2
//   NUNIT_WORKERS             vlákna NUnit na jednu testovou sadu: polovina jader hosta (unit a bUnit běží naráz), nejméně 1
//   TABORMAT_TIMEOUT_FACTOR   1,5 na slabém nebo vytíženém stroji (≤ 4 jádra, nebo loadavg > jader), jinak 1: násobí časové limity
//   TABORMAT_BIG_HOST         1 od 12 jader: Playwright nemusí čekat na konec unit a integračních testů
//   TABORMAT_HW_SUMMARY       jednořádkový popis stroje a výsledku pro výpis brány
// Docker Desktop (Windows, macOS) běží ve VM s vlastními limity, proto se CPU a paměť berou z `docker info`; neběží-li Docker, platí hodnoty hosta.
// Na Linuxu sdílí Docker jádro hosta, takže paměť omezuje i volná paměť hosta (služby domácího serveru nejsou naše).
// Testy: HW_PROFILE_FAKE='{"cpus":4,"mem":16,"dockerCpus":4,"dockerMem":16}' nahradí měření (mem v GB; "load", "freeMem", "platform" jsou volitelné;
// bez dockerCpus se Docker tváří jako nedostupný).
import { spawnSync } from 'node:child_process';
import os from 'node:os';

const GB = 1024 ** 3;
const NAMES = ['IT_SHARDS', 'E2E_WORKERS', 'NUNIT_WORKERS', 'TABORMAT_TIMEOUT_FACTOR', 'TABORMAT_BIG_HOST'];

function dockerLimits() {
  const result = spawnSync('docker', ['info', '--format', '{{.NCPU}} {{.MemTotal}}'], { encoding: 'utf8', timeout: 10_000 });
  if (result.status !== 0) return null;
  const [cpus, mem] = result.stdout.trim().split(/\s+/).map(Number);
  return cpus > 0 && mem > 0 ? { cpus, mem: mem / GB } : null;
}

function measure() {
  const fake = process.env.HW_PROFILE_FAKE;
  if (fake) {
    const f = JSON.parse(fake);
    const mem = f.mem ?? 16;
    return {
      platform: f.platform ?? 'win32',
      cpus: f.cpus,
      mem,
      freeMem: f.freeMem ?? mem,
      load: f.load ?? 0,
      docker: f.dockerCpus ? { cpus: f.dockerCpus, mem: f.dockerMem ?? mem } : null,
    };
  }
  return {
    platform: process.platform,
    cpus: os.availableParallelism(),
    mem: os.totalmem() / GB,
    freeMem: os.freemem() / GB,
    load: os.loadavg()[0], // na Windows vždy 0
    docker: dockerLimits(),
  };
}

function profile(env = process.env) {
  const hw = measure();
  const cpus = hw.docker?.cpus ?? hw.cpus;
  let mem = hw.docker?.mem ?? hw.mem;
  if (hw.platform === 'linux') mem = Math.min(mem, hw.freeMem);
  const computed = {
    IT_SHARDS: Math.max(1, Math.min(cpus, Math.floor(mem / 1.5), 6)),
    E2E_WORKERS: Math.max(2, Math.min(cpus, Math.floor(mem - 4), 6)),
    NUNIT_WORKERS: Math.max(1, Math.floor(hw.cpus / 2)),
    TABORMAT_TIMEOUT_FACTOR: hw.cpus <= 4 || hw.load > hw.cpus ? 1.5 : 1,
    TABORMAT_BIG_HOST: hw.cpus >= 12 ? 1 : 0,
  };
  const values = {};
  const source = {};
  for (const name of NAMES) {
    const own = env[name];
    source[name] = own !== undefined && own !== '' ? 'env' : 'computed';
    values[name] = source[name] === 'env' ? own : String(computed[name]);
  }
  const docker = hw.docker ? `Docker ${hw.docker.cpus} CPU / ${Math.floor(hw.docker.mem)} GB` : 'Docker nedostupný';
  const summary =
    `stroj: ${hw.cpus} jader, ${docker} → IT_SHARDS=${values.IT_SHARDS} E2E_WORKERS=${values.E2E_WORKERS} ` +
    `NUNIT_WORKERS=${values.NUNIT_WORKERS} timeout×${values.TABORMAT_TIMEOUT_FACTOR}`;
  return { host: { cpus: hw.cpus, memGb: round(hw.mem), freeMemGb: round(hw.freeMem), load: hw.load, platform: hw.platform }, docker: hw.docker && { cpus: hw.docker.cpus, memGb: round(hw.docker.mem) }, values, source, summary };
}

const round = (n) => Math.round(n * 10) / 10;

/** Hodnota pro `export`: jen bezpečné znaky bez uvozovek, jinak v jednoduchých uvozovkách. */
const shellValue = (v) => (/^[\w.,:+@%/-]*$/.test(v) ? v : `'${v.replaceAll("'", "'\\''")}'`);

const p = profile();
if (process.argv.includes('--json')) {
  console.log(JSON.stringify(p, null, 2));
} else {
  for (const name of NAMES) console.log(`export ${name}=${shellValue(p.values[name])}`);
  console.log(`export TABORMAT_HW_SUMMARY=${shellValue(p.summary)}`);
}
