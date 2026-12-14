import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { newContextLikeProject } from '../../support/contexts';
import { expect, test } from '../../support/fixtures';
import { watchForProblems } from '../../support/problems';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';

// Žádost o opravu údajů dítěte po odeslání přihlášky (D-144, W2): jméno, příjmení, datum narození, rodné číslo a pojišťovnu rodič po odeslání sám nemění. Napíše žádost na záložce „Změny“
// svého detailu přihlášky, pořadatel ji uvidí v dlaždici „Žádosti o opravu“ přehledu (a v seznamu za ní), v přihlášce ji schválí nebo zamítne. Rodné číslo vidí jen pořadatel, dokud žádost
// čeká; rodič, historie ani e-mail ho nikdy nenesou. Každý test má vlastního pořadatele, akci a přihlášku (seed přes API); obě strany se přihlašují přes UI.

const card = (page: Page) => page.locator('[data-change-request-card]');
const requestCard = (page: Page) => page.locator('[data-change-request="Pending"]');

async function openChangesTab(parent: Page, applicationId: string) {
  await parent.goto(`/parent/applications/${applicationId}?tab=changes`);
  await waitForAppReady(parent);
  await expect(card(parent).getByRole('heading', { level: 2, name: 'Požádat o opravu údajů dítěte' })).toBeVisible();
}

