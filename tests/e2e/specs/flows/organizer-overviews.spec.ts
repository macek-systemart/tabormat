import type { APIRequestContext, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';

// Přehledy pořadatele napříč tábory (B-032): dlaždice přehledu vedou na seznamy přihlášek, dokumentů ke kontrole
// a neuhrazených faktur s přesně těmi řádky, které počítají; filtry a řazení jsou v adrese; záložka Dokumenty detailu
// tábora má frontu ke kontrole; detail přihlášky má „Předchozí / Další“ po seznamu, ze kterého ho pořadatel otevřel.
// Seed přes API: dva tábory jednoho pořadatele, tři odeslané přihlášky (dvě v prvním táboře, jedna schválená
// s vystavenou fakturou) s nahraným dokumentem a neodeslaný koncept s dokumentem, který se nikde neukáže (D-019).

interface Seeded {
  org: api.OrganizerAccount;
  summer: api.OpenCamp;
  autumn: api.OpenCamp;
  /** Odeslané v tomto pořadí: první a druhá v táboře summer, třetí v autumn. Druhá je schválená a má fakturu. */
  first: api.ApplicationSeed;
  second: api.ApplicationSeed;
  third: api.ApplicationSeed;
  draftChild: api.ChildSeed;
}

async function seed(request: APIRequestContext): Promise<Seeded> {
  const org = await api.seedOrganizerReadyToOpen(request);
  const summer = await api.seedOpenCamp(request, org, { name: api.e2eName('Léto') });
  const autumn = await api.seedOpenCamp(request, org, { name: api.e2eName('Podzim') });
  const first = await api.seedSubmittedApplication(request, summer);
  const second = await api.seedSubmittedApplication(request, summer);
  const third = await api.seedSubmittedApplication(request, autumn);
  await api.setApplicationStatus(request, org, second.applicationId, 'Approved');
  await api.generateInvoice(request, org, second.applicationId);

  const draftParent = await api.registerParent(request);
  const draftChild = api.newChild();
  const draftId = await api.createApplication(request, draftParent, summer.campId);
  await api.fillApplication(request, draftParent, draftId, summer, draftChild);
  await api.uploadApplicationDocument(request, draftParent, draftId, summer.requiredDocument.id);
  return { org, summer, autumn, first, second, third, draftChild };
}

const fullName = (a: api.ApplicationSeed) => `${a.child.firstName} ${a.child.lastName}`;
const rows = (page: Page, list: 'applications' | 'documents' | 'invoices') =>
  page.locator(`[data-overview-table="${list}"] tbody tr`);
const navigator = (page: Page) => page.locator('[data-application-navigator]');
const detailHeading = (page: Page, a: api.ApplicationSeed) => page.getByRole('heading', { level: 1, name: fullName(a) });
const tile = (page: Page, list: 'applications' | 'documents' | 'invoices') => page.locator(`a[data-dashboard-link="${list}"]`);

async function openDashboard(page: Page, s: Seeded) {
  await useSession(page, s.org);
  await page.goto('/organizer/dashboard');
  await waitForAppReady(page);
}

test.describe('přehledy napříč tábory', () => {
  test('dlaždice přehledu vedou na seznamy s přesně tím, co počítají', async ({ page, problems, request }) => {
    const s = await seed(request);
    await openDashboard(page, s);

    await test.step('Nové přihlášky → přihlášky ve stavu Nová ze všech táborů, bez konceptu', async () => {
      await expect(tile(page, 'applications').locator('[data-stat-value]')).toHaveText('2');
      await tile(page, 'applications').click();
      await expect(page).toHaveURL(/\/organizer\/applications\?status=New$/);
      await waitForAppReady(page);
      await expect(page.getByRole('heading', { level: 1, name: 'Přihlášky' })).toBeVisible();
      await expect(page.locator('[data-overview-status-filter]')).toHaveValue('New');
      await expect(rows(page, 'applications')).toHaveCount(2);
      await expect(rows(page, 'applications').filter({ hasText: s.first.child.lastName })).toContainText(s.summer.name);
      await expect(rows(page, 'applications').filter({ hasText: s.third.child.lastName })).toContainText(s.autumn.name);
      await expect(page.getByText(s.draftChild.lastName)).toHaveCount(0);
    });

    await test.step('Dokumenty ke kontrole → dokumenty odeslaných přihlášek všech táborů', async () => {
      await page.goBack();
      await waitForAppReady(page);
      await expect(tile(page, 'documents').locator('[data-stat-value]')).toHaveText('3');
      await tile(page, 'documents').click();
      await expect(page).toHaveURL(/\/organizer\/documents$/);
      await waitForAppReady(page);
      await expect(rows(page, 'documents')).toHaveCount(3);
      await expect(rows(page, 'documents').first()).toContainText(s.summer.requiredDocument.name);
      await expect(page.getByText(s.draftChild.lastName)).toHaveCount(0);
      const link = rows(page, 'documents').filter({ hasText: s.third.child.lastName }).locator('[data-row-link]');
      await expect(link).toHaveAttribute('href', `/organizer/camps/${s.autumn.campId}/participants/${s.third.applicationId}?tab=documents`);
    });

    await test.step('Neuhrazené faktury → vystavená faktura schválené přihlášky', async () => {
      await page.goBack();
      await waitForAppReady(page);
      await expect(tile(page, 'invoices').locator('[data-stat-value]')).toHaveText('1');
      await tile(page, 'invoices').click();
      await expect(page).toHaveURL(/\/organizer\/invoices$/);
      await waitForAppReady(page);
      const row = rows(page, 'invoices');
      await expect(row).toHaveCount(1);
      await expect(row).toContainText(s.second.child.lastName);
      await expect(row.locator('[data-row-amount]')).toContainText(api.czk(s.summer.price));
      await row.locator('[data-row-link]').click();
      await expect(page).toHaveURL(new RegExp(`/organizer/camps/${s.summer.campId}/participants/${s.second.applicationId}\\?tab=invoice$`));
      await waitForAppReady(page);
      await expect(page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Faktura/ })).toHaveAttribute('aria-selected', 'true');
    });
    problems.assertClean();
  });

  test('filtry v adrese a „Předchozí / Další“ po seznamu přihlášek', async ({ page, problems, request }) => {
    test.slow(); // D-148: trvá přes 30 s i v klidu (4 workery), limit 60 s by při cizí zátěži nemíval rezervu
    const s = await seed(request);
    await useSession(page, s.org);
    await page.goto('/organizer/dashboard');
    await waitForAppReady(page);
    await page.getByRole('navigation', { name: 'Hlavní navigace' }).getByRole('link', { name: 'Přihlášky' }).click();
    await expect(page).toHaveURL(/\/organizer\/applications$/);
    await waitForAppReady(page);

    await test.step('výchozí výběr: nové a čekající na doplnění; „Všechny“ přidá schválenou', async () => {
      await expect(rows(page, 'applications')).toHaveCount(2);
      await page.locator('[data-overview-status-filter]').selectOption('all');
      await expect(page).toHaveURL(/status=all/);
      await waitForAppReady(page);
      await expect(rows(page, 'applications')).toHaveCount(3);
    });

    await test.step('filtr tábora a vymazání filtrů', async () => {
      await page.locator('[data-overview-camp-filter]').selectOption(s.autumn.campId);
      await expect(page).toHaveURL(new RegExp(`campId=${s.autumn.campId}`));
      await waitForAppReady(page);
      await expect(rows(page, 'applications')).toHaveCount(1);
      await expect(rows(page, 'applications')).toContainText(s.third.child.lastName);
      await page.locator('[data-overview-clear-filters]').click();
      await expect(page).toHaveURL(/\/organizer\/applications$/);
      await waitForAppReady(page);
      await expect(rows(page, 'applications')).toHaveCount(2);
    });

    await test.step('nejstarší první, detail první přihlášky a Další přes tábory', async () => {
      await page.goto('/organizer/applications?status=all&sort=submittedAt');
      await waitForAppReady(page);
      await expect(rows(page, 'applications').nth(0)).toContainText(s.first.child.lastName);
      await rows(page, 'applications').nth(0).locator('[data-row-link]').click();
      await expect(page).toHaveURL(new RegExp(`/organizer/camps/${s.summer.campId}/participants/${s.first.applicationId}$`));
      await waitForAppReady(page);
      await expect(detailHeading(page, s.first)).toBeVisible();
      await expect(navigator(page).locator('[data-navigator-position]')).toContainText('1 z 3');
      await expect(navigator(page).locator('a[data-navigator-previous]')).toHaveCount(0);

      await navigator(page).locator('a[data-navigator-next]').click();
      await expect(page).toHaveURL(new RegExp(`/participants/${s.second.applicationId}$`));
      await waitForAppReady(page);
      await expect(detailHeading(page, s.second)).toBeVisible();
      await navigator(page).locator('a[data-navigator-next]').click();
      await expect(page).toHaveURL(new RegExp(`/organizer/camps/${s.autumn.campId}/participants/${s.third.applicationId}$`));
      await waitForAppReady(page);
      await expect(detailHeading(page, s.third)).toBeVisible();
      await expect(navigator(page).locator('[data-navigator-position]')).toContainText('3 z 3');
      await expect(navigator(page).locator('a[data-navigator-next]')).toHaveCount(0);
    });

    await test.step('odkaz zpět vede na seznam i s filtry', async () => {
      await navigator(page).locator('a[data-navigator-source]').click();
      await expect(page).toHaveURL(/\/organizer\/applications\?.*status=all/);
      await expect(page).toHaveURL(/sort=submittedAt/);
      await waitForAppReady(page);
      await expect(rows(page, 'applications')).toHaveCount(3);
    });

    await test.step('po reloadu detailu navigace není', async () => {
      await page.goto(`/organizer/camps/${s.summer.campId}/participants/${s.first.applicationId}`);
      await waitForAppReady(page);
      await expect(detailHeading(page, s.first)).toBeVisible();
      await expect(navigator(page)).toHaveCount(0);
    });
    problems.assertClean();
  });

  test('fronta ke kontrole v záložce Dokumenty a kontrola dokumentů s „Další“', async ({ page, problems, request }) => {
    test.slow(); // D-148: trvá přes 30 s i v klidu (4 workery), limit 60 s by při cizí zátěži nemíval rezervu
    const s = await seed(request);
    await useSession(page, s.org);
    await page.goto(`/organizer/camps/${s.summer.campId}?tab=documents`);
    await waitForAppReady(page);

    const queue = page.locator('[data-review-queue]');
    await expect(queue.getByRole('heading', { name: 'Dokumenty ke kontrole' })).toBeVisible();
    await expect(queue.locator('[data-review-queue-item]')).toHaveCount(2);
    await expect(queue.locator('[data-review-queue-count]')).toHaveText('2 dokumenty čekají');
    await expect(queue).not.toContainText(s.draftChild.lastName);
    // Konfigurace dokumentů tábora zůstává pod frontou.
    await expect(page.locator('[data-tab="documents"]').getByRole('heading', { name: 'Požadované dokumenty' })).toBeVisible();

    await queue.locator('[data-review-queue-item]').first().locator('[data-review-queue-link]').click();
    await expect(page).toHaveURL(new RegExp(`/participants/${s.first.applicationId}\\?tab=documents$`));
    await waitForAppReady(page);
    await expect(navigator(page).locator('[data-navigator-position]')).toContainText('1 z 2');
    await page.locator(`[data-document-id="${s.first.uploadedDocumentId}"]`).getByTitle('Schválit').click();
    await expect(toast(page, 'Dokument schválen.')).toBeVisible();

    // Další přihláška se otevře rovnou na záložce Dokumenty.
    await navigator(page).locator('a[data-navigator-next]').click();
    await expect(page).toHaveURL(new RegExp(`/participants/${s.second.applicationId}\\?tab=documents$`));
    await waitForAppReady(page);
    await expect(detailHeading(page, s.second)).toBeVisible();
    await page.locator(`[data-document-id="${s.second.uploadedDocumentId}"]`).getByTitle('Schválit').click();
    await expect(toast(page, 'Dokument schválen.')).toBeVisible();

    await navigator(page).locator('a[data-navigator-source]').click();
    await expect(page).toHaveURL(new RegExp(`/organizer/camps/${s.summer.campId}\\?tab=documents$`));
    await waitForAppReady(page);
    await expect(page.locator('[data-review-queue-empty]')).toHaveText('Žádný nahraný dokument nečeká na kontrolu.');

    await page.goto('/organizer/dashboard');
    await waitForAppReady(page);
    await expect(tile(page, 'documents').locator('[data-stat-value]')).toHaveText('1');
    problems.assertClean();
  });

  test('„Předchozí / Další“ po účastnících tábora tak, jak je ukazují filtry', async ({ page, problems, request }) => {
    test.slow(); // D-148: trvá přes 30 s i v klidu (4 workery), limit 60 s by při cizí zátěži nemíval rezervu
    const s = await seed(request);
    await useSession(page, s.org);
    await page.goto(`/organizer/camps/${s.summer.campId}?tab=participants`);
    await waitForAppReady(page);
    const participantRows = page.locator('[data-participants-table] tbody tr');
    await expect(participantRows).toHaveCount(2);

    await participantRows.nth(0).click();
    await waitForAppReady(page);
    await expect(navigator(page).locator('[data-navigator-position]')).toContainText('1 z 2');
    await expect(navigator(page).locator('a[data-navigator-source]')).toHaveText('Účastníci');
    await navigator(page).locator('a[data-navigator-next]').click();
    await waitForAppReady(page);
    await expect(navigator(page).locator('[data-navigator-position]')).toContainText('2 z 2');

    // S filtrem stavu zůstane v seznamu jen schválená přihláška: detail ji ukazuje jako jedinou.
    await navigator(page).locator('a[data-navigator-source]').click();
    await expect(page).toHaveURL(new RegExp(`/organizer/camps/${s.summer.campId}\\?tab=participants$`));
    await waitForAppReady(page);
    await page.locator('[data-part-status-filter]').selectOption('Approved');
    await expect(participantRows).toHaveCount(1);
    await participantRows.first().locator('[data-row-link]').click();
    await expect(page).toHaveURL(new RegExp(`/participants/${s.second.applicationId}$`));
    await waitForAppReady(page);
    await expect(navigator(page).locator('[data-navigator-position]')).toContainText('1 z 1');
    problems.assertClean();
  });
});
