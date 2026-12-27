import type { APIRequestContext, Page } from '@playwright/test';
import * as api from '../../support/api';
import { bearer, useSession } from '../../support/auth';
import { E2E } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { expectOrganizerSender, mailAttachment, waitForMail } from '../../support/mailpit';
import { waitForAppReady } from '../../support/ready';
import { captureDownload, closeInvoiceMenu, openInvoiceMenu, toast } from '../../support/ui';

// Pořadatel zpracovává přihlášky přes UI: seznam účastníků (hledání, filtry), detail přihlášky (záložky, schválení,
// zamítnutí s důvodem), kontrola dokumentů, faktura (vystavení, odeslání s PDF, platba, vrácení), hromadné akce
// (změna stavu, e-mail s přílohou) a exporty (CSV, Excel, PDF přihlášek, tisk přihlášky).
// Každý test má vlastního pořadatele, tábor a přihlášky (seed přes API).

interface Seeded {
  org: api.OrganizerAccount;
  camp: api.OpenCamp;
  apps: api.ApplicationSeed[];
}

async function seedCampWithApplications(request: APIRequestContext, count: number): Promise<Seeded> {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const apps: api.ApplicationSeed[] = [];
  for (let i = 0; i < count; i++) apps.push(await api.seedSubmittedApplication(request, camp));
  return { org, camp, apps };
}

const fullName = (a: api.ApplicationSeed) => `${a.child.firstName} ${a.child.lastName}`;

/** Přehled → Tábory → řádek tábora → záložka Účastníci (SPA navigace jako uživatel). */
async function openParticipants(page: Page, s: Seeded) {
  await useSession(page, s.org);
  await page.goto('/organizer/dashboard');
  await waitForAppReady(page);
  await page.getByRole('navigation', { name: 'Hlavní navigace' }).getByRole('link', { name: 'Tábory' }).click();
  await waitForAppReady(page);
  await page.locator('tr', { hasText: s.camp.name }).first().click();
  await waitForAppReady(page);
  await page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Účastníci/ }).click();
  await waitForAppReady(page);
  await expect(page.locator('[data-tab="participants"]').getByRole('heading', { name: 'Účastníci' })).toBeVisible();
}

const rows = (page: Page) => page.locator('[data-participants-table] tbody tr');
const rowOf = (page: Page, a: api.ApplicationSeed) => rows(page).filter({ hasText: a.child.lastName });

async function openApplicationDetail(page: Page, s: Seeded, a: api.ApplicationSeed) {
  await openParticipants(page, s);
  await rowOf(page, a).click();
  await expect(page).toHaveURL(new RegExp(`/organizer/camps/${s.camp.campId}/participants/${a.applicationId}$`));
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: fullName(a) })).toBeVisible();
}

const detailTab = (page: Page, name: string) => page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: new RegExp(name) });
const statusSelect = (page: Page) => page.locator('select').filter({ has: page.locator('option', { hasText: 'Změnit stav...' }) });
const toolbar = (page: Page) => page.getByRole('toolbar', { name: 'Hromadné akce' });

