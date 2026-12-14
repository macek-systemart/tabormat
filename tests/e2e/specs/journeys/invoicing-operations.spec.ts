import type { APIRequestContext, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { countMails, mailAttachment, waitForMail, waitForNewMail } from '../../support/mailpit';
import { waitForAppReady } from '../../support/ready';
import { captureDownload, invoiceRowActions, isoDate, openInvoiceMenu, toast } from '../../support/ui';

// Fakturace pořadatele ve větších počtech a mimo „šťastnou cestu“: hromadné vystavení a odeslání, vlastní PDF
// (jednotlivě i hromadně), storno a ruční upomínka. Faktury se spravují v záložce Faktury detailu tábora, i hromadné
// odeslání (záložka a stránka /invoices sdílí jeden panel). E-maily ověřuje Mailpit.

interface Seeded {
  org: api.OrganizerAccount;
  camp: api.OpenCamp;
  /** Schválené přihlášky (lze k nim fakturovat). */
  approved: api.ApplicationSeed[];
  /** Odeslaná, ale neschválená přihláška (fakturovat nejde). */
  pending: api.ApplicationSeed;
}

async function seed(request: APIRequestContext, approvedCount: number): Promise<Seeded> {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const approved: api.ApplicationSeed[] = [];
  for (let i = 0; i < approvedCount; i++) {
    const application = await api.seedSubmittedApplication(request, camp);
    await api.setApplicationStatus(request, org, application.applicationId, 'Approved');
    approved.push(application);
  }
  const pending = await api.seedSubmittedApplication(request, camp);
  return { org, camp, approved, pending };
}

const fullName = (a: api.ApplicationSeed) => `${a.child.firstName} ${a.child.lastName}`;
const invoiceRow = (page: Page, a: api.ApplicationSeed) => page.locator('[data-invoice-id]').filter({ hasText: a.child.lastName });

/** Detail tábora na záložce (hluboký odkaz `?tab=`, stejný stav jako klik na záložku). */
async function openCampTab(page: Page, s: Seeded, tab: 'participants' | 'invoices') {
  await useSession(page, s.org);
  await page.goto(`/organizer/camps/${s.camp.campId}?tab=${tab}`);
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: s.camp.name })).toBeVisible();
}

/** Počet faktur kempu podle API (pořadatel). */
async function invoiceStatuses(request: APIRequestContext, s: Seeded): Promise<Record<string, string>> {
  const list = (await (await api.call(request, 'GET', `/api/camps/${s.camp.campId}/invoices?pageSize=100`, { session: s.org })).json()) as {
    items?: Array<{ childLastName: string; status: string }>;
  };
  return Object.fromEntries((list.items ?? []).map((i) => [i.childLastName, i.status]));
}

