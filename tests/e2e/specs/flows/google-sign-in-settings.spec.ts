import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { E2E } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { GOOGLE_BUTTON, GOOGLE_CLIENT, googleSignInEnabled, saveGoogleClient } from '../../support/google';
import { waitForAppReady } from '../../support/ready';

// Stránka Přihlášení rodičů (/organizer/sign-in): pořadatel přihlášení přes Google vypne a znovu nastaví. Mění nastavení celé instance, které
// ostatní specy sdílejí (global-setup ho zapnul), proto běží v projektu platform-wide až po nich a na konci ho vždy vrátí zapnuté.

test('pořadatel přihlášení přes Google vypne a znovu zapne; tlačítko rodičů ho sleduje', async ({ browser, page, problems, request }) => {
  const organizer = await api.registerOrganizer(request);
  try {
    await useSession(page, organizer);
    await page.goto('/organizer/sign-in');
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: 'Přihlášení rodičů' })).toBeVisible();
    await expect(page.locator('[data-sign-in-google-state]')).toHaveAttribute('data-sign-in-google-state', 'on');
    await expect(page.locator('[data-sign-in-redirect]')).toContainText(`${E2E.apiUrl}/api/auth/google/callback`);
    // Uložený secret se nikdy nevrací.
    await expect(page.getByLabel(/^Client secret/)).toHaveValue('');

    await page.getByRole('button', { name: 'Vypnout přihlášení přes Google' }).click();
    await page.getByRole('dialog').getByRole('button', { name: 'Vypnout' }).click();
    await expect(page.locator('[data-sign-in-google-state]')).toHaveAttribute('data-sign-in-google-state', 'off');
    expect(await googleSignInEnabled(request)).toBe(false);
    await expectGoogleButton(browser, 0);

    await page.getByLabel(/^Client ID/).fill(GOOGLE_CLIENT.id);
    await page.getByLabel(/^Client secret/).fill(GOOGLE_CLIENT.secret);
    await page.getByRole('button', { name: 'Uložit' }).click();
    await expect(page.locator('[data-sign-in-google-state]')).toHaveAttribute('data-sign-in-google-state', 'on');
    expect(await googleSignInEnabled(request)).toBe(true);
    await expectGoogleButton(browser, 1);
    problems.assertClean();
  } finally {
    // Ať test skončí jakkoli, instance zůstane tak, jak ji global-setup nechal.
    if (!(await googleSignInEnabled(request))) await saveGoogleClient(request, organizer);
  }
});

/** Přihlašovací stránka v čistém kontextu (bez relace pořadatele) má tlačítko Googlu, nebo nemá. */
async function expectGoogleButton(browser: import('@playwright/test').Browser, count: number) {
  const context = await browser.newContext();
  try {
    const visitor = await context.newPage();
    await visitor.goto(`${E2E.baseUrl}/auth/login`);
    await waitForAppReady(visitor);
    await expect(visitor.getByRole('button', { name: GOOGLE_BUTTON })).toHaveCount(count);
  } finally {
    await context.close();
  }
}