test.describe('seznam a detail přihlášek', () => {
  test('seznam účastníků: hledání, filtr stavu a filtr platby', async ({ page, problems, request }) => {
    const s = await seedCampWithApplications(request, 3);
    const [approved, rejected, fresh] = s.apps;
    await api.setApplicationStatus(request, s.org, approved.applicationId, 'Approved');
    await api.setApplicationStatus(request, s.org, rejected.applicationId, 'Rejected', 'Naplněná kapacita oddílu.');
    await api.generateInvoice(request, s.org, approved.applicationId);

    await openParticipants(page, s);
    await expect(rows(page)).toHaveCount(3);

    const search = page.getByRole('textbox', { name: 'Hledat podle jména nebo e-mailu...' });
    await search.fill(fresh.child.lastName);
    await expect(rows(page)).toHaveCount(1);
    await expect(rows(page).first()).toContainText(fullName(fresh));
    await page.getByRole('button', { name: 'Vymazat hledání' }).click();
    await expect(rows(page)).toHaveCount(3);

    const status = page.locator('[data-part-status-filter]');
    for (const [value, app] of [['Approved', approved], ['Rejected', rejected], ['New', fresh]] as const) {
      await status.selectOption(value);
      await expect(rows(page)).toHaveCount(1);
      await expect(rows(page).first()).toContainText(fullName(app));
    }
    await status.selectOption('');

    const payment = page.locator('[data-part-payment-filter]');
    await payment.selectOption('not_sent');
    await expect(rows(page)).toHaveCount(1);
    await expect(rows(page).first()).toContainText(fullName(approved));
    // Fakturu dostane jen schválená přihláška: „Faktura nevystavena“ jsou schválené bez faktury (tady žádná), zamítnutá
    // a nová přihláška nemají ve sloupci Platba stav („—“).
    await payment.selectOption('no_invoice');
    await expect(rows(page)).toHaveCount(0);
    await expect(page.getByText('Žádní účastníci neodpovídají zadaným filtrům.')).toBeVisible();
    await payment.selectOption('');
    await expect(rowOf(page, rejected).locator('[data-payment-status]')).toHaveText('—');
    await expect(rowOf(page, fresh).locator('[data-payment-status]')).toHaveText('—');
    // Po schválení (záložka načte seznam znovu při každém zobrazení) ji filtr najde: schválená bez faktury.
    await api.setApplicationStatus(request, s.org, fresh.applicationId, 'Approved');
    await page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Přehled/ }).click();
    await waitForAppReady(page);
    await page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Účastníci/ }).click();
    await waitForAppReady(page);
    await page.locator('[data-part-payment-filter]').selectOption('no_invoice');
    await expect(rows(page)).toHaveCount(1);
    await expect(rowOf(page, fresh).locator('[data-payment-status]')).toHaveText('Faktura nevystavena');
    problems.assertClean();
  });

  test('detail přihlášky: záložky s údaji a schválení (e-mail rodiči)', async ({ page, problems, request }) => {
    const s = await seedCampWithApplications(request, 1);
    const [a] = s.apps;
    await openApplicationDetail(page, s, a);

    // Tábor vyžaduje rodné číslo (requireBirthNumber) → pořadatel ho v detailu vidí, stejně jako datum narození.
    await expect(page.getByText('15.06.2015')).toBeVisible();
    await expect(page.getByText(a.child.birthNumber)).toBeVisible();
    await detailTab(page, 'Zákonní zástupci').click();
    await expect(page.getByRole('heading', { name: 'Zákonný zástupce 1' })).toBeVisible();
    await expect(page.getByText('Nováková')).toBeVisible();
    await expect(page.getByText(a.parent.email)).toBeVisible();
    await detailTab(page, 'Souhlasy').click();
    await expect(page.locator('[data-consent-answer="dataProcessing"]')).toContainText(/zpracování osobních údajů/i);
    // U souhlasu je znění textu pořadatele, se kterým rodič souhlasil (pořadatel ho může později změnit).
    const wording = page.locator('[data-consent-given-text="processing"]');
    await wording.locator('summary').click();
    await expect(wording.locator('p')).toBeVisible();
    await expect(wording).toContainText(api.E2E_LEGAL.dataProcessing);
    await expect(page.getByText('Poznámka z e2e seedu.')).toBeVisible();
    await detailTab(page, 'Vlastní pole').click();
    await expect(page.getByText('Velikost trička')).toBeVisible();
    await detailTab(page, 'Faktura').click();
    await expect(page.getByText('Faktura zatím nebyla vystavena.')).toBeVisible();
    await detailTab(page, 'E-maily').click();
    await expect(page.locator('[data-conversation-subject]').filter({ hasText: /Přihláška přijata ke zpracování/ })).toBeVisible();

    await statusSelect(page).selectOption('Approved');
    const confirm = page.getByRole('dialog', { name: 'Potvrzení změny stavu' });
    await expect(confirm).toContainText('Opravdu chcete provést schválení přihlášky?');
    await confirm.getByRole('button', { name: 'Potvrdit' }).click();
    await expect(toast(page, 'Přihláška schválena')).toBeVisible();
    await expect(page.locator('main')).toContainText('Schváleno');

    const mail = await waitForMail(request, a.parent.email, 'Přihláška schválena');
    expect(mail.Subject).toBe(`Přihláška schválena – ${s.camp.name}`);
    // E-mail změny stavu odchází SMTP instance, odpověď rodiče jde na kontaktní e-mail pořadatele.
    await expectOrganizerSender(request, mail, { replyTo: s.org.email, replyToName: s.org.organizationName });
    problems.assertClean();
  });

  test('rozpracovanou (neodeslanou) přihlášku pořadatel nevidí v seznamu ani v detailu', async ({ page, problems, request }) => {
    const s = await seedCampWithApplications(request, 1);
    const [submitted] = s.apps;
    const draftParent = await api.registerParent(request);
    const draftChild = api.newChild();
    const draftId = await api.createApplication(request, draftParent, s.camp.campId);
    await api.fillApplication(request, draftParent, draftId, s.camp, draftChild);

    await openParticipants(page, s);
    await expect(rows(page)).toHaveCount(1);
    await expect(rows(page).first()).toContainText(fullName(submitted));
    await expect(rows(page).filter({ hasText: draftChild.lastName })).toHaveCount(0);
    const draft = await api.call(request, 'GET', `/api/applications/${draftId}`, { session: s.org, expectStatus: 404 });
    expect(await draft.json(), 'API pořadateli rozpracovanou přihlášku nevydá').toEqual({ error: 'Přihláška nenalezena.' });
    problems.assertClean();
  });

  test('tábor bez povinného rodného čísla: pořadatel rodné číslo dítěte nevidí (detail ani API)', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const a = await api.seedSubmittedApplication(request, camp);
    // Pořadatel rodné číslo vypne, až když ho jedna přihláška má: uložené číslo se nemaže, ale vidí ho už jen rodič.
    const before = await (await api.call(request, 'GET', `/api/camps/${camp.campId}`, { session: org })).json();
    const { name, startDate, endDate, capacity, price, currency } = before;
    await api.call(request, 'PUT', `/api/camps/${camp.campId}`, { session: org, data: { name, startDate, endDate, capacity, price, currency, requireBirthNumber: false } });
    await openApplicationDetail(page, { org, camp, apps: [a] }, a);

    await expect(page.getByText('15.06.2015')).toBeVisible();
    await expect(page.getByText(a.child.birthNumber)).toHaveCount(0);
    const asOrganizer = await (await api.call(request, 'GET', `/api/applications/${a.applicationId}/child`, { session: org })).json();
    expect(asOrganizer.birthNumber, 'API pořadateli rodné číslo nevrátí').toBeNull();
    const asParent = await (await api.call(request, 'GET', `/api/applications/${a.applicationId}/child`, { session: a.parent })).json();
    expect(asParent.birthNumber, 'rodič své zadané rodné číslo vidí').toBe(a.child.birthNumber);

    // Co přijde v poli, na které se akce neptá, server neuloží.
    const later = await api.seedSubmittedApplication(request, camp);
    const laterChild = await (await api.call(request, 'GET', `/api/applications/${later.applicationId}/child`, { session: later.parent })).json();
    expect(laterChild.birthNumber, 'rodné číslo poslané k akci, která ho nechce, se neuloží').toBeNull();
    problems.assertClean();
  });

  test('zamítnutí přihlášky s důvodem (důvod je v e-mailu rodiči)', async ({ page, problems, request }) => {
    const s = await seedCampWithApplications(request, 1);
    const [a] = s.apps;
    const reason = 'Termín je již plně obsazen, nabízíme náhradní turnus.';
    await openApplicationDetail(page, s, a);

    await statusSelect(page).selectOption('Rejected');
    const dialog = page.getByRole('dialog', { name: 'Důvod zamítnutí' });
    await expect(dialog.getByRole('button', { name: 'Zamítnout' })).toBeDisabled();
    await dialog.getByLabel(/^Důvod zamítnutí/).fill(reason);
    await dialog.getByRole('button', { name: 'Zamítnout' }).click();
    await expect(toast(page, 'Přihláška zamítnuta')).toBeVisible();
    await expect(page.locator('main')).toContainText('Zamítnuto');

    const mail = await waitForMail(request, a.parent.email, 'Přihláška zamítnuta');
    expect(mail.Subject).toBe(`Přihláška zamítnuta – ${s.camp.name}`);
    expect(mail.Text).toContain(reason);
    const detail = await (await api.call(request, 'GET', `/api/applications/${a.applicationId}`, { session: s.org })).json();
    expect(detail.status).toBe('Rejected');
    problems.assertClean();
  });

  test('kontrola dokumentů: schválení a zamítnutí s komentářem', async ({ page, problems, request }) => {
    const s = await seedCampWithApplications(request, 1);
    const [a] = s.apps;
    // Povinný dokument tábora rodič nahrál už před odesláním (seed: potvrzeni.pdf), druhý požadavek přibyl až po odeslání.
    const okDocId = a.uploadedDocumentId!;
    expect(okDocId, 'seed nahrál povinný dokument před odesláním').toBeTruthy();
    const secondDoc = await api.addRequiredDocument(request, s.org, s.camp.campId, 'Očkovací průkaz');
    const badDocId = await api.uploadApplicationDocument(request, a.parent, a.applicationId, secondDoc.id, {
      name: 'ockovani.pdf',
      mimeType: 'application/pdf',
      buffer: api.minimalPdf('Ockovani'),
    });

    await openApplicationDetail(page, s, a);
    await detailTab(page, 'Dokumenty').click();
    const okRow = page.locator(`[data-document-id="${okDocId}"]`);
    const badRow = page.locator(`[data-document-id="${badDocId}"]`);
    await expect(okRow).toContainText('potvrzeni.pdf');
    await expect(badRow).toContainText('ockovani.pdf');

    await okRow.getByTitle('Schválit').click();
    await expect(toast(page, 'Dokument schválen.')).toBeVisible();
    await expect(okRow).toContainText('Schváleno');

    await badRow.getByTitle('Zamítnout').click();
    const dialog = page.getByRole('dialog', { name: 'Zamítnutí dokumentu' });
    await dialog.getByLabel(/^Komentář/).fill('Chybí razítko lékaře.');
    await dialog.getByRole('button', { name: 'Zamítnout' }).click();
    await expect(toast(page, 'Dokument zamítnut.')).toBeVisible();
    await expect(badRow).toContainText('Zamítnuto');

    expect((await waitForMail(request, a.parent.email, 'Dokument schválen')).Subject).toBe(`Dokument schválen – potvrzeni.pdf (${s.camp.name})`);
    const rejectedMail = await waitForMail(request, a.parent.email, 'je potřeba opravit');
    expect(rejectedMail.Text).toContain('Chybí razítko lékaře.');
    // Zamítnutý dokument může rodič nahrát znovu.
    await api.uploadApplicationDocument(request, a.parent, a.applicationId, secondDoc.id, {
      name: 'ockovani-oprava.pdf',
      mimeType: 'application/pdf',
      buffer: api.minimalPdf('Oprava'),
    });
    problems.assertClean();
  });
});

