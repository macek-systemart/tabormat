import { test, expect } from '@playwright/test';
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { dirname, join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';
import { ROUTES } from '../routes';

// Meta-test: každá @page direktiva frontendu musí být v inventáři rout (routes.ts) a naopak.
// Bez toho by nová obrazovka mohla vzniknout bez e2e pokrytí.

const FRONTEND = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..', 'src', 'Tabormat.Frontend');

function razorFiles(dir: string): string[] {
  return readdirSync(dir).flatMap((name) => {
    if (['bin', 'obj', 'node_modules', 'wwwroot'].includes(name)) return [];
    const full = join(dir, name);
    if (statSync(full).isDirectory()) return razorFiles(full);
    return name.endsWith('.razor') ? [full] : [];
  });
}

test('každá @page routa frontendu je v inventáři e2e (a nic nepřebývá)', () => {
  const pages = new Map<string, string>();
  for (const file of razorFiles(FRONTEND)) {
    for (const match of readFileSync(file, 'utf8').matchAll(/^@page\s+"([^"]+)"/gm)) {
      pages.set(match[1], relative(FRONTEND, file));
    }
  }
  const inventory = new Set(ROUTES.map((r) => r.template));

  const missing = [...pages.keys()].filter((p) => !inventory.has(p)).map((p) => `${p} (${pages.get(p)})`);
  const stale = [...inventory].filter((p) => !pages.has(p));

  expect(missing, 'routy bez e2e pokrytí — doplň je do tests/e2e/routes.ts').toEqual([]);
  expect(stale, 'routy v inventáři, které už ve frontendu nejsou').toEqual([]);
  expect(new Set(ROUTES.map((r) => r.template)).size, 'duplicitní routy v inventáři').toBe(ROUTES.length);
});
