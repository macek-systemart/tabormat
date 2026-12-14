import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { newContextLikeProject } from '../../support/contexts';
import { expect, test } from '../../support/fixtures';
import { watchForProblems } from '../../support/problems';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { captureDownload, toast } from '../../support/ui';

// Doprava a předání dítěte (D-145, D-146, W2): pořadatel vede u akce možnosti dopravy, rodič si v odeslané přihlášce vybere dopravu tam a zpět, napíše osoby, které smí dítě vyzvednout, a
// u nezletilého dítěte dá souhlas se samostatným odjezdem; pořadatel to vidí v přihlášce. Dřívější vyzvednutí rodič požádá a pořadatel potvrdí jedním kliknutím. Každý test má vlastního
// pořadatele, akci a přihlášku (seed přes API); obě strany se přihlašují přes UI.

const logisticsCard = (page: Page) => page.locator('[data-logistics-card]');

async function openChangesTab(parent: Page, applicationId: string) {
  await parent.goto(`/parent/applications/${applicationId}?tab=changes`);
  await waitForAppReady(parent);
  await expect(logisticsCard(parent).getByRole('heading', { level: 2, name: 'Doprava a předání dítěte' })).toBeVisible();
}

async function seedTransport(request: Parameters<typeof api.call>[0], org: api.OrganizerAccount, campId: string) {
  await api.call(request, 'POST', `/api/camps/${campId}/transport-options`, {
    session: org,
    data: { direction: 'Return', name: 'Autobus do Prahy', place: 'Před hlavní budovou', time: '16:00:00' },
    expectStatus: 201,
  });
}

