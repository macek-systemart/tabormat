import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import type { ProblemWatcher } from '../../support/problems';
import { horizontalOverflow } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { fillChild, fillGuardian, next } from '../../support/wizard';

// Zásady ochrany osobních údajů: veřejná stránka ukáže zásady, které uložila organizace, jež instanci provozuje (správce osobních
// údajů); Tabormat žádné vlastní znění nedodává. Odkaz na ni je v patičce veřejných stránek a zásady pořadatele akce
// rodič čte v průvodci přihláškou. Autor softwaru v textech není. Která organizace instanci provozuje (nejstarší, jejíž účet není
// smazaný) a že bez uložených zásad API odpoví 404, rozhodují integrační testy (InstancePrivacyPolicyTests); e2e stack má organizací
// víc, proto test porovnává stránku s odpovědí API, kterou stránka sama dostala. Uložené zásady organizace instance zajistí
// global-setup.ts; stavy „nezveřejnila“ a „není nastavená“ test podstrčí odpovědí API.

/** Autor softwaru podle řádku „Copyright (c) <rok> <jméno>“ v LICENSE repozitáře: v textech instance se neobjeví. */
const SOFTWARE_AUTHOR = (() => {
  const license = readFileSync(join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..', '..', 'LICENSE'), 'utf8');
  const holder = /^Copyright \(c\) \d{4}(?:-\d{4})? (.+)$/m.exec(license)?.[1].trim();
  if (!holder) throw new Error('LICENSE neuvádí autora (řádek „Copyright (c) <rok> <jméno>“).');
  return holder;
})();

const POLICY_API = '/api/legal/privacy-policy';
/** Požadavek stránky na zásady: generovaný klient píše cestu podle kontraktu (`api/Legal/…`), routování API velikost písmen nerozlišuje. */
const POLICY_REQUEST = /\/api\/legal\/privacy-policy$/i;

interface InstancePolicy {
  organizationName: string;
  content: string;
  version: number;
  updatedAt: string;
}

/** Odpověď API instance, ve které organizace zásady neuložila nebo ještě žádná není (e2e stack má organizaci se zásadami). */
async function answerNotFound(page: Page, problems: ProblemWatcher, error: string) {
  problems.allowStatus(POLICY_API, 404);
  await page.route(POLICY_REQUEST, (route) =>
    route.fulfill({ status: 404, contentType: 'application/json', body: JSON.stringify({ error }) }),
  );
}

test('veřejná stránka zásad ukáže uložené zásady organizace, která instanci provozuje', async ({ page, problems }) => {
  const answered = page.waitForResponse((r) => POLICY_REQUEST.test(r.url()) && r.request().method() === 'GET');
  await page.goto('/zasady-ochrany-osobnich-udaju');
  const res = await answered;
  expect(res.status(), 'organizace instance má zásady uložené (global-setup.ts)').toBe(200);
  const policy = (await res.json()) as InstancePolicy;
  expect(policy.content.length).toBeGreaterThan(100);
  expect(policy.version, 'jen uložené zásady mají verzi').toBeGreaterThanOrEqual(1);
  expect(Object.keys(policy).sort()).toEqual(['content', 'organizationName', 'registrationNotice', 'registrationNoticeVersion', 'updatedAt', 'version']);

  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: 'Zásady ochrany osobních údajů' })).toBeVisible();
  const controller = page.locator('[data-policy-controller]');
  await expect(controller).toContainText(`Správce osobních údajů: ${policy.organizationName}`);
  await expect(controller).toContainText(`Verze ${policy.version}`);
  await expect(controller).toContainText('Aktualizováno');
  // Text je celý, jak ho pořadatel uložil (zalomení řádků zůstávají).
  const content = page.locator('[data-policy-content]');
  await expect(content).toHaveText(policy.content);
  await expect(content).toHaveCSS('white-space', 'pre-wrap');
  // Odstavec zalamuje šířka obrazovky a dlouhé slovo (adresa) se zalomí: stránka nepřeteče ani na mobilu.
  await expect(content).toHaveCSS('overflow-wrap', 'break-word');
  // I na šířce telefonu (projekt mobile-dark flows nespouští).
  const viewport = page.viewportSize()!;
  for (const width of [viewport.width, 390]) {
    await page.setViewportSize({ width, height: viewport.height });
    const overflow = await horizontalOverflow(page);
    expect(overflow.scrollWidth, `stránka zásad přetéká na šířce ${width} px (${overflow.offenders.join(', ')})`).toBeLessThanOrEqual(overflow.viewportWidth + 1);
  }
  await page.setViewportSize(viewport);
  await expect(page.locator('[data-instance-not-set-up]')).toHaveCount(0);
  await expect(page.locator('[data-policy-not-published]')).toHaveCount(0);
  const body = page.locator('body');
  await expect(body).not.toContainText(SOFTWARE_AUTHOR, { ignoreCase: true });
  await expect(body).not.toContainText(SOFTWARE_AUTHOR.split(/\s+/).at(-1)!, { ignoreCase: true });
  problems.assertClean();
});