test.describe('faktury', () => {
  test('vystavení faktury, odeslání e-mailem s PDF, zaznamenání platby a vrácení platby', async ({ page, problems, request }) => {
    test.slow(); // D-148: trvá přes 30 s i v klidu (4 workery), limit 60 s by při cizí zátěži nemíval rezervu
    const s = await seedCampWithApplications(request, 1);
    const [a] = s.apps;
    await api.setApplicationStatus(request, s.org, a.applicationId, 'Approved');

    await useSession(page, s.org);
    await page.goto(`/organizer/camps/${s.camp.campId}/invoices`);
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: 'Faktury' })).toBeVisible();

    await page.getByRole('button', { name: /Vygenerovat fakturu/ }).first().click();
    const generate = page.locator('[role=dialog]').filter({ has: page.getByRole('heading', { name: 'Vygenerovat fakturu' }) });
    await generate.locator('select').first().selectOption(a.applicationId);
    // D-054: výchozí šablona pořadatele {RRRR}{NNNN}, nový pořadatel začíná od 1; dialog číslo předem ukáže.
    const firstNumber = `${new Date().getFullYear()}0001`;
    await expect(generate.locator('[data-next-invoice-number]')).toHaveText(`Faktura dostane číslo ${firstNumber}.`);
    await generate.getByRole('button', { name: 'Vygenerovat', exact: true }).click();
    await expect(toast(page, `Faktura ${firstNumber} byla vystavena.`)).toBeVisible();
    const row = page.locator('[data-invoice-id]').filter({ hasText: a.child.lastName });
    await expect(row).toBeVisible();
    await expect(row).toContainText(/4\s500,00\s*Kč/);

    // B-029: přihláška s platnou fakturou se v dialogu už nenabízí (pravidlo hromadného vystavení); nahrazení = storno.
    await page.getByRole('button', { name: /Vygenerovat fakturu/ }).first().click();
    await expect(generate.locator('[data-generate-none]')).toContainText('Žádná schválená přihláška nečeká na fakturu.');
    await expect(generate.locator('select')).toHaveCount(0);
    await generate.getByRole('button', { name: 'Zrušit' }).click();
    await expect(generate).toHaveCount(0);

    await row.getByTitle('Odeslat e-mailem').click();
    await expect(toast(page, 'Faktura byla odeslána e-mailem.')).toBeVisible();
    await expect(row).toContainText('Odesláno');
    const invoiceMail = await waitForMail(request, a.parent.email, 'Faktura –');
    expect(invoiceMail.Subject).toBe(`Faktura – ${s.camp.name}`);
    const pdf = invoiceMail.Attachments.find((att) => att.ContentType === 'application/pdf');
    expect(pdf, 'faktura je v e-mailu jako PDF příloha').toBeTruthy();
    expect((await mailAttachment(request, invoiceMail, pdf!.PartID)).subarray(0, 5).toString('latin1')).toBe('%PDF-');

    await row.getByTitle('Zaznamenat platbu').click();
    const payment = page.locator('[role=dialog]').filter({ has: page.getByRole('heading', { name: 'Zaznamenat platbu' }) });
    await expect(payment.getByPlaceholder('Zadejte částku')).toHaveValue(/^4500/);
    await payment.getByRole('button', { name: 'Zaznamenat platbu' }).click();
    await expect(toast(page, 'Platba byla zaznamenána.')).toBeVisible();
    await expect(row).toContainText('Uhrazeno');
    expect((await waitForMail(request, a.parent.email, 'Platba přijata')).Subject).toBe(`Platba přijata – ${s.camp.name}`);

    // Vrácení platby: pořadatel ho musí umět provést z UI (u uhrazené faktury).
    // Vrátit platbu je v menu ⋯ řádku (B-103).
    await openInvoiceMenu(row);
    await expect.soft(row.getByTitle(/Vrátit platbu/), 'akce Vrátit platbu u uhrazené faktury').toBeVisible();
    await closeInvoiceMenu(row);
    const invoiceId = await row.getAttribute('data-invoice-id');
    await api.call(request, 'POST', `/api/invoices/${invoiceId}/refund`, { session: s.org, data: { refundReason: 'Storno účasti ze zdravotních důvodů.' } });
    expect((await waitForMail(request, a.parent.email, 'Platba vrácena')).Subject).toBe(`Platba vrácena – ${s.camp.name}`);
    await page.reload();
    await waitForAppReady(page);
    await expect(page.locator(`[data-invoice-id="${invoiceId}"]`)).toContainText('Odesláno');
    problems.assertClean();
  });

  test('souběžné vystavení faktur (různí pořadatelé i jeden pořadatel) dostane čísla a VS unikátní v řadě pořadatele (bez HTTP 500)', async ({ request }) => {
    // 3 pořadatelé × 2 schválené přihlášky: 6 souběžných faktur, z toho vždy dvě u téhož pořadatele. Každý pořadatel má
    // vlastní řadu (D-054) s atomickým čítačem (InvoiceNumberCounters), takže souběh nevyžaduje serializování workerů
    // a dva různí pořadatelé smějí mít stejné číslo.
    const seeds = await Promise.all([seedCampWithApplications(request, 2), seedCampWithApplications(request, 2), seedCampWithApplications(request, 2)]);
    const targets = seeds.flatMap((s) => s.apps.map((a) => ({ org: s.org, applicationId: a.applicationId })));
    for (const t of targets) await api.setApplicationStatus(request, t.org, t.applicationId, 'Approved');
    const responses = await Promise.all(
      targets.map((t) => request.post(`${E2E.apiUrl}/api/applications/${t.applicationId}/invoices/generate`, { headers: bearer(t.org), data: {} })),
    );
    expect(responses.map((r) => r.status()), 'všechny souběžné faktury se vystaví').toEqual(Array(targets.length).fill(201));
    const invoices = await Promise.all(responses.map(async (r) => (await r.json()) as { invoiceNumber: string; variableSymbol: string }));
    const numbers = invoices.map((i) => i.invoiceNumber);
    const symbols = invoices.map((i) => i.variableSymbol);
    for (const n of numbers) expect(n, 'formát čísla faktury (výchozí šablona {RRRR}{NNNN})').toMatch(/^\d{4}000[12]$/);
    for (const vs of symbols) expect(vs, 'variabilní symbol jen z číslic (nejvýš 10)').toMatch(/^\d{1,10}$/);
    for (const s of seeds) {
      const own = invoices.filter((_, i) => targets[i].org === s.org);
      const ownNumbers = own.map((i) => i.invoiceNumber).sort();
      expect(ownNumbers, `řada pořadatele bez díry a bez duplicity: ${ownNumbers.join(', ')}`).toEqual(
        [1, 2].map((n) => `${ownNumbers[0].slice(0, 4)}000${n}`),
      );
      expect(new Set(own.map((i) => i.variableSymbol)).size, 'variabilní symboly pořadatele jsou unikátní').toBe(own.length);
    }
  });
});

