#!/usr/bin/env node
// Falešný Google e2e stacku (deploy/e2e/compose.yml, služba fake-google): jen to, co přihlášení rodičů přes Google potřebuje, bez závislostí.
//
//   GET  /authorize  stránka „výběr účtu“: test vyplní e-mail a další údaje identity, kterou Google vrátí (nic se nepamatuje mezi testy,
//                    takže paralelní testy se nepletou); parametry žádosti aplikace jdou ve skrytých polích dál
//   POST /authorize  vydá jednorázový kód a pošle prohlížeč zpět na redirect_uri s kódem a state (Zrušit: error=access_denied)
//   POST /token      vymění kód: client_id, client_secret, redirect_uri a PKCE verifier musí sedět, jinak 400 jako Google; vrátí ID token
//                    (JWT HS256 klíčem, který nikdo neověřuje: aplikace token bere přímo z token endpointu a podpis nekontroluje)
//
// Prohlížeč chodí na http://localhost:18090 (port publikovaný na 127.0.0.1, v kontejneru Playwrightu přes tools/e2e-forward.mjs), API na
// http://fake-google:8080 v síti stacku. Issuer tokenů je FAKE_GOOGLE_ISSUER (v API GoogleSignIn__Issuer). Nikdy mimo e2e stack.
import { createHash, createHmac, randomBytes } from 'node:crypto';
import { createServer } from 'node:http';

const port = Number(process.env.FAKE_GOOGLE_PORT ?? 8080);
const issuer = process.env.FAKE_GOOGLE_ISSUER ?? 'http://localhost:18090';
const clientSecret = process.env.FAKE_GOOGLE_CLIENT_SECRET ?? '';
const signingKey = 'e2e-only-fake-google-token-signing-key';
const codeLifetimeMs = 5 * 60 * 1000;

/** code → { clientId, redirectUri, nonce, challenge, identity, expiresAt } */
const codes = new Map();

