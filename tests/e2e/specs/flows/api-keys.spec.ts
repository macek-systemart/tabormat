import type { APIRequestContext, APIResponse } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { E2E } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { waitForMailWithSubject } from '../../support/mailpit';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';

// REST API s klíčem: pořadatel klíč založí na stránce REST API (heslo, ukáže se jednou), program s ním čte a zapisuje tytéž endpointy jako aplikace
// a po odvolání dostane 401. Co klíč nesmí, citlivé údaje a limity prověřují integrační testy na všech operacích.

test.use({ permissions: ['clipboard-read', 'clipboard-write'] });

/** Volání cizího programu: jen klíč v hlavičce, žádná relace prohlížeče. */
function withKey(request: APIRequestContext, key: string, method: 'GET' | 'POST', path: string, data?: unknown): Promise<APIResponse> {
  return request.fetch(`${E2E.apiUrl}${path}`, { method, headers: { Authorization: `Bearer ${key}` }, data });
}

test.describe('REST API s klíčem', () => {
  test('klíč pro zápis založí akci a vystaví fakturu, po odvolání neplatí', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const { applicationId, child } = await api.seedSubmittedApplication(request, camp);
    await api.setApplicationStatus(request, org, applicationId, 'Approved');
    const name = api.e2eName('Účetní program');

    await useSession(page, org);
    await page.goto('/organizer/api');
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: 'REST API' })).toBeVisible();
    const form = page.locator('[data-api-key-form]');
    const create = form.getByRole('button', { name: 'Založit klíč' });

    await test.step('prázdný formulář nejde odeslat; stránka je přístupná a bez vodorovného posuvu', async () => {
      await expect(create).toBeDisabled();
      await expect(page.locator('[data-api-keys-empty]')).toBeVisible();
      await expect(page.locator('[data-api-example]').first()).toContainText(`/api/organizers/${org.organizerId}/camps`);
      expect(await seriousA11yViolations(page), 'axe-core: REST API').toEqual([]);
      await expectNoHorizontalOverflow(page, 'REST API');
    });

    await form.getByLabel(/^Název klíče/).fill(name);
    await form.getByRole('radio', { name: /^Čtení i zápis/ }).check();

    await test.step('špatné heslo: hláška serveru, žádný klíč', async () => {
      problems.allowStatus('/api/api-keys', 400); // záměrně špatné heslo
      await form.getByLabel(/^Vaše heslo/).fill('Spatne-Heslo-123!');
      await create.click();
      await expect(page.locator('[data-api-key-error]')).toContainText('Heslo je nesprávné.');
    });

    const key = await test.step('správné heslo: klíč se ukáže jednou a jde zkopírovat', async () => {
      await form.getByLabel(/^Vaše heslo/).fill(E2E.password);
      await create.click();
      const created = page.locator('[data-api-key-created]');
      await expect(created.getByRole('heading', { level: 2 })).toBeFocused();
      const secret = (await created.locator('[data-copy-text]').innerText()).trim();
      expect(secret).toMatch(/^tbm_/);
      await created.getByRole('button', { name: 'Kopírovat klíč' }).click();
      expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(secret);
      expect(await seriousA11yViolations(page), 'axe-core: založený klíč').toEqual([]);
      await page.setViewportSize({ width: 390, height: 844 });
      await expectNoHorizontalOverflow(page, 'založený klíč na telefonu');
      await page.setViewportSize({ width: 1440, height: 900 });

      await created.getByRole('button', { name: 'Klíč mám uložený' }).click();
      await expect(page.getByText(secret)).toHaveCount(0);
      await page.reload();
      await waitForAppReady(page);
      await expect(page.locator('[data-api-key]').filter({ hasText: name })).toContainText('zatím nepoužit');
      await expect(page.getByText(secret)).toHaveCount(0);
      return secret;
    });

    await test.step('o novém klíči přijde e-mail bez klíče', async () => {
      const mail = await waitForMailWithSubject(request, org.email, 'klíč');
      expect(mail.HTML).toContain(name);
      expect(mail.HTML).not.toContain(key);
    });

    await test.step('program klíčem založí akci a vystaví fakturu; citlivé údaje nedostane a řekne to', async () => {
      const me = await withKey(request, key, 'GET', '/api/auth/me');
      expect((await me.json()).organizerId).toBe(org.organizerId);

      const start = new Date(Date.now() + 120 * 86_400_000).toISOString();
      const end = new Date(Date.now() + 125 * 86_400_000).toISOString();
      const campName = api.e2eName('Akce z programu');
      const made = await withKey(request, key, 'POST', '/api/camps', { name: campName, startDate: start, endDate: end, capacity: 20, price: 3500 });
      expect(made.status(), await made.text()).toBe(201);
      const camps = await (await withKey(request, key, 'GET', `/api/organizers/${org.organizerId}/camps?pageSize=100`)).text();
      expect(camps).toContain(campName);

      const invoice = await withKey(request, key, 'POST', `/api/applications/${applicationId}/invoices/generate`, {});
      expect(invoice.ok(), await invoice.text()).toBe(true);
      expect((await invoice.json()).invoiceNumber).toBeTruthy();

      const childInfo = await (await withKey(request, key, 'GET', `/api/applications/${applicationId}/child`)).json();
      expect(childInfo.lastName).toBe(child.lastName);
      expect(childInfo.hiddenFields).toContain('birthNumber');
      expect(childInfo).not.toHaveProperty('birthNumber');
    });

    await test.step('správu klíčů ani AI aplikace klíč neotevře', async () => {
      expect((await withKey(request, key, 'GET', '/api/api-keys')).status()).toBe(403);
      expect((await withKey(request, key, 'POST', '/mcp', { jsonrpc: '2.0', id: 1, method: 'tools/list' })).status()).toBe(401);
    });

    await test.step('odvolání: klíč zmizí ze seznamu a program dostane 401', async () => {
      await page.reload();
      await waitForAppReady(page);
      const row = page.locator('[data-api-key]').filter({ hasText: name });
      await expect(row).toContainText('naposledy použit');
      await row.getByRole('button', { name: `Odvolat klíč ${name}` }).click();
      await page.getByRole('dialog').getByRole('button', { name: 'Odvolat' }).click();
      await expect(toast(page, /je odvolaný/, 'success')).toBeVisible();
      await expect(page.locator('[data-api-key]')).toHaveCount(0);
      expect((await withKey(request, key, 'GET', '/api/auth/me')).status()).toBe(401);
    });

    problems.assertClean();
  });
});
