import type { APIRequestContext, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';
import { captureDownload } from '../../support/ui';

// Nástupní kontrola (W1, D-141): záložka „Nástup“ detailu akce ukazuje děti ze schválených přihlášek s platbou, dokumenty a papírovými originály. Pořadatel při nástupu zaškrtne předložený
// originál, po akci ho vrátí (seznam „Vrátit originály“), zaškrtnutí zůstane i po obnovení stránky a seznam jde vytisknout do PDF. Každý test má vlastního pořadatele, akci a přihlášky.

const ORIGINAL_DOCUMENT = 'Posudek lékaře';

interface Seeded {
  org: api.OrganizerAccount;
  camp: api.OpenCamp;
  apps: api.ApplicationSeed[];
}

async function seed(request: APIRequestContext, count: number): Promise<Seeded> {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const apps: api.ApplicationSeed[] = [];
  for (let i = 0; i < count; i++) apps.push(await api.seedSubmittedApplication(request, camp));

  // Typ dokumentu, jehož originál pořadatel kontroluje při nástupu; rodiče ho nahrají a pořadatel přihlášky schválí.
  const created = await api.call(request, 'POST', `/api/camps/${camp.campId}/required-documents`, {
    session: org,
    data: { name: ORIGINAL_DOCUMENT, documentType: api.DocumentType.ZdravotniPosudek, submissionRequired: false, requiresOriginal: true, allowedFileTypes: ['pdf'] },
    expectStatus: 201,
  });
  const type = (await created.json()) as { id: string };
  for (const app of apps) {
    await api.uploadApplicationDocument(request, app.parent, app.applicationId, type.id);
    await api.setApplicationStatus(request, org, app.applicationId, 'Approved');
  }

  return { org, camp, apps };
}

const rowOf = (page: Page, a: api.ApplicationSeed) => page.locator('[data-check-in-row]').filter({ hasText: a.child.lastName });

async function openCheckIn(page: Page, s: Seeded) {
  await useSession(page, s.org);
  await page.goto(`/organizer/camps/${s.camp.campId}?tab=check-in`);
  await waitForAppReady(page);
  await expect(page.locator('[data-tab="check-in"]').getByRole('heading', { level: 2, name: 'Nástup' })).toBeVisible();
  await expect(page.locator('[data-check-in-table]')).toBeVisible();
}

test.describe('nástupní kontrola', () => {
  test('pořadatel zaškrtne předložený originál, po akci ho vrátí a zaškrtnutí zůstane po obnovení stránky', async ({ page, problems, request }) => {
    const s = await seed(request, 2);
    const [first, second] = s.apps;
    await openCheckIn(page, s);

    await expect(page.locator('[data-check-in-row]')).toHaveCount(2);
    await expect(page.locator('[data-check-in-summary] h3')).toContainText('2 děti, originály: 0 z 2 předloženo, 0 k vrácení.');
    await expect(rowOf(page, first)).toContainText(ORIGINAL_DOCUMENT);
    await expect(page.locator('[data-check-in-return-list]')).toHaveCount(0);

    // Dítě předložilo originál: zaškrtnutí se uloží hned a souhrn i seznam k vrácení se změní bez načítání stránky.
    await rowOf(page, first).locator('[data-original-presented]').check();
    await expect(page.locator('[data-check-in-summary] h3')).toContainText('1 z 2 předloženo, 1 k vrácení.');
    await expect(page.locator('[data-check-in-return-list]')).toContainText(first.child.lastName);
    await expect(rowOf(page, second).locator('[data-original-presented]')).not.toBeChecked();

    await page.reload();
    await waitForAppReady(page);
    await expect(rowOf(page, first).locator('[data-original-presented]')).toBeChecked();
    await expect(page.locator('[data-check-in-summary] h3')).toContainText('1 z 2 předloženo, 1 k vrácení.');

    // Po akci: originál se vrátí jedním kliknutím v seznamu „Vrátit originály“ a seznam zmizí.
    await page.locator('[data-check-in-return-item]').filter({ hasText: first.child.lastName }).locator('[data-check-in-return]').click();
    await expect(page.locator('[data-check-in-return-list]')).toHaveCount(0);
    await expect(rowOf(page, first).locator('[data-original-returned]')).toBeChecked();
    await expect(page.locator('[data-check-in-summary] h3')).toContainText('1 z 2 předloženo, 0 k vrácení.');
    problems.assertClean();
  });

  test('tištěný seznam je PDF a seznam originálů k vrácení také', async ({ page, problems, request }) => {
    const s = await seed(request, 1);
    const [app] = s.apps;
    await openCheckIn(page, s);
    await rowOf(page, app).locator('[data-original-presented]').check();
    await expect(page.locator('[data-check-in-return-list]')).toBeVisible();

    const entry = await captureDownload(page, '/check-in/pdf', () => page.locator('[data-check-in-print]').click());
    expect(entry.contentType).toContain('application/pdf');
    expect(entry.body.subarray(0, 4).toString()).toBe('%PDF');
    expect(entry.download?.suggestedFilename()).toBe('nastupni-kontrola.pdf');

    const returns = await captureDownload(page, '/check-in/pdf', () => page.locator('[data-check-in-print-returns]').click());
    expect(returns.contentType).toContain('application/pdf');
    expect(returns.download?.suggestedFilename()).toBe('originaly-k-vraceni.pdf');
    problems.assertClean();
  });

  test('přihláška, která není schválená, na seznamu není', async ({ page, problems, request }) => {
    const s = await seed(request, 1);
    const pending = await api.seedSubmittedApplication(request, s.camp);
    await openCheckIn(page, s);

    await expect(page.locator('[data-check-in-row]')).toHaveCount(1);
    await expect(page.locator('[data-check-in-table]')).not.toContainText(pending.child.lastName);
    problems.assertClean();
  });
});
