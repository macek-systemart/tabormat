import { expect, test } from '@playwright/test';
import { call, registerOrganizer } from '../../support/api';
import { E2E } from '../../support/env';
import { DEMO, openDemo, shot } from '../../support/manual';
import { onPicture, openMain, SAMPLE } from '../../support/manualMain';
import { blur } from '../../support/manualOrganizer';
import { waitForAppReady } from '../../support/ready';

test('zálohy: stažení a poslední akce', async ({ page, request }) => {
  const organizer = await registerOrganizer(request, { organizationName: SAMPLE.organization });
  // Akce, které stránka ukazuje: špatné heslo, založený klíč API a odkaz ke stažení.
  await call(request, 'POST', '/api/backups/download-link', { session: organizer, data: { password: 'spatne-heslo' }, expectStatus: 400 });
  await call(request, 'POST', '/api/api-keys', { session: organizer, data: { name: 'Účetní program', access: 'Read', password: E2E.password }, expectStatus: 201 });
  await page.setViewportSize({ width: 1200, height: 900 });
  await openMain(page, '/organizer/backups', organizer);
  const form = page.locator('[data-backup-download]');
  await form.getByLabel(/^Vaše heslo/).fill(E2E.password);
  await form.getByRole('checkbox', { name: /^Rozumím/ }).check();
  await blur(page);
  // Velikosti rostou s každým testem a klíče má stack v proměnných; na obrázku je běžná instalace.
  await page.locator('[data-backup-facts] dd').evaluateAll((facts, texts) => facts.forEach((fact, i) => (fact.textContent = texts[i])), [
    'přibližně 24,6 MB (v záloze bývá menší)',
    '58 souborů, 41,2 MB',
    'ze souboru secrets.json instance: záloha je nese celé',
  ]);
  await shot(page, 'sprava-zalohy', { mark: page.locator('[data-backup-download-button]') });

  // Přehled patří celé instanci; na stacku v něm jsou i akce ostatních testů, na ostré instalaci jen jednoho pořadatele.
  const audit = page.locator('[data-backup-audit]');
  await audit.locator('li').evaluateAll((rows, email) => rows.filter((row) => !row.textContent!.includes(email)).forEach((row) => row.remove()), organizer.email);
  await expect(audit.locator('li')).toHaveCount(2);
  const [address] = /\d+\.\d+\.\d+\.\d+/.exec(await audit.innerText().then((text) => text.slice(text.indexOf('z adresy'))))!;
  await onPicture(page, { [organizer.email]: SAMPLE.organizer, [address]: '203.0.113.24' });
  await shot(page, 'sprava-zalohy-akce', { of: audit });
});

test('verze: upozornění a stránka O aplikaci', async ({ page, request }) => {
  // Vývojové sestavení novou verzi nehledá, odpověď API o ní proto doplní scénář (jako flows/about).
  await page.route(/\/api\/system\/update$/i, async (route) => {
    const real = await route.fetch();
    const body = (await real.json()) as Record<string, unknown>;
    await route.fulfill({
      response: real,
      json: { ...body, checkEnabled: true, latestVersion: '1.9.0', updateAvailable: true, checkedAt: new Date().toISOString(), releaseNotesUrl: 'https://github.com/macek-systemart/tabormat/releases' },
    });
  });
  await openDemo(page, request, DEMO.organizer, '/organizer/dashboard');
  const banner = page.locator('[data-update-banner]');
  await shot(page, 'sprava-verze-upozorneni', { of: banner, mark: banner.getByRole('link', { name: 'Jak aktualizovat' }) });

  await banner.getByRole('link', { name: 'Jak aktualizovat' }).click();
  await waitForAppReady(page);
  await page.setViewportSize({ width: 1200, height: 1000 });
  await shot(page, 'sprava-verze-aktualizace', { of: page.locator('[data-about-updates]') });
});