const b64url = (data) => Buffer.from(data).toString('base64url');
const escapeHtml = (value) =>
  String(value ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

function idToken(claims) {
  const header = b64url(JSON.stringify({ alg: 'HS256', typ: 'JWT' }));
  const payload = b64url(JSON.stringify(claims));
  const signature = createHmac('sha256', signingKey).update(`${header}.${payload}`).digest('base64url');
  return `${header}.${payload}.${signature}`;
}

/** The subject of an address when the test gives none: the same address is the same Google account in every run. */
const subjectOf = (email) =>
  `1${(BigInt(`0x${createHash('sha256').update(email.toLowerCase()).digest('hex').slice(0, 16)}`) % 10n ** 20n).toString().padStart(20, '0')}`;

function send(res, status, body, headers = {}) {
  res.writeHead(status, { 'Cache-Control': 'no-store', ...headers });
  res.end(body);
}

const json = (res, status, body) => send(res, status, JSON.stringify(body), { 'Content-Type': 'application/json' });

async function form(req) {
  let body = '';
  for await (const chunk of req) {
    body += chunk;
    if (body.length > 64 * 1024) throw new Error('body too large');
  }
  return new URLSearchParams(body);
}

const REQUEST_FIELDS = ['client_id', 'redirect_uri', 'response_type', 'scope', 'state', 'nonce', 'code_challenge', 'code_challenge_method', 'prompt'];

function chooser(query) {
  const hidden = REQUEST_FIELDS.map((name) => `<input type="hidden" name="${name}" value="${escapeHtml(query.get(name))}">`).join('\n      ');
  return `<!DOCTYPE html>
<html lang="cs">
<head>
  <meta charset="utf-8">
  <title>Falešný Google – výběr účtu</title>
  <style>body{font:16px system-ui,sans-serif;max-width:28rem;margin:3rem auto;padding:0 1rem}label{display:block;margin:.75rem 0 .25rem}
  input[type=text],input[type=email]{width:100%;padding:.5rem;box-sizing:border-box}button{margin:1rem .5rem 0 0;padding:.6rem 1.2rem}</style>
</head>
<body>
  <main>
    <h1>Falešný Google</h1>
    <p>Jen e2e stack: vyberte, jaký účet Google aplikaci vrátí.</p>
    <form method="post" action="/authorize">
      ${hidden}
      <label for="email">E-mail účtu Google</label>
      <input id="email" name="email" type="email" required>
      <label for="sub">Identifikátor účtu (sub, prázdné = podle e-mailu)</label>
      <input id="sub" name="sub" type="text">
      <label for="hd">Doména Google Workspace (hd, prázdné = žádná)</label>
      <input id="hd" name="hd" type="text">
      <label><input id="email_verified" name="email_verified" type="checkbox" value="true" checked> Google e-mail ověřil</label>
      <button type="submit" name="action" value="allow">Pokračovat</button>
      <button type="submit" name="action" value="cancel" formnovalidate>Zrušit</button>
    </form>
  </main>
</body>
</html>`;
}

function backTo(redirectUri, params) {
  const target = new URL(redirectUri);
  for (const [name, value] of Object.entries(params)) target.searchParams.set(name, value);
  return target.toString();
}

async function handle(req, res) {
  const url = new URL(req.url ?? '/', 'http://fake-google');

  if (req.method === 'GET' && url.pathname === '/health') return send(res, 200, 'ok');
  // Prohlížeč se ptá na ikonu každé stránky; 404 by testy hlásily jako chybu.
  if (req.method === 'GET' && url.pathname === '/favicon.ico') return send(res, 204, '');

  if (req.method === 'GET' && url.pathname === '/authorize') {
    const q = url.searchParams;
    const missing = REQUEST_FIELDS.filter((name) => name !== 'prompt' && !q.get(name));
    if (missing.length > 0 || q.get('response_type') !== 'code' || q.get('code_challenge_method') !== 'S256') {
      return send(res, 400, `invalid_request: ${missing.join(', ') || 'response_type/code_challenge_method'}`, { 'Content-Type': 'text/plain; charset=utf-8' });
    }
    return send(res, 200, chooser(q), { 'Content-Type': 'text/html; charset=utf-8' });
  }

  if (req.method === 'POST' && url.pathname === '/authorize') {
    const f = await form(req);
    const redirectUri = f.get('redirect_uri') ?? '';
    const state = f.get('state') ?? '';
    if (f.get('action') === 'cancel') {
      return send(res, 302, '', { Location: backTo(redirectUri, { error: 'access_denied', state }) });
    }
    const email = (f.get('email') ?? '').trim();
    const code = b64url(randomBytes(24));
    codes.set(code, {
      clientId: f.get('client_id'),
      redirectUri,
      nonce: f.get('nonce'),
      challenge: f.get('code_challenge'),
      identity: {
        sub: (f.get('sub') ?? '').trim() || subjectOf(email),
        email,
        emailVerified: f.get('email_verified') === 'true',
        hd: (f.get('hd') ?? '').trim() || undefined,
      },
      expiresAt: Date.now() + codeLifetimeMs,
    });
    return send(res, 302, '', { Location: backTo(redirectUri, { code, state }) });
  }

  if (req.method === 'POST' && url.pathname === '/token') {
    const f = await form(req);
    const entry = codes.get(f.get('code') ?? '');
    codes.delete(f.get('code') ?? '');
    const verifier = f.get('code_verifier') ?? '';
    const ok =
      entry &&
      entry.expiresAt > Date.now() &&
      f.get('grant_type') === 'authorization_code' &&
      f.get('client_id') === entry.clientId &&
      f.get('redirect_uri') === entry.redirectUri &&
      clientSecret !== '' &&
      f.get('client_secret') === clientSecret &&
      createHash('sha256').update(verifier).digest('base64url') === entry.challenge;
    if (!ok) return json(res, 400, { error: 'invalid_grant', error_description: 'Bad Request' });

    const now = Math.floor(Date.now() / 1000);
    const { identity } = entry;
    const claims = {
      iss: issuer,
      azp: entry.clientId,
      aud: entry.clientId,
      sub: identity.sub,
      email: identity.email,
      email_verified: identity.emailVerified,
      ...(identity.hd ? { hd: identity.hd } : {}),
      nonce: entry.nonce,
      iat: now,
      exp: now + 3600,
    };
    return json(res, 200, { access_token: b64url(randomBytes(24)), expires_in: 3599, token_type: 'Bearer', scope: 'openid email', id_token: idToken(claims) });
  }

  return send(res, 404, 'not found', { 'Content-Type': 'text/plain; charset=utf-8' });
}

createServer((req, res) => {
  handle(req, res).catch(() => send(res, 400, 'bad request'));
}).listen(port, '0.0.0.0', () => console.log(`fake-google na portu ${port}, issuer ${issuer}`));
