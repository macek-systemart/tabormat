#!/usr/bin/env node
// Generates THIRD-PARTY-NOTICES.md: the third-party components of the image (NuGet packages of the server and of the browser part,
// the .NET platform, system packages, fonts and CSS) with their licenses, and the notice on the QuestPDF community license.
//   node tools/gen-third-party-notices.mjs           — writes THIRD-PARTY-NOTICES.md
//   node tools/gen-third-party-notices.mjs --check   — exit 1 when THIRD-PARTY-NOTICES.md differs from what the packages say
// Input: obj/project.assets.json of Tabormat.Api and Tabormat.Frontend (after `dotnet restore` or a build) and the .nuspec files and license
// files of the packages in the NuGet packages folder that the assets file names. A package counts when the app depends on it (the dependency
// graph from the packages of the project and of the projects it references, without development dependencies such as
// Microsoft.EntityFrameworkCore.Design, which publish leaves out) and it gives the published app something to run: runtime or native assets,
// or runtime targets for Linux (the image is linux-x64 and linux-arm64; Windows and macOS natives are not published). The list can name
// a few packages the published app leaves out after all (an assembly the shared framework provides, an assembly trimming removes from the
// WebAssembly part); a longer list is the safe side. The texts outside the package list (QuestPDF, platform, fonts) are maintained here.
import { createHash } from 'node:crypto';
import { existsSync, readdirSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const OUTPUT = 'THIRD-PARTY-NOTICES.md';
const PARTS = [
  { project: 'src/Tabormat.Api', target: 'net10.0', part: 'server' },
  { project: 'src/Tabormat.Frontend', target: 'net10.0/browser-wasm', part: 'prohlížeč' },
];
// Runtime identifiers whose runtime targets end up in the image (linux-x64 and linux-arm64 builds of a Debian-based image).
const IMAGE_RIDS = new Set(['linux-x64', 'linux-arm64', 'linux', 'unix']);
// Packages with a section of their own: their license file is not copied into the list of texts.
const OWN_SECTION = new Set(['questpdf']);
const LICENSE_FILE = /^(licen[cs]e|copying)(\.(txt|md))?$/i;
const NOTICE_FILE = /^(third-?party-?notices|thirdpartynotices|notice)(\.(txt|md))?$/i;

const fail = (message) => {
  console.error(`gen-third-party-notices: ${message}`);
  process.exit(1);
};

const hasAssets = (section) => Object.keys(section ?? {}).some((asset) => !asset.endsWith('/_._'));

function packagesOf({ project, target, part }) {
  const file = path.join(root, project, 'obj', 'project.assets.json');
  if (!existsSync(file)) fail(`chybí ${project}/obj/project.assets.json, nejdřív spusťte dotnet restore nebo dotnet build`);
  const assets = JSON.parse(readFileSync(file, 'utf8'));
  const libraries = assets.targets?.[target];
  if (!libraries) fail(`${project}/obj/project.assets.json nemá cíl ${target}`);
  const folder = Object.keys(assets.packageFolders ?? {})[0];
  if (!folder) fail(`${project}/obj/project.assets.json neuvádí složku balíčků NuGet`);
  const dirOf = (key) => path.join(folder, assets.libraries[key]?.path ?? key.toLowerCase());
  const keyOf = new Map(Object.keys(libraries).map((key) => [key.split('/')[0].toLowerCase(), key]));

  // The dependency graph from the direct packages of the project and the packages its referenced projects bring along.
  const framework = target.split('/')[0];
  const direct = Object.keys(assets.project?.frameworks?.[framework]?.dependencies ?? {});
  const fromProjects = Object.values(libraries).filter((l) => l.type === 'project').flatMap((l) => Object.keys(l.dependencies ?? {}));
  const queue = [...direct, ...fromProjects]
    .map((name) => keyOf.get(name.toLowerCase()))
    .filter((key) => key && libraries[key].type === 'package' && !isDevelopmentDependency(dirOf(key)));
  const reached = new Set();
  while (queue.length > 0) {
    const key = queue.pop();
    if (reached.has(key)) continue;
    reached.add(key);
    for (const name of Object.keys(libraries[key].dependencies ?? {})) {
      const next = keyOf.get(name.toLowerCase());
      if (next && libraries[next].type === 'package') queue.push(next);
    }
  }

  const found = [];
  for (const key of reached) {
    const library = libraries[key];
    const linuxTargets = Object.values(library.runtimeTargets ?? {}).some((t) => IMAGE_RIDS.has(t.rid));
    if (!hasAssets(library.runtime) && !hasAssets(library.native) && !linuxTargets) continue;
    const [id, version] = key.split('/');
    found.push({ id, version, dir: dirOf(key), part });
  }
  return found;
}

function nuspecOf(dir) {
  const name = existsSync(dir) ? readdirSync(dir).find((f) => f.toLowerCase().endsWith('.nuspec')) : undefined;
  if (!name) fail(`balíček ${path.basename(path.dirname(dir))} ${path.basename(dir)} nemá v cache .nuspec (spusťte dotnet restore)`);
  return readFileSync(path.join(dir, name), 'utf8');
}

const isDevelopmentDependency = (dir) => /<developmentDependency>\s*true\s*<\/developmentDependency>/i.test(nuspecOf(dir));

const tag = (xml, name) => {
  const match = xml.match(new RegExp(`<${name}(?:\\s[^>]*)?>([^<]*)</${name}>`));
  return match ? decodeXml(match[1].trim()) : '';
};
const decodeXml = (text) =>
  text.replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&apos;/g, "'").replace(/&#169;|&copy;/g, '©').replace(/&amp;/g, '&');

function describe(pkg) {
  const nuspec = nuspecOf(pkg.dir);
  const licenseMatch = nuspec.match(/<license\s+type="(expression|file)"[^>]*>([^<]+)<\/license>/);
  const files = readdirSync(pkg.dir).filter((f) => statSync(path.join(pkg.dir, f)).isFile());
  return {
    ...pkg,
    licenseType: licenseMatch?.[1] ?? '',
    license: licenseMatch ? decodeXml(licenseMatch[2].trim()) : '',
    licenseUrl: tag(nuspec, 'licenseUrl'),
    copyright: tag(nuspec, 'copyright'),
    authors: tag(nuspec, 'authors'),
    licenseFiles: files.filter((f) => LICENSE_FILE.test(f) || (licenseMatch?.[1] === 'file' && f === licenseMatch[2].trim())),
    noticeFiles: files.filter((f) => NOTICE_FILE.test(f)).concat(
      readdirSync(pkg.dir).filter((f) => NOTICE_FILE.test(f) && statSync(path.join(pkg.dir, f)).isDirectory()),
    ),
  };
}

const cell = (text) => text.replace(/\|/g, '\\|').replace(/\s+/g, ' ').trim();
const SPDX_ID = /^[A-Za-z0-9.+-]+$/;

function licenseCell(pkg) {
  if (pkg.licenseType === 'expression') {
    return pkg.license
      .split(/(\s+(?:AND|OR|WITH)\s+|[()])/)
      .map((part) => (SPDX_ID.test(part) ? `[${part}](https://spdx.org/licenses/${part}.html)` : part))
      .join('');
  }
  if (pkg.licenseType === 'file') return `vlastní (\`${pkg.license}\` v balíčku)`;
  if (pkg.licenseUrl) return `<${pkg.licenseUrl}>`;
  return 'neuvedeno v balíčku';
}

const normalize = (text) => text.replace(/^﻿/, '').replace(/\r\n?/g, '\n').replace(/[ \t]+$/gm, '').trim();

function render(packages) {
  const out = [];
  const line = (text = '') => out.push(text);
  const questPdf = packages.find((p) => p.id.toLowerCase() === 'questpdf');
  if (!questPdf) fail('mezi balíčky chybí QuestPDF: zkontrolujte text o QuestPDF ve skriptu');

  line('# Komponenty třetích stran');
  line();
  line('Tabormat je pod licencí MIT (soubor `LICENSE`). Image `ghcr.io/macek-systemart/tabormat` obsahuje navíc komponenty třetích');
  line('stran pod jejich vlastními licencemi. Tento soubor je vypisuje. Generuje ho `node tools/gen-third-party-notices.mjs` z balíčků');
  line('NuGet serveru (`Tabormat.Api`) a části, která běží v prohlížeči (`Tabormat.Frontend`, WebAssembly); po změně balíčků ho');
  line('vygenerujte znovu (`--check` ověří, že odpovídá).');
  line();
  line(`## QuestPDF ${questPdf.version}: komunitní licence, ne MIT`);
  line();
  line('PDF (faktury, tištěné přihlášky, plakáty akcí, přehledy dopravy a prezence) vytváří knihovna');
  line('[QuestPDF](https://www.questpdf.com). QuestPDF **není pod licencí MIT** a licence MIT Tabormatu se na ni nevztahuje.');
  line('Licence v balíčku (soubor `LICENSE.md`, „Version 3.0“, „Effective Date: 6 July 2026“) o sobě říká: „This is');
  line('a source-available commercial license. It is not an OSI-approved open-source license, and the MIT License does not');
  line('govern use of the Software under this Community License.“');
  line();
  line('Kdo smí QuestPDF používat zdarma, určuje komunitní licence. Shrnutí z licence (citace v angličtině):');
  line();
  line('> In plain language: QuestPDF is free for individuals and businesses with annual gross revenue under USD 1,000,000, and');
  line('> for charitable organisations, academic institutions, and open-source projects. Public-sector entities and publicly traded');
  line('> companies are not eligible, regardless of revenue. All eligible users may use QuestPDF for commercial purposes. If you');
  line('> stop qualifying, you have a 90-day transition period to purchase a paid license.');
  line();
  line('Co to znamená pro provoz Tabormatu:');
  line();
  line('- **Veřejný sektor a firmy kótované na burze komunitní licenci nemají**, bez ohledu na obrat: „Public-sector entities and');
  line('  government agencies — other than academic institutions covered by category (4) — and publicly traded companies are not');
  line('  eligible for the Community License, regardless of revenue.“ Pro toho, kdo podmínky komunitní licence nesplňuje, průvodce');
  line('  licencí říká: „If your organisation does not qualify for the Community License, you must obtain a paid license before');
  line('  production use.“ Jestli to platí pro organizaci, která Tabormat jen provozuje (sama QuestPDF nevolá), licence výslovně');
  line('  neřeší (neověřeno); doporučujeme, aby se taková organizace před nasazením obrátila na QuestPDF.');
  line('- Ostatní organizace posoudí svou situaci podle kategorií licence, například „Small businesses“ (roční obrat pod');
  line('  1 000 000 USD za poslední uzavřené účetní období, počítaný za skupinu pod společnou kontrolou), „Charitable');
  line('  organisations“ nebo „Transitive dependency users“ (kdo QuestPDF sám nevolá a používá produkt, který na QuestPDF');
  line('  závisí). Jestli kategorie „Transitive dependency users“ kryje každého provozovatele vlastní instance Tabormatu, licence');
  line('  výslovně neuvádí (neověřeno).');
  line('- Licence QuestPDF se řídí polským právem. Kdo přestane splňovat podmínky, má na přechod na placenou licenci 90 dní.');
  line();
  line('Závazný je text licence: [Community License](https://www.questpdf.com/license/community.html), [průvodce výběrem');
  line('licence](https://www.questpdf.com/license/guide.html) a [ceník](https://www.questpdf.com/pricing). S nejasnostmi pomůže');
  line('QuestPDF na adrese contact@questpdf.com (uvedená v licenci). Tento souhrn není právní rada.');
  line();
  line('## Platforma a systémové balíčky image');
  line();
  line('| Komponenta | Licence | Odkud |');
  line('|---|---|---|');
  line('| .NET a ASP.NET Core (runtime v base image `mcr.microsoft.com/dotnet/aspnet:10.0`) | [MIT](https://spdx.org/licenses/MIT.html) | <https://github.com/dotnet/runtime>, <https://github.com/dotnet/aspnetcore> |');
  line('| .NET pro WebAssembly (runtime části v prohlížeči) | [MIT](https://spdx.org/licenses/MIT.html) | <https://github.com/dotnet/runtime> |');
  line('| Ubuntu (systém base image) | licence jednotlivých balíčků | v image `/usr/share/doc/<balíček>/copyright` |');
  line('| `postgresql-client-17` (`pg_dump` záloh, repozitář PGDG) | [PostgreSQL](https://spdx.org/licenses/PostgreSQL.html) | <https://www.postgresql.org/about/licence/> |');
  line('| `libfontconfig1` (písma pro QuestPDF) | licence balíčku | v image `/usr/share/doc/libfontconfig1/copyright` |');
  line();
  line('## Písma, ikony a CSS v aplikaci');
  line();
  line('| Komponenta | Licence | Odkud |');
  line('|---|---|---|');
  line('| Písmo Inter (`@fontsource-variable/inter` 5.3.0) | [OFL-1.1](https://spdx.org/licenses/OFL-1.1.html) | <https://github.com/rsms/inter> |');
  line('| Ikony Material Symbols (`material-symbols` 0.48.1) | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | <https://github.com/google/material-design-icons> |');
  line('| Tailwind CSS a `@tailwindcss/forms` (vygenerované CSS) | [MIT](https://spdx.org/licenses/MIT.html) | <https://github.com/tailwindlabs/tailwindcss> |');
  line();
  line('## Balíčky NuGet');
  line();
  line('Část „server“ běží v kontejneru, část „prohlížeč“ stahuje prohlížeč jako WebAssembly. Seznam vychází ze závislostí projektů;');
  line('publikovaná aplikace může pár z nich vynechat (sestavení ze sdíleného frameworku .NET, ořezání části v prohlížeči).');
  line();
  line('| Balíček | Verze | Část | Licence | Copyright |');
  line('|---|---|---|---|---|');
  for (const p of packages) {
    const copyright = p.copyright || (p.authors ? `autoři: ${p.authors}` : '');
    line(`| [${p.id}](https://www.nuget.org/packages/${p.id}/${p.version}) | ${p.version} | ${p.parts.join(', ')} | ${licenseCell(p)} | ${cell(copyright)} |`);
  }
  const withNotices = packages.filter((p) => p.noticeFiles.length > 0);
  if (withNotices.length > 0) {
    line();
    line('Tyto balíčky obsahují navíc soubor s licencemi kódu, který převzaly (THIRD-PARTY-NOTICES, NOTICE); jeho text je v balíčku');
    line(`na nuget.org: ${withNotices.map((p) => p.id).join(', ')}.`);
  }

  // License files of the packages, the same text once with the packages it belongs to.
  const texts = new Map();
  for (const p of packages) {
    if (OWN_SECTION.has(p.id.toLowerCase())) continue;
    for (const f of p.licenseFiles) {
      const text = normalize(readFileSync(path.join(p.dir, f), 'utf8'));
      if (!text) continue;
      const key = createHash('sha256').update(text).digest('hex');
      if (!texts.has(key)) texts.set(key, { text, owners: [] });
      texts.get(key).owners.push(p.id);
    }
  }
  line();
  line('## Texty licencí z balíčků');
  line();
  line('Texty licencí, které balíčky přikládají jako soubor. U balíčků bez souboru platí text licence podle odkazu v tabulce');
  line('a copyright ze sloupce Copyright.');
  for (const { text, owners } of [...texts.values()].sort((a, b) => a.owners[0].localeCompare(b.owners[0], 'en'))) {
    line();
    line(`### ${owners.join(', ')}`);
    line();
    line('```text');
    line(text.replace(/```/g, "'''"));
    line('```');
  }
  return `${out.join('\n')}\n`;
}

const merged = new Map();
for (const pkg of PARTS.flatMap(packagesOf)) {
  const key = `${pkg.id.toLowerCase()}/${pkg.version}`;
  if (merged.has(key)) merged.get(key).parts.push(pkg.part);
  else merged.set(key, { ...pkg, parts: [pkg.part] });
}
const packages = [...merged.values()]
  .map((p) => ({ ...describe(p), parts: [...new Set(p.parts)] }))
  .sort((a, b) => a.id.localeCompare(b.id, 'en', { sensitivity: 'base' }) || a.version.localeCompare(b.version, 'en'));
const content = render(packages);
const target = path.join(root, OUTPUT);

if (process.argv.includes('--check')) {
  const current = existsSync(target) ? readFileSync(target, 'utf8') : '';
  if (current !== content) fail(`${OUTPUT} neodpovídá balíčkům, spusťte node tools/gen-third-party-notices.mjs`);
  console.log(`${OUTPUT} odpovídá balíčkům (${packages.length})`);
} else {
  writeFileSync(target, content);
  console.log(`${OUTPUT}: ${packages.length} balíčků NuGet`);
}