test('organizace bez uložených zásad: stránka řekne, že je zatím nezveřejnila', async ({ page, problems }) => {
  await answerNotFound(page, problems, api.INSTANCE_POLICY_ERRORS.notPublished);
  await page.goto('/zasady-ochrany-osobnich-udaju');
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: 'Zásady ochrany osobních údajů' })).toBeVisible();
  const notPublished = page.locator('[data-policy-not-published]');
  await expect(notPublished.getByRole('heading', { level: 2, name: 'Zásady zatím nejsou zveřejněné' })).toBeVisible();
  await expect(notPublished).toContainText('zatím nezveřejnila');
  await expect(page.locator('[data-policy-content]')).toHaveCount(0);
  await expect(page.locator('[data-policy-controller]')).toHaveCount(0);
  await expect(page.locator('[data-instance-not-set-up]')).toHaveCount(0);
  await expect(page.getByText('Nepodařilo se načíst zásady ochrany osobních údajů.'), 'nezveřejněné zásady nejsou chyba načtení').toHaveCount(0);
  problems.assertClean();
});

test('instance bez organizace: stránka zásad řekne, že instance ještě není nastavená', async ({ page, problems }) => {
  await answerNotFound(page, problems, api.INSTANCE_POLICY_ERRORS.notSetUp);
  await page.goto('/zasady-ochrany-osobnich-udaju');
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: 'Zásady ochrany osobních údajů' })).toBeVisible();
  const notSetUp = page.locator('[data-instance-not-set-up]');
  await expect(notSetUp.getByRole('heading', { level: 2, name: 'Instalace ještě není nastavená' })).toBeVisible();
  await expect(page.locator('[data-policy-content]')).toHaveCount(0);
  await expect(page.locator('[data-policy-not-published]')).toHaveCount(0);
  await expect(page.locator('[data-policy-controller]')).toHaveCount(0);
  await expect(page.getByText('Nepodařilo se načíst zásady ochrany osobních údajů.'), 'chybějící organizace není chyba načtení').toHaveCount(0);
  problems.assertClean();
});

test('odkaz v patičce veřejných stránek vede na zásady ochrany osobních údajů', async ({ page, problems }) => {
  await page.goto('/');
  await waitForAppReady(page);
  const footer = page.locator('[data-legal-footer]');
  // Zásady organizace a pod nimi údaje softwaru (verze, MIT a podpora projektu, flows/about).
  await expect(footer.getByRole('link', { name: 'Zásady ochrany osobních údajů' })).toHaveCount(1);
  await expect(footer.locator('[data-app-info-footer]')).toHaveCount(1);
  await expect(footer.getByRole('link')).toHaveCount(4);
  await footer.getByRole('link', { name: 'Zásady ochrany osobních údajů' }).click();
  await expect(page).toHaveURL(/\/zasady-ochrany-osobnich-udaju$/);
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: 'Zásady ochrany osobních údajů' })).toBeVisible();
  await expect(page.locator('[data-policy-content]')).toBeVisible();
  problems.assertClean();
});

test('průvodce přihláškou: zásady OÚ a texty souhlasů pořadatele, na zásady platformy souhlas nevede', async ({ page, problems, request, world }) => {
  const parent = await api.registerParent(request);
  const policy = await (await api.call(request, 'GET', `/api/camps/${world.camp.campId}/privacy-policy`)).json();
  expect(policy.organizerName).toBe(world.organizer.organizationName);

  await useSession(page, parent);
  await page.goto(`/parent/camps/${world.camp.campId}/apply`);
  await waitForAppReady(page);
  await fillChild(page, api.newChild());
  await next(page);
  await fillGuardian(page, parent);
  await next(page);
  await page.locator(`article[data-custom-field-id="${world.camp.tshirtField.id}"]`).first().getByLabel(/^Velikost trička/).selectOption('M');
  await next(page);

  await expect(page.getByRole('heading', { level: 1, name: 'Souhlasy' })).toBeVisible();
  await page.locator('[data-show-privacy-policy]').click();
  const modal = page.getByRole('dialog', { name: 'Celé znění souhlasu' });
  await expect(modal.locator('[data-consent-document]')).toContainText('zásady verze');
  // Zásady jsou celý text, který pořadatel uložil (ve světě e2e smyšlený, api.E2E_LEGAL).
  await expect(modal.locator('[data-consent-full-text]')).toHaveText(api.E2E_LEGAL.privacyPolicy);
  await modal.getByRole('button', { name: 'Zavřít' }).last().click();
  await expect(modal).toBeHidden();

  // Souhlasy jsou jen tři (zpracování, podmínky, zásady pořadatele) a žádný z nich neodkazuje na zásady platformy. Zpracování a zásady
  // nesou texty pořadatele, Tabormat žádné vlastní znění nedodává.
  const consents = page.locator('[data-step="consents"]');
  await expect(consents.getByRole('checkbox')).toHaveCount(3);
  await expect(consents.locator('[data-consent-processing]')).toContainText(api.E2E_LEGAL.dataProcessing);
  await expect(consents.locator('[data-consent-organizer-privacy]')).toContainText(api.E2E_LEGAL.privacyPolicyConsent);
  await expect(consents.locator('[data-consent-platform-privacy]')).toHaveCount(0);
  await expect(consents.locator('a[href="/zasady-ochrany-osobnich-udaju"]')).toHaveCount(0);
  await expect(consents).not.toContainText('platform');
  problems.assertClean();
});
