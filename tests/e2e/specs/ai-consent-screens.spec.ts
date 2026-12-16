import { mkdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import type { Page } from '@playwright/test';
import { uid } from '../support/api';
import { useSession } from '../support/auth';
import { execSql } from '../support/db';
import { expect, test } from '../support/fixtures';
import { consentPage, createConsentRequest, openConsent, READ_SCOPE, useFakeAttention, WRITE_SCOPE } from '../support/oauth';
import { horizontalOverflow, seriousA11yViolations } from '../support/quality';
import { waitForAppReady } from '../support/ready';

// Obrazovky stránky souhlasu s připojením AI aplikace (/pripojeni-ai, D-108, D-118, D-119) v obou viewportech matice (desktop-light, mobile-dark;
// desktop světlý, mobil tmavý): každá varianta žádosti, kterou API umí poslat. Samotnou routu bez žádosti pokrývá specs/screens.spec.ts, celý tok
// (souhlas, návrat do aplikace, odpojení) flows/ai-connection. Na každé obrazovce: čistá konzole a síť, žádné vážné porušení WCAG 2.1 AA,
// žádné vodorovné přetečení, screenshot do artifacts/e2e/<projekt>/ai-consent-<varianta>.png (gitignored).

const ARTIFACTS = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..', 'artifacts', 'e2e');

const PHISHING_SENTENCE = 'Schvalte jen připojení, které jste právě sami začali v aplikaci Claude, ChatGPT nebo jiné. Pokud vám odkaz na tuto stránku někdo poslal, připojení zamítněte: k vašim údajům by se mohl dostat on, i když je aplikace ověřená.';
const VENDOR_CALLBACK = 'https://claude.ai/api/mcp/auth_callback';
// Jméno o 100 znacích bez mezer: tolik API ještě uloží.
const LONG_NAME = `e2e-${'W'.repeat(96)}`;

interface Variant {
  key: string;
  title: string;
  role: 'parent' | 'organizer';
  name: string;
  redirectUri?: string;
  scope: string;
  check: (page: Page) => Promise<void>;
}

const VARIANTS: Variant[] = [
  {
    key: 'read-only',
    title: 'aplikace žádá jen čtení (rodič)',
    role: 'parent',
    name: `e2e-Nástroj ${uid()}`,
    scope: READ_SCOPE,
    check: async (page) => {
      await expect(page.locator('[data-access-fixed="Read"]'), 'žádost jen o čtení to říká větou').toContainText('jen o čtení');
      await expect(page.locator('[data-access-choice]'), 'žádost jen o čtení nenabízí volbu').toHaveCount(0);
      await expect(page.locator('[data-unverified-badge]')).toContainText('Neověřená aplikace');
      await expect(page.locator('[data-client-origin]')).toContainText('zaregistrovala sama');
      await expect(page.locator('[data-redirect-host]')).toContainText(/tento počítač \(localhost\)/);
      await expect(page.locator('[data-account-role]')).toHaveText('rodič');
      await expect(page.locator('[data-vendor-name-warning]')).toHaveCount(0);
      await expect(page.locator('[data-consent-actions]')).toHaveAttribute('data-consent-actions', 'approve-first');
      await expect(page.locator('[data-primary-action]')).toHaveText('Schválit připojení');
    },
  },
  {
    key: 'read-write',
    title: 'aplikace žádá čtení i zápis, výchozí je čtení (pořadatel)',
    role: 'organizer',
    name: `e2e-Nástroj ${uid()}`,
    scope: `${READ_SCOPE} ${WRITE_SCOPE}`,
    check: async (page) => {
      await expect(page.locator('[data-access-choice]')).toBeVisible();
      await expect(page.locator('[data-access-option="Read"]'), 'výchozí je vždy jen čtení').toBeChecked();
      await expect(page.locator('[data-access-option="Write"]')).not.toBeChecked();
      await expect(page.locator('[data-account-role]')).toHaveText('pořadatel');
      await page.locator('[data-access-option="Write"]').check();
      await expect(page.locator('[data-access-option="Write"]')).toBeChecked();
      await expect(page.locator('[data-access-option="Read"]')).not.toBeChecked();
    },
  },
  {
    key: 'vendor-name',
    title: 'neověřená aplikace se jmenuje jako výrobce, vrací se na tento počítač (pořadatel)',
    role: 'organizer',
    name: `Claude Code e2e ${uid()}`,
    scope: READ_SCOPE,
    check: async (page) => {
      await expect(page.locator('[data-vendor-name-warning]')).toContainText('se jmenuje jako známý výrobce');
      await expect(page.locator('[data-vendor-name-warning]')).toContainText('právě sami spustili');
      await expect(page.locator('[data-consent-actions]')).toHaveAttribute('data-consent-actions', 'deny-first');
      await expect(page.locator('[data-primary-action]'), 'hlavní tlačítko je Zamítnout').toHaveText('Zamítnout');
      await expect(page.locator('[data-approve]')).toHaveText('Přesto schválit');
      await expect(page.locator('[data-account-role]')).toHaveText('pořadatel');
    },
  },
  {
    key: 'homoglyph',
    title: 'jméno výrobce napsané písmenem jiné abecedy (cyrilské а)',
    role: 'parent',
    name: `Clаude e2e ${uid()}`,
    scope: READ_SCOPE,
    check: async (page) => {
      await expect(page.locator('[data-vendor-name-warning]'), 'cyrilské а v „Clаude“ je pořád jméno výrobce').toBeVisible();
      await expect(page.locator('[data-primary-action]')).toHaveText('Zamítnout');
    },
  },
  {
    key: 'long-name',
    title: 'jméno aplikace o 100 znacích bez mezer se zalomí (rodič)',
    role: 'parent',
    name: LONG_NAME,
    scope: READ_SCOPE,
    check: async (page) => {
      await expect(page.locator('[data-client-name]'), 'řádek Aplikace jmenuje celé jméno').toHaveText(LONG_NAME);
      await expect(page.locator('[data-client-name-short]'), 'věta nese prvních 40 znaků a „…“').toHaveText(`${LONG_NAME.slice(0, 40)}…`);
      await expect(page.locator('[data-unverified-badge]')).toBeVisible();
    },
  },
  {
    key: 'vendor-callback',
    title: 'aplikace s jménem Claude, jejíž kód míří na callback výrobce, se za výrobce nevydává',
    role: 'parent',
    name: 'Claude',
    redirectUri: VENDOR_CALLBACK,
    scope: READ_SCOPE,
    check: async (page) => {
      await expect(page.locator('[data-vendor-name-warning]'), 'klient s callbackem claude.ai není podvrh jména').toHaveCount(0);
      await expect(page.locator('[data-unverified-badge]'), 'ale ověřený výrobce to taky není: klient z DCR je neověřený vždy').toBeVisible();
      await expect(page.locator('[data-redirect-host]')).toHaveText('claude.ai');
      await expect(page.locator('[data-consent-actions]')).toHaveAttribute('data-consent-actions', 'approve-first');
    },
  },
];

for (const variant of VARIANTS) {
  test(`souhlas s připojením AI: ${variant.title}`, async ({ page, request, world, problems }, testInfo) => {
    const pending = await createConsentRequest(request, { name: variant.name, redirectUri: variant.redirectUri, scope: variant.scope });
    await useSession(page, await world.session(variant.role));
    await openConsent(page, pending.requestId);

    // Obsah stránky je stejný v každém viewportu a tématu: kdo žádá, kam se vrátíte, jaký účet, věta proti phishingu, co AI nikdy neuvidí.
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Připojení AI aplikace');
    await expect(page.locator('[data-client-name]')).toHaveText(variant.name);
    await expect(page.locator('[data-phishing-warning]')).toContainText(PHISHING_SENTENCE);
    await expect(page.locator('[data-account]')).toContainText(`@tabormat.test`);
    await expect(page.locator('[data-consent-never]')).toContainText('rodná čísla');
    await expect(page.locator('[data-consent-validity]')).toContainText(/Žádost platí do \d{2}:\d{2} \(ještě \d+ minut/);
    await expect(page.locator('[data-deny]')).toBeEnabled();
    await expect(page.locator('[data-approve]')).toBeEnabled();
    await variant.check(page);

    // Id žádosti není v adrese ani po načtení stránky (fragment odebral skript před startem aplikace).
    expect(page.url(), 'id žádosti zmizelo z adresy').not.toContain(pending.requestId);
    expect(new URL(page.url()).hash).toBe('');

    const a11y = await seriousA11yViolations(page);
    expect.soft(a11y, 'axe-core: porušení WCAG 2.1 A/AA s dopadem serious/critical').toEqual([]);

    const overflow = await horizontalOverflow(page);
    expect
      .soft(
        overflow.scrollWidth,
        `vodorovné přetečení stránky (obsah ${overflow.scrollWidth} px > viewport ${overflow.viewportWidth} px); přesahují: ${overflow.offenders.join(', ')}`,
      )
      .toBeLessThanOrEqual(overflow.viewportWidth + 1);

    const dir = join(ARTIFACTS, testInfo.project.name);
    mkdirSync(dir, { recursive: true });
    await page.screenshot({ path: join(dir, `ai-consent-${variant.key}.png`), fullPage: true });

    problems.assertClean();
  });
}

// Matice výše fotí až stav `ready`. Dokud strážce pozornosti (D-119) drží tlačítka, nesmí stránka přijít o prvek, na který jde fokus: tlačítka jsou jen
// `aria-disabled`, jinak axe hlásí `scrollable-region-focusable` u posuvného kontejneru AppShell (B-402).
test('souhlas s připojením AI: stav čekání na pozornost nemá vážné porušení WCAG', async ({ page, request, world, problems }) => {
  const pending = await createConsentRequest(request, { name: `e2e-Nástroj ${uid()}`, scope: READ_SCOPE });
  await useSession(page, await world.session('parent'));
  await useFakeAttention(page, false);
  await openConsent(page, pending.requestId);

  await expect(page.locator('[data-consent-actions]')).toHaveAttribute('data-decisions', 'waiting');
  const a11y = await seriousA11yViolations(page);
  expect(a11y, 'axe-core ve stavu čekání: porušení WCAG 2.1 A/AA s dopadem serious/critical').toEqual([]);
  problems.assertClean();
});

test('souhlas s připojením AI: žádost, která vypršela, to řekne a nabídne návod', async ({ page, request, world, problems }, testInfo) => {
  const pending = await createConsentRequest(request, { name: `e2e-Nástroj ${uid()}`, scope: READ_SCOPE });
  // Čas žádosti nejde z prohlížeče urychlit: platnost se přepíše v databázi e2e stacku, na řádku, který si test sám založil.
  const expired = await execSql('UPDATE "OAuthAuthorizationRequests" SET "ExpiresAt" = $1 WHERE "ClientId" = $2', [
    new Date(Date.now() - 60_000).toISOString(),
    pending.client.clientId,
  ]);
  expect(expired, 'žádost tohoto testu v databázi').toBe(1);

  // API na vypršelou žádost odpovídá 404 (stejně jako na rozhodnutou a neznámou) a stránka z toho udělá větu, ne chybu.
  problems.allowStatus('/api/oauth/requests/', 404);
  await useSession(page, await world.session('parent'));
  await page.goto(`/pripojeni-ai#request=${pending.requestId}`);
  await waitForAppReady(page);

  await expect(consentPage(page)).toHaveAttribute('data-consent-state', 'gone');
  await expect(page.locator('[data-consent-gone]')).toContainText('Žádost o připojení už neplatí');
  await expect(page.locator('[data-consent-gone]').getByRole('link', { name: 'Návod na připojení' })).toHaveAttribute('href', '/ai-asistent');
  await expect(page.locator('[data-approve]'), 'vypršelou žádost nejde schválit').toHaveCount(0);

  const a11y = await seriousA11yViolations(page);
  expect.soft(a11y, 'axe-core: porušení WCAG 2.1 A/AA s dopadem serious/critical').toEqual([]);
  const overflow = await horizontalOverflow(page);
  expect.soft(overflow.scrollWidth, `vodorovné přetečení stránky; přesahují: ${overflow.offenders.join(', ')}`).toBeLessThanOrEqual(overflow.viewportWidth + 1);

  const dir = join(ARTIFACTS, testInfo.project.name);
  mkdirSync(dir, { recursive: true });
  await page.screenshot({ path: join(dir, 'ai-consent-gone.png'), fullPage: true });

  problems.assertClean();
});
