import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';

// D-054 (B-004, B-134): číslování faktur rodičům. Každý pořadatel má vlastní řadu se šablonou (výchozí {RRRR}{NNNN})
// a příštím číslem v Profilu organizace → Fakturační údaje → Číslování faktur; akce si může zapnout vlastní řadu
// (záložka Faktury → Číslování faktur) se zkratkou akce {AKCE}. Dialogy vystavení se na prefix neptají a číslo předem
// ukážou; VS je číslice čísla faktury.

test('pořadatel nastaví šablonu a příští číslo, akce vlastní řadu; faktury dostanou čísla podle nich', async ({ page, problems, request }) => {
  const year = new Date().getFullYear();
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const applications: api.ApplicationSeed[] = [];
  for (let i = 0; i < 2; i++) {
    const application = await api.seedSubmittedApplication(request, camp);
    await api.setApplicationStatus(request, org, application.applicationId, 'Approved');
    applications.push(application);
  }
  const [first, second] = applications;

  await test.step('profil: výchozí šablona s náhledem, nová šablona a příští číslo se uloží', async () => {
    await useSession(page, org);
    await page.goto('/organizer/profile');
    await waitForAppReady(page);
    await page.getByRole('tab', { name: /Fakturační údaje/ }).click();
    const card = page.locator('[data-invoice-numbering-card]');
    await expect(card.getByRole('heading', { name: 'Číslování faktur' })).toBeVisible();
    const template = card.getByLabel('Šablona čísla faktury');
    await expect(template).toHaveValue('{RRRR}{NNNN}');
    await expect(card.locator('[data-invoice-preview-numbers]')).toHaveText(`${year}0001, ${year}0002, ${year}0003`);

    await template.fill('FV-{RRRR}-{NNN}');
    await card.getByLabel('Příští pořadové číslo').fill('7');
    await expect(card.locator('[data-invoice-preview-numbers]')).toHaveText(`FV-${year}-007, FV-${year}-008, FV-${year}-009`);
    await expect(card.locator('[data-invoice-preview-year]')).toContainText(`FV-${year + 1}-001`);
    await card.getByRole('button', { name: 'Uložit číslování' }).click();
    await expect(toast(page, 'Číslování faktur bylo uloženo.')).toBeVisible();
  });

  await test.step('záložka Faktury: příští číslo z řady pořadatele, dialog bez prefixu ho ukáže a faktura ho dostane', async () => {
    await page.goto(`/organizer/camps/${camp.campId}?tab=invoices`);
    await waitForAppReady(page);
    await expect(page.locator('[data-invoice-numbering] [data-next-invoice-number]'))
      .toHaveText(`Příští číslo faktury: FV-${year}-007 (řada pořadatele)`);
    await page.locator('[data-inv-generate-btn]').click();
    const modal = page.locator('[data-inv-generate-modal]');
    await expect(modal.getByLabel(/Prefix/)).toHaveCount(0);
    await modal.getByLabel('Účastník').selectOption(first.applicationId);
    await expect(modal.locator('[data-next-invoice-number]')).toHaveText(`Faktura dostane číslo FV-${year}-007.`);
    await modal.getByRole('button', { name: 'Vygenerovat', exact: true }).click();
    await expect(toast(page, `Faktura FV-${year}-007 byla vystavena.`)).toBeVisible();
    await expect(page.locator('[data-invoice-numbering] [data-next-invoice-number]'))
      .toHaveText(`Příští číslo faktury: FV-${year}-008 (řada pořadatele)`);
  });

  await test.step('vlastní řada akce se zkratkou: náhled, uložení a další faktura podle ní', async () => {
    await page.locator('[data-invoice-numbering-open]').click();
    const dialog = page.getByRole('dialog', { name: 'Číslování faktur akce' });
    const ownSeries = dialog.getByRole('switch', { name: 'Vlastní řada faktur pro tuto akci' });
    // Locator `has` se vyhodnocuje uvnitř labelu: vnitřní lokátor proto nesmí začínat od dialogu.
    await dialog.locator('label').filter({ has: page.getByRole('switch', { name: 'Vlastní řada faktur pro tuto akci' }) }).click();
    await expect(ownSeries).toBeChecked();
    await dialog.getByLabel('Šablona čísla faktury').fill('{AKCE}-{RRRR}-{NN}');
    await dialog.getByLabel('Příští pořadové číslo').fill('1');
    await dialog.getByLabel('Zkratka akce').fill('LT');
    await expect(dialog.locator('[data-invoice-preview-numbers]')).toHaveText(`LT-${year}-01, LT-${year}-02, LT-${year}-03`);
    await dialog.getByRole('button', { name: 'Uložit', exact: true }).click();
    await expect(toast(page, 'Číslování faktur akce bylo uloženo.')).toBeVisible();
    await expect(dialog).toHaveCount(0);
    await expect(page.locator('[data-invoice-numbering] [data-next-invoice-number]'))
      .toHaveText(`Příští číslo faktury: LT-${year}-01 (vlastní řada akce)`);

    await page.locator('[data-inv-generate-btn]').click();
    const modal = page.locator('[data-inv-generate-modal]');
    await modal.getByLabel('Účastník').selectOption(second.applicationId);
    await modal.getByRole('button', { name: 'Vygenerovat', exact: true }).click();
    await expect(toast(page, `Faktura LT-${year}-01 byla vystavena.`)).toBeVisible();
    const row = page.locator('[data-invoice-id]').filter({ hasText: second.child.lastName });
    await expect(row).toContainText(`LT-${year}-01`);

    // VS = číslice čísla faktury (D-054 bod 5).
    const invoiceId = await row.getAttribute('data-invoice-id');
    const detail = await (await api.call(request, 'GET', `/api/invoices/${invoiceId}`, { session: org })).json();
    expect(detail.variableSymbol).toBe(`${year}01`);
  });

  await test.step('příští číslo, které už má vydaná faktura, server odmítne (409) a nic nezmění', async () => {
    const refused = await api.call(request, 'PUT', `/api/organizers/${org.organizerId}/invoice-numbering`, {
      session: org,
      data: { template: 'FV-{RRRR}-{NNN}', nextNumber: 7 },
      expectStatus: 409,
    });
    expect((await refused.json()).error).toBe(`Pořadové číslo 7 už v této řadě má faktura FV-${year}-007. Nastavte vyšší příští číslo.`);
    const numbering = await (await api.call(request, 'GET', `/api/organizers/${org.organizerId}/invoice-numbering`, { session: org })).json();
    expect(numbering.nextNumber).toBe(8);
  });

  problems.assertClean();
});