test('hromadné vystavení z účastníků a hromadné odeslání: faktury dorazí všem rodičům s PDF', async ({ page, problems, request }) => {
  const s = await seed(request, 3);

  await test.step('vybere všechny účastníky a vystaví faktury; neschválená přihláška selže, ostatní projdou', async () => {
    await openCampTab(page, s, 'participants');
    await page.getByRole('checkbox', { name: 'Vybrat vše' }).check();
    const toolbar = page.getByRole('toolbar', { name: 'Hromadné akce' });
    await expect(toolbar).toContainText('4');
    await toolbar.getByRole('button', { name: /Vygenerovat faktury/ }).click();
    const modal = page.locator('[data-bulk-invoice-modal]');
    await expect(modal.locator('[data-bulk-invoice-count]')).toContainText('Vygenerovat faktury pro 4 vybrané účastníky?');
    await modal.locator('[data-bulk-invoice-submit]').click();
    await expect(toast(page, 'Vystaveny 3 faktury, 1 selhala.', 'warning')).toBeVisible();

    const statuses = await invoiceStatuses(request, s);
    expect(Object.values(statuses), 'faktury mají jen schválené přihlášky').toEqual(['Issued', 'Issued', 'Issued']);
    expect(statuses[s.pending.child.lastName], 'neschválená přihláška fakturu nemá').toBeUndefined();
  });

  await test.step('záložka Faktury ukazuje vystavené faktury a hromadné odeslání nabízí sama, bez odkazu jinam', async () => {
    await page.reload();
    await waitForAppReady(page);
    await page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Faktury/ }).click();
    for (const a of s.approved) {
      await expect(invoiceRow(page, a)).toContainText('Vystaveno');
      await expect(invoiceRow(page, a)).toContainText('Vygenerovaná');
      await expect(invoiceRow(page, a)).toContainText(/4\s500,00\s*Kč/);
    }
    // Záložka a stránka /invoices sdílí jeden panel (audit A2): odkaz ze záložky na stránku už není.
    await expect(page.locator('[data-inv-bulk-page-link]')).toHaveCount(0);
    await expect(page.locator('[data-tab="invoices"] [data-bulk-send-open]')).toBeVisible();
    await expect(page.getByRole('heading', { level: 1, name: s.camp.name })).toBeVisible();
  });

  await test.step('hromadně odešle všechny vystavené faktury e-mailem', async () => {
    await page.locator('[data-bulk-send-open]').click();
    const modal = page.locator('[data-bulk-send-modal]');
    await expect(modal.getByRole('heading', { name: 'Hromadné odeslání faktur' })).toBeVisible();
    await expect(modal.locator('[data-bulk-send-list] label')).toHaveCount(3);
    // Faktury, které rodiče ještě nedostali, jsou vybrané hned po otevření (B-130).
    await expect(modal.locator('[data-bulk-send-select-all]')).toBeChecked();
    await expect(modal.locator('[data-bulk-send-submit]')).toContainText('Odeslat (3)');
    await modal.locator('[data-bulk-send-submit]').click();
    await expect(toast(page, 'Úspěšně odeslány 3 faktury.', 'success')).toBeVisible();
    await expect(modal).toHaveCount(0);
    for (const a of s.approved) await expect(invoiceRow(page, a)).toContainText('Odesláno');
  });

  await test.step('každý rodič dostal e-mail s fakturou v PDF, rodič neschválené přihlášky nic', async () => {
    for (const a of s.approved) {
      const mail = await waitForMail(request, a.parent.email, 'Faktura –');
      expect(mail.Subject).toBe(`Faktura – ${s.camp.name}`);
      const pdf = mail.Attachments.find((att) => att.ContentType === 'application/pdf');
      expect(pdf, `příloha PDF pro ${a.parent.email}`).toBeTruthy();
      expect((await mailAttachment(request, mail, pdf!.PartID)).subarray(0, 5).toString('latin1')).toBe('%PDF-');
    }
    expect(await countMails(request, s.pending.parent.email), 'rodič neschválené přihlášky dostal jen potvrzení přihlášky').toBe(1);
    expect(Object.values(await invoiceStatuses(request, s))).toEqual(['Sent', 'Sent', 'Sent']);
  });
  problems.assertClean();
});

