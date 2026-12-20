import type { CDPSession, Page } from '@playwright/test';

/**
 * Chromium s virtuálním autentizátorem (CDP WebAuthn, CTAP2, vestavěný jako otisk prstu v notebooku, s ověřením uživatele): prohlížeč projde celé
 * navigator.credentials.create a get bez dialogu. Autentizátor patří kontextu stránky a drží klíče, dokud kontext žije.
 */
export async function virtualAuthenticator(page: Page): Promise<{ cdp: CDPSession; authenticatorId: string }> {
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
