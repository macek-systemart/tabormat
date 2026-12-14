import type { Page } from '@playwright/test';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';

// Titulek stránky v záložce prohlížeče (AppPageTitle): „{stránka} – {zkratka organizace, jinak její název, jinak Tabormat}“. Veřejné
// údaje instance aplikace načte jednou při startu z `GET api/system/instance` a přechod na jinou stránku se na ně neptá znovu. E2e stack
// má organizací víc, značka je proto neutrální a titulky končí „– Tabormat“ (která organizace instanci provozuje, rozhodují integrační
// testy InstanceInfoTests); zkratku, název a výpadek endpointu test podstrčí odpovědí API.

const INSTANCE_API = '/api/system/instance';
/** Generovaný klient píše cestu podle kontraktu (`api/System/instance`), routování API velikost písmen nerozlišuje. */
const INSTANCE_REQUEST = /\/api\/system\/instance$/i;

function countInstanceReads(page: Page): () => number {
  let reads = 0;
  page.on('request', (r) => {
    if (INSTANCE_REQUEST.test(r.url())) reads++;
  });
  return () => reads;
}

async function answerInstance(page: Page, organizationName: string | null, shortName: string | null) {
  await page.route(INSTANCE_REQUEST, async (route) => {
    const real = await route.fetch();
    const body = (await real.json()) as Record<string, unknown>;
    await route.fulfill({ response: real, json: { ...body, organizationName, shortName } });
  });
}

test('anonymní stránky mají titulek s názvem softwaru a údaje instance se načtou jen jednou', async ({ page, problems }) => {
  const reads = countInstanceReads(page);

  await page.goto('/auth/login');
  await waitForAppReady(page);
  await expect(page).toHaveTitle('Přihlášení – Tabormat');

  await page.getByRole('link', { name: 'Zapomněli jste heslo?' }).click();
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  await expect(page).toHaveTitle('Zapomenuté heslo – Tabormat');
  expect(reads(), 'přechod na jinou stránku se na údaje instance neptá znovu').toBe(1);

  problems.assertClean();
});

for (const { role, path, title } of [
  { role: 'organizer', path: '/organizer/dashboard', title: 'Přehled – Tabormat' },
  { role: 'parent', path: '/parent/applications', title: 'Moje přihlášky – Tabormat' },
] as const) {
  test(`přihlášený ${role === 'organizer' ? 'pořadatel' : 'rodič'} vidí titulek stránky se jménem instance`, async ({ page, problems, world }) => {
    await useSession(page, await world.session(role));
    await page.goto(path);
    await waitForAppReady(page);
    await expect(page).toHaveTitle(title);
    problems.assertClean();
  });
}

test('zkratka organizace instance ukončí titulek, bez zkratky ho ukončí její název', async ({ page, problems }) => {
  await answerInstance(page, 'Orlíci Brno z.s.', 'Orlíci');
  await page.goto('/auth/login');
  await waitForAppReady(page);
  await expect(page).toHaveTitle('Přihlášení – Orlíci');

  await page.unrouteAll({ behavior: 'wait' });
  await answerInstance(page, 'Orlíci Brno z.s.', null);
  await page.reload();
  await waitForAppReady(page);
  await expect(page).toHaveTitle('Přihlášení – Orlíci Brno z.s.');

  problems.assertClean();
});

test('výpadek údajů instance stránku nezastaví a titulek jmenuje software', async ({ page, problems }) => {
  problems.allowStatus(INSTANCE_API, 500);
  await page.route(INSTANCE_REQUEST, (route) =>
    route.fulfill({ status: 500, contentType: 'application/json', body: JSON.stringify({ error: 'Chyba serveru.' }) }),
  );

  await page.goto('/auth/login');
  await waitForAppReady(page);

  await expect(page.getByRole('heading', { name: 'Přihlášení' })).toBeVisible();
  await expect(page).toHaveTitle('Přihlášení – Tabormat');
  await expect(page.getByRole('alert')).toHaveCount(0);
  problems.assertClean();
});
