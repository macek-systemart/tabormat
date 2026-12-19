import { type APIRequestContext, type APIResponse, request as playwrightRequest } from '@playwright/test';
import * as api from './support/api';
import { querySql } from './support/db';
import { E2E } from './support/env';
import { ensureGoogleSignIn } from './support/google';

// Před prvním testem běhu: organizace instance (nejstarší pořadatel, jehož účet není smazaný) má uložené zásady ochrany osobních
// údajů. Veřejná stránka /zasady-ochrany-osobnich-udaju ukazuje jen uložené zásady (jinak API odpoví 404), a e2e stack pořadatelů
// zakládá spoustu (testy běží paralelně a stack se mezi běhy nemaže), takže nejstarší z nich musí být známý dřív, než se první test
// rozběhne. V prázdném stacku ho založí tento krok (registrace a zásady přes API, jako pořadatel). Ve stacku, jehož nejstarší
// pořadatel zásady nemá (stack z doby před tímto krokem), je uloží za něj: najde ho v databázi a přihlásí se jeho heslem
// (účty testů mají E2E.password). Proti veřejnému demu nedělá nic (tam běží jen read-only smoke).
//
// Pak zajistí neutrální značku: jediná organizace instance je její značkou (název, logo a barvy v rozvržení i v titulku), s více
// organizacemi je značka neutrální („Tabormat“, výchozí zelená). Testy s neutrální značkou počítají (titulky „– Tabormat“, barvy) a stack
// v prázdném stavu má po prvním kroku organizaci jedinou, proto krok založí další, dokud `GET api/system/instance` značku ukazuje.
//
// Nakonec zapne přihlášení rodičů přes Google (klient falešného Googlu stacku, support/google.ts): tlačítko „Pokračovat přes Google“ tak vidí
// všechny specy stejně a flows/google-sign-in ho používá; vypíná ho jen platform-wide spec stránky nastavení a hned ho zase zapne.

const POLICY_API = '/api/legal/privacy-policy';
const INSTANCE_API = '/api/system/instance';

export default async function globalSetup() {
  if (!E2E.isLocal) return;
  const request = await playwrightRequest.newContext();
  try {
    const res = await request.get(`${E2E.apiUrl}${POLICY_API}`).catch((error: Error) => error);
    if (res instanceof Error) {
      // Stack neběží: statický strážce (routes-coverage, projekt meta) ho nepotřebuje a testy, které ho potřebují, selžou samy.
      console.warn(`[global-setup] ${POLICY_API} neodpovídá (${res.message.split('\n')[0]}), zásady organizace instance se nekontrolují`);
      return;
    }
    if (res.status() !== 200) await publishInstancePolicy(request, res);
    await ensureNeutralBrand(request);
    await ensureGoogleSignIn(request);
  } finally {
    await request.dispose();
  }
}

async function publishInstancePolicy(request: APIRequestContext, res: APIResponse) {
  const error = res.status() === 404 ? ((await res.json()) as { error?: string }).error : undefined;
  if (res.status() !== 404 || !error) {
    throw new Error(`${POLICY_API} → HTTP ${res.status()} ${(await res.text()).slice(0, 300)}`);
  }

  if (error === api.INSTANCE_POLICY_ERRORS.notSetUp) {
    const org = await api.registerOrganizer(request);
    await api.setPrivacyPolicy(request, org);
  } else if (error === api.INSTANCE_POLICY_ERRORS.notPublished) {
    const [owner] = await querySql<{ email: string }>(
      `SELECT u."Email" AS email FROM "Organizers" o JOIN "Users" u ON u."Id" = o."UserId"
       WHERE u."DeletedAt" IS NULL ORDER BY o."CreatedAt", o."Id" LIMIT 1`,
    );
    if (!owner) throw new Error(`${POLICY_API} odpověděl „${error}“, ale v databázi žádný pořadatel není`);
    const login = await request.post(`${E2E.apiUrl}/api/auth/login`, { data: { email: owner.email, password: E2E.password } });
    if (login.status() !== 200) {
      throw new Error(
        `organizace instance (${owner.email}) nemá uložené zásady a její heslo není E2E.password; ` +
          'stack s cizími daty smaže `bash tools/e2e-stack.sh down`, další `up` začne s prázdnou databází',
      );
    }
    const session = (await login.json()) as { token: string; refreshToken: string; userId: string; organizerId: string };
    await api.setPrivacyPolicy(request, {
      email: owner.email,
      password: E2E.password,
      token: session.token,
      refreshToken: session.refreshToken,
      userId: session.userId,
      role: 'Organizer',
      organizerId: session.organizerId,
      organizationName: '',
    });
  } else {
    throw new Error(`${POLICY_API} → HTTP 404 s neznámou chybou „${error}“`);
  }

  const after = await request.get(`${E2E.apiUrl}${POLICY_API}`);
  if (after.status() !== 200) throw new Error(`zásady organizace instance se nepodařilo zveřejnit: ${POLICY_API} → HTTP ${after.status()}`);
}

/** Dokud má instance značku (jediná organizace), založí další organizaci; stačí jedna, víc pokusů jen kdyby registrace nedoběhla. */
async function ensureNeutralBrand(request: APIRequestContext) {
  for (let attempt = 0; attempt < 3; attempt++) {
    const res = await request.get(`${E2E.apiUrl}${INSTANCE_API}`);
    if (res.status() !== 200) throw new Error(`${INSTANCE_API} → HTTP ${res.status()} ${(await res.text()).slice(0, 300)}`);
    const { organizationName } = (await res.json()) as { organizationName?: string | null };
    if (!organizationName) return;
    await api.registerOrganizer(request);
  }
  throw new Error(`instance má po třech dalších organizacích pořád značku (${INSTANCE_API} vrací název organizace)`);
}
