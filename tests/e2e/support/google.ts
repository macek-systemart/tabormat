import { expect, type APIRequestContext, type Page } from '@playwright/test';
import * as api from './api';
import { bearer, type Session } from './auth';
import { E2E } from './env';

// Přihlášení rodičů přes Google proti falešnému Googlu e2e stacku (deploy/e2e/fake-google/server.mjs, služba fake-google).

/** OAuth klient „projektu Google“ e2e: smyšlený; secret musí sedět s FAKE_GOOGLE_CLIENT_SECRET v deploy/e2e/compose.yml. */
export const GOOGLE_CLIENT = {
  id: '123456789012-e2eonlyfakeclient.apps.googleusercontent.com',
  secret: 'e2e-only-fake-google-secret',
} as const;

export const GOOGLE_BUTTON = 'Pokračovat přes Google';

/** Uloží klienta za pořadatele (PUT api/instance/sign-in), jako to udělá stránka Přihlášení rodičů. */
export async function saveGoogleClient(request: APIRequestContext, organizer: Session) {
  const res = await request.put(`${E2E.apiUrl}/api/instance/sign-in`, {
    headers: bearer(organizer),
    data: { googleClientId: GOOGLE_CLIENT.id, googleClientSecret: GOOGLE_CLIENT.secret },
  });
  expect(res.status(), `PUT api/instance/sign-in → ${await res.text()}`).toBe(200);
}

export async function googleSignInEnabled(request: APIRequestContext): Promise<boolean> {
  const res = await request.get(`${E2E.apiUrl}/api/system/features`);
  expect(res.status()).toBe(200);
  return ((await res.json()) as { googleSignIn?: boolean }).googleSignIn === true;
}

/**
 * Zapne přihlášení přes Google pro celý běh (global-setup): stav sdílí všechny paralelní specy, proto ho jen platform-wide spec
 * stránky nastavení na chvíli vypne a hned obnoví. Když už je zapnuté, nic nezakládá.
 */
export async function ensureGoogleSignIn(request: APIRequestContext) {
  if (await googleSignInEnabled(request)) return;
  await saveGoogleClient(request, await api.registerOrganizer(request));
  expect(await googleSignInEnabled(request), 'po uložení klienta je přihlášení přes Google zapnuté').toBe(true);
}

export interface GoogleIdentity {
  email: string;
  /** Účet Google (`sub`); bez něj falešný Google odvodí stálý identifikátor z e-mailu. */
  sub?: string;
  /** Doména Google Workspace (`hd`): Google za adresu ručí a ověřený účet se propojí sám. */
  hd?: string;
  emailVerified?: boolean;
}

/** Nový účet Google: identifikátor, který žádný jiný test nemá (21 číslic jako u Googlu). */
export function googleSubject(): string {
  return `2${Date.now().toString().padStart(14, '0')}${Math.floor(Math.random() * 1e6).toString().padStart(6, '0')}`.slice(0, 21);
}

/**
 * „Pokračovat přes Google“ (nebo `button`, třeba „Propojit s Googlem“) → stránka výběru účtu falešného Googlu → zvolená identita →
 * návrat do aplikace. Prohlížeč přitom navštíví origin falešného Googlu: test ho musí povolit (`problems.allowOrigin(E2E.fakeGoogleUrl)`).
 */
export async function continueWithGoogle(page: Page, identity: GoogleIdentity, button: string = GOOGLE_BUTTON) {
  await page.getByRole('button', { name: button }).click();
  await expect(page).toHaveURL(new RegExp(`^${E2E.fakeGoogleUrl}/authorize\\?`));
  await page.getByLabel('E-mail účtu Google').fill(identity.email);
  if (identity.sub) await page.getByLabel(/^Identifikátor účtu/).fill(identity.sub);
  if (identity.hd) await page.getByLabel(/^Doména Google Workspace/).fill(identity.hd);
  if (identity.emailVerified === false) await page.getByLabel('Google e-mail ověřil').uncheck();
  await page.getByRole('button', { name: 'Pokračovat' }).click();
  await expect(page).not.toHaveURL(new RegExp(`^${E2E.fakeGoogleUrl}`));
}