test.describe('hromadné akce a exporty', () => {
  test('hromadná změna stavu vybraných přihlášek', async ({ page, problems, request }) => {
    const s = await seedCampWithApplications(request, 3);
    const [first, second, untouched] = s.apps;
    await openParticipants(page, s);
    await rowOf(page, first).locator('input[type=checkbox]').check();
    await rowOf(page, second).locator('input[type=checkbox]').check();
    await expect(toolbar(page)).toContainText('2');

    await toolbar(page).getByRole('button', { name: /Změnit stav/ }).click();
    const modal = page.locator('[data-bulk-status-modal]');
    await expect(modal.locator('[data-bulk-status-count]')).toContainText('Změnit stav pro 2 vybrané účastníky.');
    await modal.locator('[data-bulk-status-select]').selectOption('Approved');
    await modal.locator('[data-bulk-status-submit]').click();
    await expect(toast(page, 'Stav změněn: 2 úspěšně, 0 chyb')).toBeVisible();
    // Přímo štítek stavu: podřetězec „Nová“ by prošel i na příjmení dítěte ze seedu („Novák…“).
    await expect(rowOf(page, first).getByText('Schváleno', { exact: true })).toBeVisible();
    await expect(rowOf(page, second).getByText('Schváleno', { exact: true })).toBeVisible();
    await expect(rowOf(page, untouched).getByText('Nová', { exact: true })).toBeVisible();

    for (const [app, expected] of [[first, 'Approved'], [second, 'Approved'], [untouched, 'New']] as const) {
      const detail = await (await api.call(request, 'GET', `/api/applications/${app.applicationId}`, { session: s.org })).json();
      expect(detail.status).toBe(expected);
    }
    await waitForMail(request, first.parent.email, 'Přihláška schválena');
    await waitForMail(request, second.parent.email, 'Přihláška schválena');
    problems.assertClean();
  });

  test('hromadný e-mail s přílohou všem vybraným rodičům', async ({ page, problems, request }) => {
    test.slow(); // D-148: trvá přes 30 s i v klidu (4 workery), limit 60 s by při cizí zátěži nemíval rezervu
    const s = await seedCampWithApplications(request, 2);
    const subject = `e2e Informace k odjezdu ${api.uid()}`;
    await openParticipants(page, s);
    await page.getByRole('checkbox', { name: 'Vybrat vše' }).check();
    await toolbar(page).getByRole('button', { name: /Odeslat e-mail/ }).click();

    const modal = page.locator('[data-bulk-email-modal]');
    await expect(modal.locator('[data-bulk-email-count]')).toContainText('Odeslat e-mail 2 vybraným účastníkům.');
    await modal.locator('[data-bulk-email-subject]').fill(subject);
    await modal.locator('[data-bulk-email-body]').fill('Sraz v 8:00 na nádraží.\nS sebou kartičku pojišťovny.');
    await modal.locator('[data-bulk-email-file-input]').setInputFiles({ name: 'program.pdf', mimeType: 'application/pdf', buffer: api.minimalPdf('Program tabora') });
    await expect(modal.locator('[data-bulk-email-file-name]')).toHaveText('program.pdf');
    await modal.locator('[data-bulk-email-submit]').click();
    await expect(toast(page, 'E-mail odeslán 2 příjemcům.')).toBeVisible();

    for (const app of s.apps) {
      const mail = await waitForMail(request, app.parent.email, subject);
      expect(mail.Subject).toBe(subject);
      expect(mail.Text).toContain('Sraz v 8:00 na nádraží.');
      // Hromadný e-mail odchází SMTP instance, odpověď rodiče jde na kontaktní e-mail pořadatele.
      await expectOrganizerSender(request, mail, { replyTo: s.org.email, replyToName: s.org.organizationName });
      const attachment = mail.Attachments.find((att) => att.FileName === 'program.pdf');
      expect(attachment, 'příloha program.pdf').toBeTruthy();
      expect(attachment!.ContentType).toBe('application/pdf');
      expect((await mailAttachment(request, mail, attachment!.PartID)).subarray(0, 5).toString('latin1')).toBe('%PDF-');
    }
    problems.assertClean();
  });

  test('exporty účastníků: CSV, Excel, PDF přihlášek, vybraní účastníci a tisk přihlášky', async ({ page, problems, request }) => {
    const s = await seedCampWithApplications(request, 2);
    const [first, second] = s.apps;
    await openParticipants(page, s);
    const campApi = `/api/camps/${s.camp.campId}/participants`;

    const exportItem = async (item: string) => {
      // Menu se zavírá až při ztrátě fokusu → nejdřív klik mimo a počkat na zavření, pak otevřít znovu.
      const menu = page.locator('[data-export-dropdown-menu]');
      await page.locator('[data-tab="participants"]').getByRole('heading', { name: 'Účastníci' }).click();
      await expect(menu).toBeHidden();
      await page.locator('[data-export-dropdown-toggle]').click();
      await expect(menu).toBeVisible();
      await page.locator(item).click();
    };
    const csv = await captureDownload(page, /\/participants\/export(\?|$)/, () => exportItem('[data-export-csv-button]'));
    expect(csv.contentType).toContain('text/csv');
    const csvText = csv.body.toString('utf8');
    expect(csvText).toContain('Jméno');
    expect(csvText).toContain(first.child.lastName);
    expect(csvText).toContain(second.child.lastName);

    const excel = await captureDownload(page, `${campApi}/export-excel`, () => exportItem('[data-export-excel-button]'));
    expect(excel.contentType).toContain('application/vnd.openxmlformats-officedocument.spreadsheetml.sheet');
    expect(excel.body.subarray(0, 2).toString('latin1')).toBe('PK');

    const forms = await captureDownload(page, `${campApi}/export-print-forms`, () => exportItem('[data-export-pdf-button]'));
    expect(forms.contentType).toContain('application/zip');
    expect(forms.body.subarray(0, 2).toString('latin1')).toBe('PK');
    expect(forms.body.length).toBeGreaterThan(500);

    // Export jen vybraných účastníků.
    await rowOf(page, first).locator('input[type=checkbox]').check();
    await page.locator('[data-bulk-export-toggle]').click();
    const selected = await captureDownload(page, `${campApi}/export-selected`, () => page.locator('[data-bulk-export-csv]').click());
    const selectedText = selected.body.toString('utf8');
    expect(selectedText).toContain(first.child.lastName);
    expect(selectedText).not.toContain(second.child.lastName);

    // Tisk jedné přihlášky z detailu.
    await rowOf(page, first).locator('td').nth(1).click();
    await expect(page).toHaveURL(new RegExp(`/participants/${first.applicationId}$`));
    await waitForAppReady(page);
    const printForm = await captureDownload(page, `/api/applications/${first.applicationId}/print-form`, () => page.getByTitle('Tisk přihlášky').click());
    expect(printForm.contentType).toContain('application/pdf');
    expect(printForm.body.subarray(0, 5).toString('latin1')).toBe('%PDF-');
    problems.assertClean();
  });
});