test('vlastní PDF faktury: nahrání jedné faktury a hromadné nahrání podle názvu souboru nebo ručního přiřazení', async ({ page, problems, request }) => {
  const s = await seed(request, 3);
  const [single, byName, byHand] = s.approved;
  const singlePdf = api.minimalPdf(`Vlastni faktura ${api.uid()}`);
  const due = isoDate(new Date(Date.now() + 21 * 864e5));

  await openCampTab(page, s, 'invoices');

  await test.step('nahraje jednu fakturu s částkou, splatností a variabilním symbolem', async () => {
    await page.locator('[data-inv-upload-btn]').click();
    const modal = page.locator('[data-inv-upload-modal]');
    await modal.locator('[data-inv-upload-participant-select]').selectOption({ label: fullName(single) });
    await modal.locator('input[type=file]').setInputFiles({ name: 'vlastni-faktura.pdf', mimeType: 'application/pdf', buffer: singlePdf });
    await modal.locator('[data-inv-upload-amount]').fill('4200');
    await modal.locator('[data-inv-upload-due-date]').fill(due);
    await modal.locator('[data-inv-upload-variable-symbol]').fill('2026001');
    await modal.getByRole('button', { name: 'Nahrát', exact: true }).click();
    await expect(toast(page, /Faktura \S+ byla vystavena\./, 'success')).toBeVisible();
    const row = invoiceRow(page, single);
    await expect(row).toContainText(/4\s200,00\s*Kč/);
    await expect(row).toContainText('Vystaveno');
    await expect(row).toContainText('Nahraná');
    // Stažení vrátí právě nahraný soubor, ne vygenerovanou fakturu.
    const pdf = await captureDownload(page, /\/api\/invoices\/[0-9a-f-]+\/(file|pdf)/i, () => row.getByTitle('Stáhnout PDF').click());
    expect(pdf.contentType).toContain('application/pdf');
    expect(pdf.body.equals(singlePdf), 'staženo je nahrané PDF').toBe(true);
  });

  await test.step('hromadně nahraje dva soubory: jeden se přiřadí podle názvu, druhý ručně', async () => {
    await page.locator('[data-inv-bulk-upload-btn]').click();
    const modal = page.locator('[data-inv-bulk-upload-modal]');
    // Název „jméno_příjmení.pdf“ (malými písmeny, i s diakritikou) se přiřadí sám; ostatní zůstanou „Nepřiřazeno“.
    const autoName = `${byName.child.firstName}_${byName.child.lastName}.pdf`.toLowerCase();
    await modal.locator('input[type=file]').setInputFiles([
      { name: autoName, mimeType: 'application/pdf', buffer: api.minimalPdf('Hromadna A') },
      { name: 'scan-0042.pdf', mimeType: 'application/pdf', buffer: api.minimalPdf('Hromadna B') },
    ]);
    const rows = modal.locator('[data-inv-bulk-mapping-row]');
    await expect(rows).toHaveCount(2);
    await expect(rows.filter({ hasText: autoName }).locator('[data-inv-bulk-status-matched]')).toBeVisible();
    const unmatched = rows.filter({ hasText: 'scan-0042.pdf' });
    await expect(unmatched.locator('[data-inv-bulk-status-unmatched]')).toBeVisible();
    await expect(modal.locator('[data-inv-bulk-upload-submit]')).toContainText('Nahrát (1)');
    await unmatched.locator('[data-inv-bulk-mapping-select]').selectOption({ label: fullName(byHand) });
    await expect(unmatched.locator('[data-inv-bulk-status-matched]')).toBeVisible();
    await modal.locator('[data-inv-bulk-amount]').fill('3900');
    await modal.locator('[data-inv-bulk-due-date]').fill(due);
    await modal.locator('[data-inv-bulk-upload-submit]').click();
    await expect(toast(page, 'Úspěšně nahrány 2 faktury.', 'success')).toBeVisible();
    for (const a of [byName, byHand]) {
      await expect(invoiceRow(page, a)).toContainText(/3\s900,00\s*Kč/);
      await expect(invoiceRow(page, a)).toContainText('Nahraná');
    }
  });

  await test.step('odeslaná faktura dorazí rodiči jako nahrané PDF', async () => {
    await invoiceRow(page, single).getByTitle('Odeslat e-mailem').click();
    await expect(toast(page, 'Faktura byla odeslána e-mailem.', 'success')).toBeVisible();
    await expect(invoiceRow(page, single)).toContainText('Odesláno');
    const mail = await waitForMail(request, single.parent.email, 'Faktura –');
    const pdf = mail.Attachments.find((att) => att.ContentType === 'application/pdf');
    expect(pdf, 'příloha PDF').toBeTruthy();
    expect((await mailAttachment(request, mail, pdf!.PartID)).equals(singlePdf), 'v e-mailu je nahrané PDF').toBe(true);
  });
  problems.assertClean();
});

