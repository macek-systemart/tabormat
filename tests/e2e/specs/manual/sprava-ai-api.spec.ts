import { expect, test } from '@playwright/test';
import { registerOrganizer } from '../../support/api';
import { E2E } from '../../support/env';
import { shot } from '../../support/manual';
import { onPicture, openMain, SAMPLE } from '../../support/manualMain';
import { blur } from '../../support/manualOrganizer';
import { connectViaApi, createConsentRequest, openConsent, READ_SCOPE, WRITE_SCOPE } from '../../support/oauth';
import { waitForAppReady } from '../../support/ready';

// AI asistent i klíče API jsou v demu vypnuté. Nastavení AI platí pro celou instanci stacku, scénář proto nic nepřepíná: dialog jen otevře a zavře.

const SERVER = { [E2E.baseUrl]: 'https://vase-domena.cz', 'localhost:15081': 'vase-domena.cz' };

test('AI asistent: připojení, souhlas a nastavení', async ({ page, request }) => {
  const organizer = await registerOrganizer(request, { organizationName: SAMPLE.organization });
  await page.setViewportSize({ width: 1200, height: 900 });
  await openMain(page, '/ai-asistent', organizer);
  await onPicture(page, SERVER);
  await shot(page, 'sprava-ai', { mark: page.locator('[data-add-to-claude]') });

  const pending = await createConsentRequest(request, { name: 'Claude Code', redirectUri: 'http://localhost:53682/callback', scope: `${READ_SCOPE} ${WRITE_SCOPE}` });
  await page.setViewportSize({ width: 1200, height: 1700 });
  await openConsent(page, pending.requestId);
  await onPicture(page, { [organizer.email]: SAMPLE.organizer });
  await shot(page, 'sprava-ai-souhlas', { of: page.locator('[data-consent-who]') });
  await shot(page, 'sprava-ai-pristup', { of: page.locator('[data-consent-access]') });

  await connectViaApi(request, organizer, 'Claude Code');
  await page.setViewportSize({ width: 1200, height: 900 });
  await openMain(page, '/ai-asistent');
  const apps = page.locator('[data-connected-apps]');
  await shot(page, 'sprava-ai-aplikace', { of: apps, mark: apps.locator('[data-disconnect]') });

  await openMain(page, '/ai-asistent/nastroje');
  await shot(page, 'sprava-ai-nastroje');
  const all = page.locator('[data-all-data-card]');
  await all.locator('label').filter({ hasText: 'Povolit AI přístup ke všem údajům' }).click();
  await shot(page, 'sprava-ai-vsechny-udaje', { of: page.locator('[data-modal-panel]') });
  await page.getByRole('dialog').getByRole('button', { name: 'Zrušit' }).click();
  const tools = page.locator('[data-tool-group]').first();
  await shot(page, 'sprava-ai-seznam-nastroju', { of: tools });
});

test('REST API: klíč', async ({ page, request }) => {
  const organizer = await registerOrganizer(request, { organizationName: SAMPLE.organization });
  await page.setViewportSize({ width: 1200, height: 1000 });
  await openMain(page, '/organizer/api', organizer);
  const form = page.locator('[data-api-key-form]');
  await form.getByLabel(/^Název klíče/).fill('Účetní program');
  await form.getByLabel(/^Vaše heslo/).fill(E2E.password);
  await blur(page);
  await shot(page, 'sprava-api-novy-klic', { of: page.locator('[data-api-key-new]'), mark: page.locator('[data-api-key-create]') });

  await page.locator('[data-api-key-create]').click();
  const created = page.locator('[data-api-key-created]');
  await expect(created).toBeVisible();
  const secret = (await created.locator('[data-copy-text]').innerText()).trim();
  await blur(page);
  await onPicture(page, { [secret]: 'tbm_ukazkovy-klic-na-obrazku-neplati' });
  await shot(page, 'sprava-api-klic', { of: created, mark: created.getByRole('button', { name: 'Kopírovat klíč' }) });

  await page.locator('[data-api-key-dismiss]').click();
  await waitForAppReady(page);
  const list = page.locator('[data-api-keys]');
  await shot(page, 'sprava-api-klice', { of: list, mark: list.getByRole('button', { name: /^Odvolat klíč/ }) });
});
