#!/usr/bin/env node
// Generates what the support configuration shows outside the web (web/src/data/support.json, logic in
// web/src/lib/support.mjs): .github/FUNDING.yml and the blocks <!-- support:start/end --> and <!-- deploy:start/end -->
// in README.md (a block is filled only when README.md has its markers). The web reads support.json itself at build.
//
//   node tools/gen-support.mjs           write the files
//   node tools/gen-support.mjs --check   change nothing, exit 1 when a file is out of date or support.json is invalid (CI)
import { existsSync, readFileSync, rmSync, writeFileSync, mkdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  fundingYml,
  loadSupport,
  readmeDeployBlock,
  readmeSupportBlock,
  replaceBlock,
} from '../web/src/lib/support.mjs';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const args = process.argv.slice(2);
if (args.length > 1 || (args.length === 1 && args[0] !== '--check')) {
  console.error('Použití: node tools/gen-support.mjs [--check]');
  process.exit(2);
}
const check = args[0] === '--check';

let support;
try {
  support = loadSupport(JSON.parse(readFileSync(join(root, 'web/src/data/support.json'), 'utf8')));
} catch (error) {
  console.error(error instanceof SyntaxError ? `web/src/data/support.json není platný JSON: ${error.message}` : error.message);
  process.exit(1);
}

const read = (path) => (existsSync(join(root, path)) ? readFileSync(join(root, path), 'utf8') : null);
const outdated = [];

function sync(path, expected) {
  const current = read(path);
  if (current === expected) return;
  if (check) {
    outdated.push(path);
    return;
  }
  if (expected === null) rmSync(join(root, path));
  else {
    mkdirSync(dirname(join(root, path)), { recursive: true });
    writeFileSync(join(root, path), expected);
  }
  console.log(`${expected === null ? 'smazáno' : 'zapsáno'}: ${path}`);
}

sync('.github/FUNDING.yml', fundingYml(support));

const readme = read('README.md');
if (readme === null) {
  console.log('README.md neexistuje, bloky podpory a nasazení se přeskočí.');
} else {
  let next = replaceBlock(readme, 'support', readmeSupportBlock(support));
  next = replaceBlock(next, 'deploy', readmeDeployBlock(support));
  if (next === readme && !readme.includes('<!-- support:start -->') && !readme.includes('<!-- deploy:start -->')) {
    console.log('README.md nemá značky <!-- support:start --> ani <!-- deploy:start -->, nic se nemění.');
  }
  sync('README.md', next);
}

if (outdated.length) {
  console.error(`Neaktuální vůči web/src/data/support.json: ${outdated.join(', ')}. Spusťte node tools/gen-support.mjs.`);
  process.exit(1);
}
if (check) console.log('Podpora projektu: soubory odpovídají web/src/data/support.json.');
