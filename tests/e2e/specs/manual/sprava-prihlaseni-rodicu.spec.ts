import { expect, test } from '@playwright/test';
import { registerOrganizer } from '../../support/api';
import { bearer } from '../../support/auth';
import { E2E } from '../../support/env';
import { GOOGLE_CLIENT, googleSignInEnabled, saveGoogleClient } from '../../support/google';
import { shot } from '../../support/manual';
import { onPicture, openMain, SAMPLE } from '../../support/manualMain';
import { blur } from '../../support/manualOrganizer';

// Stránka Přihlášení rodičů. Nastavení Googlu platí pro celou instanci stacku a global-setup ho zapnul klientem falešného Googlu, který ostatní scénáře
// (přihlašovací stránka, registrace, průvodce) potřebují: scénář ho proto na dobu prvního obrázku vypne a na konci vždy vrátí zapnutý, jak to dělá
// flows/google-sign-in-settings. Adresa pro přesměrování a Client ID jsou na obrázku ukázkové.

const ON_PICTURE = {
  [`${E2E.baseUrl}/api/auth/google/callback`]: 'https://vase-domena.cz/api/auth/google/callback',
  [GOOGLE_CLIENT.id]: '123456789012-ukazkovyklient.apps.googleusercontent.com',
};

test('přihlášení rodičů: nastavení Googlu', async ({ page, request }) => {
  const organizer = await registerOrganizer(request, { organizationName: SAMPLE.organization });
  try {
    await request.delete(`${E2E.apiUrl}/api/instance/sign-in`, { headers: bearer(organizer) });
    expect(await googleSignInEnabled(request), 'přihlášení přes Google je vypnuté').toBe(false);

    await page.setViewportSize({ width: 1200, height: 1050 });
    await openMain(page, '/organizer/sign-in', organizer);
    const section = page.locator('[data-sign-in-google]');
    await page.getByLabel(/^Client ID/).fill(GOOGLE_CLIENT.id);
    await page.getByLabel(/^Client secret/).fill(GOOGLE_CLIENT.secret);
    await blur(page);
    await onPicture(page, { ...ON_PICTURE, [organizer.email]: SAMPLE.organizer });
    await shot(page, 'sprava-prihlaseni-rodicu', {
      of: section,
      mark: [page.locator('[data-sign-in-redirect]'), page.getByRole('button', { name: 'Uložit', exact: true })],
    });

    await page.getByRole('button', { name: 'Uložit', exact: true }).click();
    await expect(page.locator('[data-sign-in-google-state]')).toHaveAttribute('data-sign-in-google-state', 'on');
    await blur(page);
    await onPicture(page, { ...ON_PICTURE, [organizer.email]: SAMPLE.organizer });
    await shot(page, 'sprava-prihlaseni-rodicu-zapnuto', { of: section, mark: page.getByRole('button', { name: 'Vypnout přihlášení přes Google' }) });
  } finally {
    // Ať scénář skončí jakkoli, instance zůstane tak, jak ji global-setup nechal.
    if (!(await googleSignInEnabled(request))) await saveGoogleClient(request, organizer);
  }
});
