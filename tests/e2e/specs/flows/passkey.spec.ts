import type { CDPSession, Page } from '@playwright/test';
import * as api from '../../support/api';
import { querySql } from '../../support/db';
import { E2E } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';
import { loginViaForm, logoutViaMenu } from '../../support/ui';

// Přístupové klíče rodiče ve skutečném prohlížeči: Chromium s virtuálním autentizátorem (CDP WebAuthn, CTAP2, vestavěný jako otisk prstu
// v notebooku, s ověřením uživatele), takže prohlížeč projde celé navigator.credentials.create a get bez dialogu. Co server odmítne
// (jiný origin, podpis jiným klíčem, čítač, jiný typ klíče, cizí účet), kryjí integrační testy se softwarovým autentizátorem (PasskeyTests).

async function virtualAuthenticator(page: Page): Promise<{ cdp: CDPSession; authenticatorId: string }> {
  const cdp = await page.context().newCDPSession(page);
  await cdp.send('WebAuthn.enable');
  const { authenticatorId } = await cdp.send('WebAuthn.addVirtualAuthenticator', {
    options: {
      protocol: 'ctap2',
      transport: 'internal',
      hasResidentKey: true,
      hasUserVerification: true,
      isUserVerified: true,
      automaticPresenceSimulation: true,
    },
  });
  return { cdp, authenticatorId };
}

async function passkeysOf(email: string) {
  return querySql<{ name: string; used: boolean }>(
    `SELECT p."Name" AS name, p."LastUsedAt" IS NOT NULL AS used
       FROM "PasskeyCredentials" p JOIN "Users" u ON u."Id" = p."UserId"
      WHERE u."Email" = $1`,
    [email],
  );
}

test('rodič si v Heslo a účet přidá přístupový klíč, přihlásí se jím bez hesla a zase ho smaže', async ({ page, problems, request }) => {
  const parent = await api.registerParent(request);
  const { cdp, authenticatorId } = await virtualAuthenticator(page);

  await test.step('přidání klíče po přihlášení heslem', async () => {
    await loginViaForm(page, parent.email, E2E.password, /\/parent\/camps$/);
    await page.goto('/auth/change-password');
    await waitForAppReady(page);
    const passkeys = page.locator('[data-sign-in-method="passkeys"]');
    await expect(passkeys).toContainText('Zatím žádný.');
    await passkeys.getByRole('button', { name: 'Přidat přístupový klíč' }).click();
    await passkeys.getByLabel('Název (nepovinný)').fill('Notebook');
    await passkeys.getByRole('button', { name: 'Přidat', exact: true }).click();
    await expect(passkeys.locator('[data-passkey-name]')).toHaveText(['Notebook']);
    await expect(passkeys.locator('[data-passkey-dates]')).toContainText('zatím nepoužitý');

    const { credentials } = await cdp.send('WebAuthn.getCredentials', { authenticatorId });
    expect(credentials, 'autentizátor drží jeden klíč, který se sám nabídne (discoverable)').toHaveLength(1);
    expect(credentials[0].isResidentCredential).toBe(true);
    expect(credentials[0].rpId).toBe(new URL(E2E.baseUrl).hostname);
  });

  await test.step('druhý klíč ve stejném zařízení: server ho vyloučí a aplikace řekne proč', async () => {
    const passkeys = page.locator('[data-sign-in-method="passkeys"]');
    await passkeys.getByRole('button', { name: 'Přidat přístupový klíč' }).click();
    await passkeys.getByRole('button', { name: 'Přidat', exact: true }).click();
    await expect(passkeys.locator('[data-sign-in-methods-error]')).toContainText('Toto zařízení už přístupový klíč k vašemu účtu má');
    await expect(passkeys.locator('[data-passkey-name]')).toHaveText(['Notebook']);
    const { credentials } = await cdp.send('WebAuthn.getCredentials', { authenticatorId });
    expect(credentials).toHaveLength(1);
    await passkeys.getByRole('button', { name: 'Zrušit' }).click();
  });

  await test.step('odhlášení a přihlášení klíčem, bez e-mailu a hesla', async () => {
    await logoutViaMenu(page);
    await waitForAppReady(page);
    await page.getByRole('button', { name: 'Přihlásit se přístupovým klíčem' }).click();
    await expect(page).toHaveURL(/\/parent\/camps$/);
    await waitForAppReady(page);
    expect(await passkeysOf(parent.email)).toEqual([{ name: 'Notebook', used: true }]);
  });

  await test.step('smazání klíče s potvrzením', async () => {
    await page.goto('/auth/change-password');
    await waitForAppReady(page);
    const passkeys = page.locator('[data-sign-in-method="passkeys"]');
    await expect(passkeys.locator('[data-passkey-dates]')).toContainText('naposledy použitý');
    await passkeys.getByRole('button', { name: 'Smazat přístupový klíč Notebook' }).click();
    const dialog = page.getByRole('dialog', { name: 'Smazat přístupový klíč?' });
    await expect(dialog).toContainText('Klíčem „Notebook“ se pak do účtu nepřihlásíte.');
    await dialog.getByRole('button', { name: 'Smazat' }).click();
    await expect(passkeys).toContainText('Zatím žádný.');
    expect(await passkeysOf(parent.email)).toEqual([]);
  });

  problems.assertClean();
});
