// Writes src/content/docs/changelog.md before every build (npm prebuild/predev): the CHANGELOG.md of the repository
// as a page of the web, or, while the repository has none, a page that points to the GitHub releases.
// The generated file is ignored by Git.
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const source = fileURLToPath(new URL('../../CHANGELOG.md', import.meta.url));
const target = fileURLToPath(new URL('../src/content/docs/changelog.md', import.meta.url));
const releases = 'https://github.com/macek-systemart/tabormat/releases';

const frontmatter = [
  '---',
  'title: Změny ve verzích',
  'description: Co přinesla jednotlivá vydání Tabormatu.',
  'editUrl: false',
  'lastUpdated: false',
  '---',
  '',
].join('\n');

let body;
if (existsSync(source)) {
  // The page has its own title: drop the first top-level heading of the file and keep the rest as it is.
  const text = readFileSync(source, 'utf8').replace(/\r\n/g, '\n');
  body = `${text.replace(/^\s*# .*\n/, '').trim()}\n\nVydání se soubory ke stažení: [GitHub Releases](${releases}).\n`;
} else {
  body = `Seznam změn zatím není. Vydání najdete na [GitHub Releases](${releases}).\n`;
}
writeFileSync(target, frontmatter + body);