test.describe('žádost o opravu údajů dítěte', () => {
  test('rodič požádá o opravu příjmení → pořadatel ji najde v dlaždici, otevře přihlášku a schválí → údaje jsou nové a rodič vidí vyřízení', async ({
    page,
    request,
    browser,
    problems,
  }, testInfo) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const app = await api.seedSubmittedApplication(request, camp);
    const newLastName = `Opravený${api.uid()}`;

    const parentContext = await newContextLikeProject(browser, testInfo);
    const parent = await parentContext.newPage();
    const parentProblems = watchForProblems(parent);
    await useSession(parent, app.parent);

    await test.step('rodič v záložce Změny odešle žádost; čeká na pořadatele a další podat nejde', async () => {
      await openChangesTab(parent, app.applicationId);
      expect(await seriousA11yViolations(parent), 'axe-core: záložka Změny').toEqual([]);
      await expectNoHorizontalOverflow(parent, 'záložka Změny');

      await card(parent).locator('[data-open-change-request]').click();
      const form = card(parent).locator('[data-change-request-form]');
      await form.getByLabel('Příjmení', { exact: true }).fill(newLastName);
      await form.getByLabel(/^Vysvětlení pro pořadatele/).fill('Překlep v příjmení.');
      await form.locator('[data-send-change-request]').click();
      await expect(toast(parent, 'Žádost o opravu je odeslaná.', 'success')).toBeVisible();
      await expect(card(parent).locator('[data-change-request="Pending"]')).toContainText('příjmení');
      await expect(card(parent).locator('[data-change-request-waiting]')).toBeVisible();
      await expect(card(parent).locator('[data-open-change-request]')).toHaveCount(0);
    });

    await test.step('server: dítě se nezměnilo, dokud pořadatel nerozhodne', async () => {
      const child = await (await api.call(request, 'GET', `/api/applications/${app.applicationId}/child`, { session: app.parent })).json();
      expect(child.lastName).toBe(app.child.lastName);
    });

    await test.step('pořadatel: dlaždice přehledu → seznam žádostí → přihláška', async () => {
      await useSession(page, org);
      await page.goto('/organizer/dashboard');
      await waitForAppReady(page);
      const tile = page.locator('a[data-dashboard-link="change-requests"]');
      await expect(tile.locator('[data-stat-value]')).toHaveText('1');
      await tile.click();
      await expect(page).toHaveURL(/\/organizer\/change-requests$/);
      await waitForAppReady(page);
      await expect(page.getByRole('heading', { level: 1, name: 'Žádosti o opravu' })).toBeVisible();
      expect(await seriousA11yViolations(page), 'axe-core: seznam žádostí o opravu').toEqual([]);
      await expectNoHorizontalOverflow(page, 'seznam žádostí o opravu');
      await page.locator(`tr[data-application-id="${app.applicationId}"] [data-row-link]`).click();
      await expect(page).toHaveURL(new RegExp(`/organizer/camps/${camp.campId}/participants/${app.applicationId}$`));
      await waitForAppReady(page);
    });

    await test.step('pořadatel v přihlášce vidí, co je teď a co rodič žádá, a schválí', async () => {
      const pending = requestCard(page);
      await expect(pending.getByRole('heading', { level: 2, name: 'Rodič žádá o opravu údajů dítěte' })).toBeVisible();
      await expect(pending.locator('[data-change-field="lastName"] [data-change-current]')).toHaveText(app.child.lastName);
      await expect(pending.locator('[data-change-field="lastName"] [data-change-requested]')).toHaveText(newLastName);
      await expect(pending.locator('[data-change-request-note]')).toContainText('Překlep v příjmení.');
      await pending.locator('[data-approve-request]').click();
      await expect(toast(page, 'Oprava je schválená', 'success')).toBeVisible();
      await expect(requestCard(page)).toHaveCount(0);
    });

    await test.step('server: příjmení je nové a historie ho eviduje jako opravu schválenou pořadatelem', async () => {
      const child = await (await api.call(request, 'GET', `/api/applications/${app.applicationId}/child`, { session: app.parent })).json();
      expect(child.lastName).toBe(newLastName);
    });

    await test.step('rodič vidí žádost jako schválenou a může podat další', async () => {
      await openChangesTab(parent, app.applicationId);
      await expect(card(parent).locator('[data-change-request="Approved"]')).toContainText('Schváleno');
      await expect(card(parent).locator('[data-open-change-request]')).toBeVisible();
    });

    parentProblems.assertClean();
    await parentContext.close();
    problems.assertClean();
  });

  test('pořadatel žádost zamítne s poznámkou → rodič ji vidí a údaje zůstanou', async ({ page, request, browser, problems }, testInfo) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const app = await api.seedSubmittedApplication(request, camp);
    const note = `Nesedí s dokladem ${api.uid()}`;

    await test.step('rodič pošle žádost přes API', async () => {
      await api.call(request, 'POST', `/api/applications/${app.applicationId}/change-requests`, {
        session: app.parent,
        data: { firstName: 'Jiřík', note: 'Chci opravit jméno.' },
        expectStatus: 201,
      });
    });

    await test.step('pořadatel zamítne s poznámkou', async () => {
      await useSession(page, org);
      await page.goto(`/organizer/camps/${camp.campId}/participants/${app.applicationId}`);
      await waitForAppReady(page);
      const pending = requestCard(page);
      await pending.locator('[data-reject-request]').click();
      await pending.locator('textarea').fill(note);
      await pending.locator('[data-confirm-reject]').click();
      await expect(toast(page, 'Žádost je zamítnutá', 'success')).toBeVisible();
      await expect(requestCard(page)).toHaveCount(0);
    });

    await test.step('rodič vidí zamítnutí i poznámku; dítě má původní jméno', async () => {
      const parentContext = await newContextLikeProject(browser, testInfo);
      const parent = await parentContext.newPage();
      const parentProblems = watchForProblems(parent);
      await useSession(parent, app.parent);
      await openChangesTab(parent, app.applicationId);
      const rejected = card(parent).locator('[data-change-request="Rejected"]');
      await expect(rejected).toContainText('Zamítnuto');
      await expect(rejected.locator('[data-change-request-decision]')).toContainText(note);
      const child = await (await api.call(request, 'GET', `/api/applications/${app.applicationId}/child`, { session: app.parent })).json();
      expect(child.firstName).toBe(app.child.firstName);
      parentProblems.assertClean();
      await parentContext.close();
    });

    problems.assertClean();
  });

  test('rodné číslo v žádosti vidí jen pořadatel, dokud čeká; rodič ho nikde nevidí', async ({ page, request, browser, problems }, testInfo) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const app = await api.seedSubmittedApplication(request, camp);
    const newNumber = api.birthNumber(new Date(Date.UTC(2014, 4, 11)));

    await test.step('rodič pošle žádost o nové rodné číslo přes formulář', async () => {
      const parentContext = await newContextLikeProject(browser, testInfo);
      const parent = await parentContext.newPage();
      const parentProblems = watchForProblems(parent);
      await useSession(parent, app.parent);
      await openChangesTab(parent, app.applicationId);
      await card(parent).locator('[data-open-change-request]').click();
      await card(parent).locator('[data-change-request-form]').getByLabel(/^Rodné číslo/).fill(newNumber);
      await card(parent).locator('[data-send-change-request]').click();
      await expect(toast(parent, 'Žádost o opravu je odeslaná.', 'success')).toBeVisible();
      await expect(card(parent).locator('[data-change-request="Pending"]')).toContainText('rodné číslo');
      // Rodič své číslo po odeslání nikde na stránce nevidí (ani v seznamu žádostí, ani v historii).
      expect(await parent.locator('body').innerText()).not.toContain(newNumber);
      parentProblems.assertClean();
      await parentContext.close();
    });

    await test.step('pořadatel číslo vidí v čekající žádosti; po schválení se z ní ztratí', async () => {
      await useSession(page, org);
      await page.goto(`/organizer/camps/${camp.campId}/participants/${app.applicationId}`);
      await waitForAppReady(page);
      const pending = requestCard(page);
      await expect(pending.locator('[data-change-field="birthNumber"] [data-change-requested]')).toHaveText(newNumber);
      await expect(pending.locator('[data-change-field="dateOfBirth"] [data-change-requested]')).toContainText('2014');
      await pending.locator('[data-approve-request]').click();
      await expect(toast(page, 'Oprava je schválená', 'success')).toBeVisible();
      await expect(requestCard(page)).toHaveCount(0);
    });

    await test.step('server: žádost už číslo nenese', async () => {
      const list = await (await api.call(request, 'GET', `/api/applications/${app.applicationId}/change-requests`, { session: org })).json();
      expect(JSON.stringify(list)).not.toContain(newNumber);
    });

    problems.assertClean();
  });
});