test.describe('doprava a předání dítěte', () => {
  test('pořadatel přidá možnost dopravy → rodič zvolí dopravu, osobu a souhlas → pořadatel to vidí v přihlášce', async ({ page, request, browser, problems }, testInfo) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const app = await api.seedSubmittedApplication(request, camp);
    const busName = `Autobus ${api.uid()}`;
    const personName = `Marie ${api.uid()}`;

    await test.step('pořadatel v záložce Doprava přidá možnost tam; seznam ji ukáže', async () => {
      await useSession(page, org);
      await page.goto(`/organizer/camps/${camp.campId}?tab=transport`);
      await waitForAppReady(page);
      await expect(page.locator('[data-tab="transport"]').getByRole('heading', { level: 2, name: 'Doprava na akci a zpět' })).toBeVisible();
      expect(await seriousA11yViolations(page), 'axe-core: záložka Doprava').toEqual([]);
      await expectNoHorizontalOverflow(page, 'záložka Doprava');

      await page.locator('[data-add-transport]').click();
      const form = page.locator('[data-transport-form]');
      await form.getByLabel('Název', { exact: false }).fill(busName);
      await form.getByLabel('Místo').fill('Praha, Florenc');
      await form.getByLabel(/^Čas/).fill('07:30');
      await form.locator('[data-save-transport]').click();
      await expect(toast(page, 'Doprava je uložená.', 'success')).toBeVisible();
      await expect(page.locator('[data-transport-group="Outbound"]')).toContainText(busName);
      await expect(page.locator('[data-transport-group="Outbound"]')).toContainText('07:30');
    });

    await seedTransport(request, org, camp.campId);

    const parentContext = await newContextLikeProject(browser, testInfo);
    const parent = await parentContext.newPage();
    const parentProblems = watchForProblems(parent);
    await useSession(parent, app.parent);

    await test.step('rodič v záložce Změny vybere dopravu, napíše osobu a dá souhlas', async () => {
      await openChangesTab(parent, app.applicationId);
      expect(await seriousA11yViolations(parent), 'axe-core: karta Doprava a předání').toEqual([]);
      await expectNoHorizontalOverflow(parent, 'karta Doprava a předání');

      const card = logisticsCard(parent);
      await card.getByLabel('Doprava na akci').selectOption({ label: `${busName}, 07:30 (Praha, Florenc)` });
      await card.getByLabel('Doprava z akce domů').selectOption({ label: 'Vlastní doprava (vezmu dítě sám)' });
      await card.locator('[data-add-person]').click();
      await card.getByLabel('Jméno a příjmení').fill(personName);
      await card.getByLabel('Vztah k dítěti').fill('babička');
      await card.getByLabel('Telefon').fill('+420 601 234 567');
      // Text souhlasu je text pořadatele (Tabormat žádný nedodává).
      await expect(card.locator('[data-logistics-consent-text]')).toHaveText(api.E2E_LEGAL.selfDeparture);
      await card.locator('[data-logistics-consent]').getByRole('checkbox').check();
      await card.locator('[data-save-logistics]').click();
      await expect(toast(parent, 'Doprava a předání jsou uložené.', 'success')).toBeVisible();
    });

    await test.step('server: volba, osoba a souhlas s verzí textu jsou uložené', async () => {
      const saved = await (await api.call(request, 'GET', `/api/applications/${app.applicationId}/logistics`, { session: app.parent })).json();
      expect(saved.outboundOptionId).toBeTruthy();
      expect(saved.returnOwnTransport).toBe(true);
      expect(saved.authorizedPersons).toHaveLength(1);
      expect(saved.selfDepartureConsent).toBe(true);
      expect(saved.selfDepartureConsentVersion).toBe(saved.selfDepartureCurrentVersion);
      expect(saved.selfDepartureConsentGivenText).toBe(api.E2E_LEGAL.selfDeparture);
    });

    await test.step('pořadatel v přihlášce vidí volbu, osobu s odkazem na telefon a souhlas', async () => {
      await page.goto(`/organizer/camps/${camp.campId}/participants/${app.applicationId}?tab=logistics`);
      await waitForAppReady(page);
      const tab = page.locator('[data-tab="logistics"]');
      await expect(tab.locator('[data-logistics-person]')).toContainText(personName);
      await expect(tab.locator('[data-logistics-person] a')).toHaveAttribute('href', /^tel:/);
      await expect(tab.locator('[data-logistics-handover]')).toContainText('Souhlas udělen');
      await expect(tab.locator('[data-logistics-consent-given-text]')).toContainText(api.E2E_LEGAL.selfDeparture);
      expect(await seriousA11yViolations(page), 'axe-core: záložka Doprava a předání v přihlášce').toEqual([]);
      await expectNoHorizontalOverflow(page, 'záložka Doprava a předání v přihlášce');
    });

    await test.step('pořadatel v tabulce účastníků vidí dopravu, filtruje podle ní a stáhne PDF „Kdo jak přijede“', async () => {
      await page.goto(`/organizer/camps/${camp.campId}?tab=participants`);
      await waitForAppReady(page);
      const row = page.locator('[data-participants-table] tbody tr', { hasText: app.child.lastName });
      await expect(row.locator('[data-transport-outbound]')).toContainText(busName);
      await expect(row.locator('[data-transport-return]')).toContainText('Vlastní doprava');
      // Poznámka a osoby k vyzvednutí jsou věc detailu přihlášky, ne tabulky.
      await expect(page.locator('[data-participants-table]')).not.toContainText(personName);

      const filter = page.locator('[data-part-transport-filter]');
      await filter.selectOption('missing');
      await expect(row).toHaveCount(0);
      await filter.selectOption('own');
      await expect(row).toHaveCount(1);
      await filter.selectOption('');

      await page.locator('[data-export-dropdown-toggle]').click();
      await expect(page.locator('[data-export-dropdown-menu]')).toBeVisible();
      const pdf = await captureDownload(page, `/api/camps/${camp.campId}/transport-overview/pdf`, () => page.locator('[data-export-transport-button]').click());
      expect(pdf.contentType).toContain('application/pdf');
      expect(pdf.body.subarray(0, 5).toString('latin1')).toBe('%PDF-');
    });

    parentProblems.assertClean();
    await parentContext.close();
    problems.assertClean();
  });

  test('rodič požádá o dřívější vyzvednutí → pořadatel ho potvrdí jedním kliknutím → rodič vidí potvrzení', async ({ page, request, browser, problems }, testInfo) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const app = await api.seedSubmittedApplication(request, camp);
    const day = camp.startDate.toISOString().slice(0, 10);

    const parentContext = await newContextLikeProject(browser, testInfo);
    const parent = await parentContext.newPage();
    const parentProblems = watchForProblems(parent);
    await useSession(parent, app.parent);

    await test.step('rodič v kartě odešle žádost; čeká na potvrzení a jde ji vzít zpět', async () => {
      await openChangesTab(parent, app.applicationId);
      const card = logisticsCard(parent);
      await card.locator('[data-open-early-pickup]').click();
      await card.getByLabel(/^Den vyzvednutí/).fill(day);
      await card.getByLabel(/^Hodina vyzvednutí/).fill('14:30');
      await card.getByLabel(/^Důvod/).fill('Návštěva u lékaře.');
      await card.locator('[data-send-early-pickup]').click();
      await expect(toast(parent, 'Žádost o vyzvednutí je odeslaná', 'success')).toBeVisible();
      await expect(card.locator('[data-early-pickup-status="Requested"]')).toContainText('Čeká na potvrzení');
      await expect(card.locator('[data-withdraw-early-pickup]')).toBeVisible();
    });

    await test.step('pořadatel žádost potvrdí', async () => {
      await useSession(page, org);
      await page.goto(`/organizer/camps/${camp.campId}/participants/${app.applicationId}?tab=logistics`);
      await waitForAppReady(page);
      const section = page.locator('[data-early-pickup]');
      await expect(section).toContainText('14:30');
      await expect(section).toContainText('Návštěva u lékaře.');
      await section.locator('[data-confirm-early-pickup]').click();
      await expect(toast(page, 'Vyzvednutí je potvrzené', 'success')).toBeVisible();
      await expect(section.locator('[data-confirm-early-pickup]')).toHaveCount(0);
    });

    await test.step('rodič vidí potvrzení', async () => {
      await openChangesTab(parent, app.applicationId);
      await expect(logisticsCard(parent).locator('[data-early-pickup-status="Confirmed"]')).toContainText('Potvrzeno pořadatelem');
    });

    parentProblems.assertClean();
    await parentContext.close();
    problems.assertClean();
  });

  test('akce bez možností dopravy: průvodce přihlášky nemá krok Doprava a předání', async ({ page, request, problems }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const parent = await api.registerParent(request);

    await useSession(page, parent);
    await page.goto(`/parent/camps/${camp.campId}/apply`);
    await waitForAppReady(page);
    await expect(page.getByText('Doprava a předání', { exact: true })).toHaveCount(0);

    problems.assertClean();
  });
});
