import { createHmac } from 'node:crypto';
import { expect, type APIRequestContext, type Page } from '@playwright/test';
import { E2E } from './env';
import { waitForVerificationCode } from './mailpit';

export interface Session {
  email: string;
  password: string;
  token: string;
  refreshToken: string;
  userId: string;
  role: 'Organizer' | 'Parent' | 'Admin';
  organizerId?: string;
}

/** Přihlášení přes API (POST /api/auth/login). */
export async function apiLogin(request: APIRequestContext, email: string, password: string): Promise<Session> {
  const res = await request.post(`${E2E.apiUrl}/api/auth/login`, { data: { email, password } });
  expect(res.status(), `login ${email}`).toBe(200);
  return toSession(email, password, await res.json());
}

/**
 * Ověření e-mailu registrace kódem z Mailpitu a heslem registrace (D-059, žádné obcházení ověření): POST
 * /api/auth/verify-email přihlásí stejně jako login, odpověď nese tokeny. `codeEmails` = kolik e-mailů s kódem má adresát
 * dostat (po „Poslat nový kód“ víc).
 */
export async function apiVerifyEmail(
  request: APIRequestContext,
  email: string,
  password: string,
  codeEmails = 1,
): Promise<Session> {
  const code = await waitForVerificationCode(request, email, codeEmails);
  const res = await request.post(`${E2E.apiUrl}/api/auth/verify-email`, { data: { email, code, password } });
  expect(res.status(), `ověření e-mailu ${email}`).toBe(200);
  return toSession(email, password, await res.json());
}

function toSession(email: string, password: string, body: Record<string, string | null>): Session {
  return {
    email,
    password,
    token: body.token!,
    refreshToken: body.refreshToken!,
    userId: body.userId!,
    role: body.role as Session['role'],
    organizerId: body.organizerId ?? undefined,
  };
}

/**
 * Otevře aplikaci jako přihlášený uživatel: tokeny se zapíší do localStorage stejně, jako to dělá
 * TabormatAuthStateProvider po přihlášení (klíče authToken / refreshToken, prosté řetězce).
 */
export async function useSession(page: Page, session: Session): Promise<void> {
  await page.addInitScript(
    ([token, refreshToken]) => {
      // Init skript běží v každém rámu; rám s HTML e-mailu má sandbox bez same-origin a localStorage v něm vyhodí výjimku.
      if (window !== window.top) return;
      window.localStorage.setItem('authToken', token);
      window.localStorage.setItem('refreshToken', refreshToken);
    },
    [session.token, session.refreshToken],
  );
}

/**
 * Prošlý access token: tentýž JWT (stejné claimy, issuer, audience), jen s `exp` v minulosti a znovu podepsaný klíčem
 * e2e stacku (HS256). Server ho odmítne jako prošlý (ClockSkew = 0), ale frontend ho umí přečíst, takže uživatel zůstane
 * „přihlášený“ a teprve první požadavek na API spustí obnovu přes refresh token.
 */
export function expiredAccessToken(token: string): string {
  const [header, payload] = token.split('.');
  const claims = JSON.parse(Buffer.from(payload, 'base64url').toString('utf8')) as Record<string, unknown>;
  const past = Math.floor(Date.now() / 1000) - 3600;
  const expired = Buffer.from(JSON.stringify({ ...claims, nbf: past - 3600, iat: past - 3600, exp: past })).toString('base64url');
  const signature = createHmac('sha256', E2E.jwtSecret).update(`${header}.${expired}`).digest('base64url');
  return `${header}.${expired}.${signature}`;
}

/** Autorizační hlavička pro přímá volání API v seed helperech. */
export function bearer(session: Session): Record<string, string> {
  return { Authorization: `Bearer ${session.token}` };
}
