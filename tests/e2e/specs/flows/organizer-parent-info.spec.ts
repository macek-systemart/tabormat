import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { allowSandboxFrameNotice } from '../../support/sandboxFrame';
import { captureDownload, toast } from '../../support/ui';

// The parent reads the event's private instructions on a separate tab. One live submission grants access across siblings.

const tab = (page: Page) => page.locator('[data-tab="parent-info"]');
const editor = (page: Page) => tab(page).getByRole('textbox', { name: 'Informace pro rodiče', exact: true });

test.describe('informace pro rodiče u akce', () => {
  test.beforeEach(({ problems }) => allowSandboxFrameNotice(problems));

  test('pořadatel informace uloží a rodič s odeslanou přihláškou je vidí; cizí rodič a anonym ne', async ({ page, request, problems }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const application = await api.seedSubmittedApplication(request, camp);
    const stranger = await api.registerParent(request);
    const text = `Pláštěnka a svačina ${api.uid()}`;
    const parentInfoPath = `/api/Camps/${camp.campId}/parent-info`;

    await test.step('pořadatel napíše a uloží text; záložka je přístupná', async () => {
      await useSession(page, org);
      await page.goto(`/organizer/camps/${camp.campId}?tab=parent-info`);
      await waitForAppReady(page);
      await expect(tab(page).getByRole('heading', { level: 2, name: 'Informace pro rodiče' })).toBeVisible();
      expect(await seriousA11yViolations(page), 'axe-core: záložka Informace pro rodiče').toEqual([]);
      await expectNoHorizontalOverflow(page, 'záložka Informace pro rodiče');

      // Plocha bere psaní až po načtení modulu editoru (dřív by modul napsaný text přepsal).
      await expect(editor(page)).toBeEditable();
      await editor(page).click();
      await page.keyboard.type(text);
      await expect(tab(page).locator('[data-parent-info-unsaved]')).toContainText('Změny zatím nejsou uložené.');
      await tab(page).locator('[data-parent-info-save]').click();
      await expect(toast(page, 'Informace pro rodiče jsou uložené.', 'success')).toBeVisible();
      await expect(tab(page).locator('[data-parent-info-unsaved]')).toHaveText('');
    });

    await test.step('rodič s odeslanou přihláškou čte text jen v záložce „Pokyny pořadatelů“', async () => {
      await useSession(page, application.parent);
      await page.goto(`/parent/applications/${application.applicationId}`);
      await waitForAppReady(page);
      const section = page.locator('[data-event-info]');
      await expect(section).toHaveCount(0);
      await page.getByRole('tab', { name: 'Pokyny pořadatelů' }).click();
      await expect(section.getByRole('heading', { level: 2, name: 'Pokyny pořadatelů' })).toBeVisible();
      await expect(section.frameLocator('[data-event-info-frame]').locator('body')).toContainText(text);
      await expect(section.locator('[data-event-info-frame]'), 'text je v rámu bez skriptů').not.toHaveAttribute('sandbox', /allow-scripts/);
      expect(await seriousA11yViolations(page), 'axe-core: detail přihlášky s informacemi k akci').toEqual([]);
    });

    await test.step('cizí rodič a anonym text nečtou (404 a 401), veřejný detail akce ho nenese', async () => {
      const foreign = await api.call(request, 'GET', parentInfoPath, { session: stranger, expectStatus: 404 });
      expect(foreign.status()).toBe(404);
      const anonymous = await api.call(request, 'GET', parentInfoPath, { expectStatus: 401 });
      expect(anonymous.status()).toBe(401);
      const publicCamp = await (await api.call(request, 'GET', `/api/Camps/${camp.campId}`)).text();
      expect(publicCamp, 'text není součástí veřejného detailu akce').not.toContain(text);
    });
    problems.assertClean();
  });

  test('příloha bez textu: přístup zůstane přes sourozence, po zrušení poslední přihlášky končí', async ({ page, request, problems }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const first = await api.seedSubmittedApplication(request, camp);
    const sibling = await api.seedSubmittedApplication(request, camp, first.parent);
    const info = `/api/Camps/${camp.campId}/parent-info`;
    const file = { name: 'sraz.pdf', mimeType: 'application/pdf', buffer: api.minimalPdf('Sraz u skoly') };
    const instructions = page.getByRole('tab', { name: 'Pokyny pořadatelů' });
    const openOrganizer = async () => {
      await useSession(page, org);
      await page.goto(`/organizer/camps/${camp.campId}?tab=parent-info`);
      await waitForAppReady(page);
    };

    await openOrganizer();
    await tab(page).locator('input[type="file"]').setInputFiles(file);
    await tab(page).locator('[data-parent-info-add]').click();
    await expect(tab(page).locator('[data-parent-info-files]')).toContainText(file.name);
    const { attachments } = (await (await api.call(request, 'GET', info, { session: org })).json()) as { attachments: { id: string }[] };
    expect(attachments).toHaveLength(1);
    const url = `${info}/attachments/${attachments[0].id}`;
    await api.call(request, 'GET', url, { expectStatus: 401 });
    await api.call(request, 'GET', url, { session: await api.registerParent(request), expectStatus: 404 });
    expect(await (await api.call(request, 'GET', `/api/Camps/${camp.campId}`)).text()).not.toContain(file.name);

    await useSession(page, first.parent);
    await page.goto(`/parent/applications/${first.applicationId}?tab=parent-info`);
    await waitForAppReady(page);
    await expect(instructions).toHaveAttribute('aria-selected', 'true');
    await expect(page.locator('[data-parent-info-files]')).toContainText(file.name);
    await expect(page.locator('[data-event-info-frame], [data-parent-info-remove]')).toHaveCount(0);
    await page.locator('[data-cancel-application]').click();
    await page.getByRole('dialog', { name: 'Zrušení přihlášky' }).getByRole('button', { name: 'Ano, zrušit' }).click();
    await expect(toast(page, 'Přihláška byla zrušena.')).toBeVisible();
    await instructions.click();
    const downloaded = await captureDownload(page, '/parent-info/attachments/', () => page.locator('[data-parent-info-download]').click());
    expect(downloaded.body.equals(file.buffer)).toBe(true);
    await expectNoHorizontalOverflow(page, 'pokyny s přílohou');
    expect(await seriousA11yViolations(page), 'axe-core: pokyny s přílohou').toEqual([]);

    await api.call(request, 'POST', `/api/applications/${sibling.applicationId}/cancel`, { session: first.parent });
    await api.call(request, 'GET', info, { session: first.parent, expectStatus: 404 });
    await api.call(request, 'GET', url, { session: first.parent, expectStatus: 404 });
    await page.reload();
    await waitForAppReady(page);
    await expect(page.locator('[data-application-header]')).toBeVisible();
    await expect(instructions).toHaveCount(0);
    await expect(page.locator('[data-parent-info-files]')).toHaveCount(0);

    await openOrganizer();
    await tab(page).locator('[data-parent-info-remove]').click();
    await page.getByRole('dialog', { name: 'Odebrat přílohu' }).locator('[data-confirm]').click();
    await expect(tab(page).locator('[data-parent-info-files]')).toHaveCount(0);
    await api.call(request, 'GET', url, { session: org, expectStatus: 404 });
    problems.assertClean();
  });

  // UX review W7: editor ukazoval seznam bez odrážek a nadpis jako běžný text, takže pořadatel neviděl, co dostane rodič.
  test('editor ukáže seznam s odrážkami a nadpis větší než text', async ({ page, request, problems }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    await api.call(request, 'PUT', `/api/Camps/${camp.campId}/parent-info`, {
      session: org,
      data: { html: '<h2>Co s sebou</h2><ul><li>Pláštěnka</li></ul><ol><li>Sraz</li></ol><p>Sraz v 9:00 u nádraží.</p>' },
    });

    await useSession(page, org);
    await page.goto(`/organizer/camps/${camp.campId}?tab=parent-info`);
    await waitForAppReady(page);
    await expect(editor(page).locator('ul > li')).toHaveText('Pláštěnka');
    const style = (selector: string, property: 'listStyleType' | 'fontSize') =>
      editor(page).locator(selector).first().evaluate((el, p) => getComputedStyle(el)[p], property);
    expect(await style('ul', 'listStyleType')).toBe('disc');
    expect(await style('ol', 'listStyleType')).toBe('decimal');
    expect(parseFloat(await style('h2', 'fontSize'))).toBeGreaterThan(parseFloat(await style('p', 'fontSize')));
    problems.assertClean();
  });

  test('rodič, který přihlášku jen rozpracoval, informace nevidí', async ({ page, request, problems }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const parent = await api.registerParent(request);
    const draftId = await api.createApplication(request, parent, camp.campId);
    const text = `Jen pro odeslané ${api.uid()}`;
    await api.call(request, 'PUT', `/api/Camps/${camp.campId}/parent-info`, { session: org, data: { html: `<p>${text}</p>` } });

    await useSession(page, parent);
    await page.goto(`/parent/applications/${draftId}?tab=parent-info`);
    await waitForAppReady(page);

    await expect(page.locator('[data-application-header]')).toBeVisible();
    await expect(page.getByRole('tab', { name: 'Pokyny pořadatelů' })).toHaveCount(0);
    await expect(page.locator('[data-event-info]'), 'koncept přihlášky informace k akci nečte').toHaveCount(0);
    expect(await page.content()).not.toContain(text);
    problems.assertClean();
  });
});
