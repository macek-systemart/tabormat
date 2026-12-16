#!/usr/bin/env node
// The user manual (web/src/content/docs/dokumentace) covers every screen and shows it.
//
//   node tools/manual.mjs --check                  every route of tests/e2e/routes.ts has a chapter, every chapter a screenshot,
//                                                  every screenshot a file, a scenario and a use
//   node tools/manual.mjs --changed [--base REF]   a changed screen comes with a change of its chapter or screenshot
//
// A chapter lists its screens in the front matter (`obrazovky:`, the templates of routes.ts) and shows them with
// <DemoScreenshot name="…" />. The files are web/src/assets/screenshots/<name>.webp, written by tools/manual-screenshots.sh from the
// scenarios tests/e2e/specs/manual/*.spec.ts (`shot(page, '<name>')`). Screens without a chapter are in web/src/data/manual.json with a reason.
// --changed accepts a screen whose look did not change only with a trailer `Manual-Unchanged: <reason>` in a commit since the base.
import { spawnSync } from 'node:child_process';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { basename, dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

export const PATHS = {
  routes: 'tests/e2e/routes.ts',
  exceptions: 'web/src/data/manual.json',
  docs: 'web/src/content/docs',
  manual: 'web/src/content/docs/dokumentace',
  shots: 'web/src/assets/screenshots',
  scenarios: 'tests/e2e/specs/manual',
  frontend: 'src/Tabormat.Frontend',
};

function walk(root, dir, accept) {
  const full = join(root, dir);
  if (!existsSync(full)) return [];
  return readdirSync(full, { withFileTypes: true }).flatMap((entry) => {
    if (['bin', 'obj', 'node_modules'].includes(entry.name)) return [];
    const path = `${dir}/${entry.name}`;
    return entry.isDirectory() ? walk(root, path, accept) : accept(path) ? [path] : [];
  });
}

const all = (text, regex) => [...text.matchAll(regex)].map((match) => match[1]);

/** The screens a chapter lists in its front matter. */
export function screensOf(text) {
  const front = /^---\r?\n([\s\S]*?)\r?\n---/.exec(text)?.[1] ?? '';
  const block = /^obrazovky:[ \t]*\r?\n((?:[ \t]+-[^\n]*(?:\n|$))+)/m.exec(front)?.[1] ?? '';
  return all(block, /^[ \t]+-[ \t]*["']?([^"'\r\n]+?)["']?[ \t]*\r?$/gm);
}

export function load(root) {
  const read = (path) => readFileSync(join(root, path), 'utf8');
  const pages = walk(root, PATHS.docs, (path) => /\.mdx?$/.test(path)).map((path) => {
    const text = read(path);
    return { path, screens: screensOf(text), shots: all(text, /<DemoScreenshot\b[^>]*?\bname="([^"]+)"/g) };
  });
  return {
    // Old addresses only redirect, they are not a screen.
    routes: read(PATHS.routes)
      .split('\n')
      .filter((line) => !line.includes('redirectsTo:'))
      .flatMap((line) => all(line, /^\s*\{\s*template:\s*'([^']+)'/g)),
    exceptions: existsSync(join(root, PATHS.exceptions)) ? JSON.parse(read(PATHS.exceptions)).withoutChapter : {},
    pages,
    chapters: pages.filter((page) => page.path.startsWith(`${PATHS.manual}/`)),
    files: walk(root, PATHS.shots, (path) => path.endsWith('.webp')).map((path) => basename(path, '.webp')),
    scenarios: walk(root, PATHS.scenarios, (path) => path.endsWith('.ts')).flatMap((path) => all(read(path), /\bshot\(\s*\w+,\s*'([^']+)'/g)),
    razor: walk(root, PATHS.frontend, (path) => path.endsWith('.razor')).map((path) => ({ path, text: read(path) })),
  };
}

export function check({ routes, exceptions, pages, chapters, files, scenarios }) {
  const problems = [];
  const covered = new Set(chapters.flatMap((chapter) => chapter.screens));
  for (const route of routes) {
    if (route in exceptions) {
      if (!String(exceptions[route]).trim()) problems.push(`${PATHS.exceptions}: výjimka ${route} nemá důvod`);
      if (covered.has(route)) problems.push(`${PATHS.exceptions}: ${route} má kapitolu, výjimku smažte`);
    } else if (!covered.has(route)) problems.push(`obrazovka ${route} nemá kapitolu v návodu (obrazovky: v ${PATHS.manual})`);
  }
  for (const route of [...covered, ...Object.keys(exceptions)]) {
    if (!routes.includes(route)) problems.push(`návod zná obrazovku ${route}, která není v ${PATHS.routes}`);
  }
  for (const chapter of chapters) {
    if (chapter.screens.length > 0 && chapter.shots.length === 0) problems.push(`${chapter.path}: kapitola nemá žádný screenshot`);
  }
  const used = new Map(pages.flatMap((page) => page.shots.map((name) => [name, page.path])));
  for (const [name, path] of used) {
    if (!files.includes(name)) problems.push(`${path}: chybí obrázek ${PATHS.shots}/${name}.webp (bash tools/manual-screenshots.sh)`);
    if (!scenarios.includes(name)) problems.push(`${path}: obrázek ${name} nemá scénář v ${PATHS.scenarios}`);
  }
  for (const name of files) if (!used.has(name)) problems.push(`${PATHS.shots}/${name}.webp nikde v dokumentaci není, smažte ho`);
  for (const name of new Set(scenarios)) if (!used.has(name)) problems.push(`scénář obrázku ${name} nikdo nepoužívá`);
  for (const name of new Set(scenarios.filter((name, i) => scenarios.indexOf(name) !== i))) problems.push(`obrázek ${name} má víc scénářů`);
  return problems;
}

/** The routes a changed .razor file is part of: its own, or those of the pages that use the component, also indirectly. */
export function routesOf(path, razor) {
  const routes = new Set();
  const seen = new Set();
  const queue = [path];
  while (queue.length > 0) {
    const current = queue.pop();
    if (seen.has(current)) continue;
    seen.add(current);
    const file = razor.find((candidate) => candidate.path === current);
    const own = file ? all(file.text, /^@page\s+"([^"]+)"/gm) : [];
    for (const route of own) routes.add(route);
    if (own.length > 0) continue;
    const tag = new RegExp(`<${basename(current, '.razor')}[\\s/>]`);
    queue.push(...razor.filter((candidate) => tag.test(candidate.text)).map((candidate) => candidate.path));
  }
  return [...routes];
}

export function changed(manual, files) {
  const problems = [];
  const touched = new Set(files);
  for (const path of files.filter((file) => file.startsWith(`${PATHS.frontend}/`) && file.endsWith('.razor'))) {
    const routes = routesOf(path, manual.razor);
    const chapters = manual.chapters.filter((chapter) => chapter.screens.some((screen) => routes.includes(screen)));
    if (chapters.length === 0) continue;
    const updated = chapters.some(
      (chapter) => touched.has(chapter.path) || chapter.shots.some((name) => touched.has(`${PATHS.shots}/${name}.webp`)),
    );
    if (!updated) problems.push(`${path}: změnila se obrazovka, ale ne její kapitola ani obrázek (${chapters.map((c) => c.path).join(', ')})`);
  }
  return problems;
}

function main(args) {
  const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
  const usage = () => {
    console.error('Použití: node tools/manual.mjs --check | --changed [--base REF]');
    process.exit(2);
  };
  const git = (...argv) => {
    const result = spawnSync('git', argv, { cwd: root, encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
    if (result.status !== 0) {
      console.error(`git ${argv.join(' ')}: ${result.stderr.trim()}`);
      process.exit(1);
    }
    return result.stdout.trim();
  };
  let problems;
  if (args.length === 1 && args[0] === '--check') problems = check(load(root));
  else if (args[0] === '--changed' && (args.length === 1 || (args.length === 3 && args[1] === '--base'))) {
    const base = git('merge-base', args[2] ?? 'origin/main', 'HEAD');
    const files = `${git('diff', '--name-only', base)}\n${git('ls-files', '--others', '--exclude-standard')}`.split('\n').filter(Boolean);
    problems = changed(load(root), files);
    const reasons = git('log', '--format=%(trailers:key=Manual-Unchanged,valueonly)', `${base}..HEAD`).split('\n').filter((line) => line.trim());
    if (problems.length > 0 && reasons.length > 0) {
      console.log(`Návod beze změny podle commitu: ${reasons.join('; ')}\n${problems.join('\n')}`);
      problems = [];
    }
  } else usage();
  if (problems.length > 0) {
    console.error(`Návod neodpovídá aplikaci:\n${problems.map((problem) => `- ${problem}`).join('\n')}`);
    process.exit(1);
  }
  console.log('Návod: v pořádku.');
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) main(process.argv.slice(2));