test('storno a ruční upomínka: upomínka jen u odeslané faktury, storno s důvodem informuje rodiče jen o odeslané faktuře', async ({ page, problems, request }) => {
  const s = await seed(request, 3);
  const [sent, issued, remind] = s.approved;
  const invoices = new Map<string, string>();
  for (const a of [sent, issued, remind]) invoices.set(a.applicationId, (await api.generateInvoice(request, s.org, a.applicationId)).invoiceId);
  // Odeslat e-mailem (API): cesta přes UI je v jiných testech, tady jde o storno a upomínku.
  for (const a of [sent, remind]) await api.call(request, 'POST', `/api/invoices/${invoices.get(a.applicationId)}/send`, { session: s.org });
  await waitForMail(request, sent.parent.email, 'Faktura –');
  await waitForMail(request, remind.parent.email, 'Faktura –');
  const issuedMailsBefore = await countMails(request, issued.parent.email);

  await openCampTab(page, s, 'invoices');

  await test.step('upomínka není u nově vystavené faktury, u odeslané ji pořadatel pošle s PDF', async () => {
    await expect(invoiceRow(page, issued)).toContainText('Vygenerovaná');
    // Upomínka, storno, náhled a vrácení platby jsou v menu ⋯ řádku (B-103): „není“ se ověřuje v otevřeném menu.
    expect(await invoiceRowActions(invoiceRow(page, issued))).not.toContain('Odeslat upomínku');
    const before = await countMails(request, remind.parent.email);
    await openInvoiceMenu(invoiceRow(page, remind));
    await invoiceRow(page, remind).getByTitle('Odeslat upomínku').click();
    await expect(toast(page, 'Upomínka byla odeslána.', 'success')).toBeVisible();
    const mail = await waitForNewMail(request, remind.parent.email, before);
    expect(mail.Subject).toBe(`Upomínka k faktuře – ${s.camp.name}`);
    expect(mail.Text).toContain('dosud nebyla uhrazena');
    expect(mail.Attachments.some((att) => att.ContentType === 'application/pdf'), 'upomínka nese fakturu v PDF').toBe(true);
    await expect(invoiceRow(page, remind)).toContainText('Odesláno');
  });

  await test.step('storno faktury, která se rodiči neposlala (jen „Vygenerovaná“)', async () => {
    await openInvoiceMenu(invoiceRow(page, issued));
    await invoiceRow(page, issued).getByTitle('Stornovat').click();
    await page.locator('[data-inv-cancel-modal]').getByRole('button', { name: 'Stornovat', exact: true }).click();
    await expect(toast(page, 'Faktura byla stornována.', 'success')).toBeVisible();
    await expect(invoiceRow(page, issued)).toContainText('Stornováno');
  });

  await test.step('storno odeslané faktury s důvodem: stav „Stornováno“, rodič dostane e-mail s důvodem', async () => {
    const before = await countMails(request, sent.parent.email);
    await openInvoiceMenu(invoiceRow(page, sent));
    await invoiceRow(page, sent).getByTitle('Stornovat').click();
    const dialog = page.locator('[data-inv-cancel-modal]');
    await expect(dialog.getByRole('heading', { name: 'Stornovat fakturu' })).toBeVisible();
    await dialog.getByPlaceholder('Zadejte důvod storna...').fill('Chybná částka, vystavíme novou.');
    await dialog.getByRole('button', { name: 'Stornovat', exact: true }).click();
    await expect(toast(page, 'Faktura byla stornována.', 'success')).toBeVisible();
    await expect(invoiceRow(page, sent)).toContainText('Stornováno');
    // Stornovanou fakturu už nejde odeslat, zaplatit, stornovat ani upomenout.
    const actions = await invoiceRowActions(invoiceRow(page, sent));
    for (const title of ['Odeslat e-mailem', 'Odeslat upomínku', 'Zaznamenat platbu', 'Stornovat']) {
      expect(actions, `u stornované faktury není „${title}“`).not.toContain(title);
    }
    const mail = await waitForNewMail(request, sent.parent.email, before);
    expect(mail.Subject).toBe(`Faktura stornována – ${s.camp.name}`);
    expect(mail.Text).toContain('Důvod storna: Chybná částka, vystavíme novou.');
  });

  await test.step('stavy faktur v API; rodič faktury, která se mu neposlala, o stornu e-mail nedostal', async () => {
    expect(await invoiceStatuses(request, s)).toMatchObject({
      [sent.child.lastName]: 'Cancelled',
      [issued.child.lastName]: 'Cancelled',
      [remind.child.lastName]: 'Sent',
    });
    // E-mail o stornu odeslané faktury (předchozí krok) vznikl až po stornu neodeslané: fronta je řazená, takže by
    // e-mail o jejím stornu už dorazil. Rodič od vystavení dostal jen potvrzení přihlášky.
    expect(await countMails(request, issued.parent.email)).toBe(issuedMailsBefore);
  });
  problems.assertClean();
});
