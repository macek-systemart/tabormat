import type { APIRequestContext, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { deliverToInbox } from '../../support/inbox';
import { messageIdOf, waitForMail } from '../../support/mailpit';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { threadMessages } from '../../support/thread';
import { captureDownload, toast } from '../../support/ui';

// D-098, D-102 (E3b-2): rodič odpoví s přílohami na e-mail, který dostal; odpověď dojde do schránky pořadatele (stažení z jeho
// schránky, support/inbox.ts), sama se přiřadí k přihlášce podle vlákna (In-Reply-To nese Message-Id e-mailu přihlášky) a pořadatel z ní uloží přílohy: jednu jako dokument požadovaný táborem, druhou jako „Další
// soubor“ s poznámkou. Spec ověřuje, co z toho vidí pořadatel (konverzace v záložce E-maily, záložka Dokumenty, odebrání
// dokumentu, stažení a smazání souboru) a co rodič (dokument a „Další soubory“ bez poznámky, jen ke stažení).
// Uložení příloh jde přes API schránky (UI schránky je jiný krok, E3b-1); tady se ověřují stránky přihlášky.
// Dál (D-103, balík C): rodič přidá k odeslané přihlášce vlastní soubor a smaže ho (B-290), pořadatel přidá soubor ručně
// s poznámkou a u souboru od rodiče vidí „Přidal rodič“ (B-291), v záložce E-maily má konverzace náhled,
// po otevření celé texty a odpověď přímo pod nimi (B-292).
// Každý test má vlastního pořadatele, tábor a přihlášku (seed přes API a schránku v GreenMailu).

interface MailAttachment {
  name: string;
  mimeType: string;
  content: Buffer;
}

interface Mailed {
  org: api.OrganizerAccount;
  camp: api.OpenCamp;
  app: api.ApplicationSeed;
  /** Dokument požadovaný táborem až po odeslání přihlášky (přihláška k němu ještě nic nemá). */
  vaccination: api.RequiredDocument;
  emailId: string;
  subject: string;
  /** Příloha, která se uloží jako dokument `vaccination`. */
  pdf: MailAttachment;
  /** Příloha, která se uloží jako „Další soubor“ s poznámkou `NOTE`. */
  txt: MailAttachment;
}

const NOTE = 'Rodic hlasi alergii na orechy';

const fullName = (a: api.ApplicationSeed) => `${a.child.firstName} ${a.child.lastName}`;

/** Přihláška, ke které rodič odpověděl e-mailem se dvěma přílohami; vrací se, až je e-mail ve schránce přiřazený k přihlášce. */
async function seedMailedApplication(request: APIRequestContext): Promise<Mailed> {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const app = await api.seedSubmittedApplication(request, camp);
  const vaccination = await api.addRequiredDocument(request, org, camp.campId, 'Očkovací průkaz', false);

  // Odpověď rodiče na potvrzovací e-mail: In-Reply-To nese jeho Message-Id, podle kterého API odpověď přiřadí k přihlášce.
  const confirmationId = await messageIdOf(request, await waitForMail(request, app.parent.email, 'Přihláška přijata ke zpracování'));

  const subject = `Ockovani a alergie ${api.uid()}`;
  const pdf = { name: 'ockovani.pdf', mimeType: 'application/pdf', content: api.minimalPdf('Ockovani e2e') };
  const txt = { name: 'alergie.txt', mimeType: 'text/plain', content: Buffer.from('Alergie: orechy a pyl.\n', 'ascii') };
  await deliverToInbox(request, org, {
    from: app.parent.email,
    subject,
    body: 'Dobry den, posilam ockovani a informaci o alergii.',
    attachments: [pdf, txt].map((a) => ({ filename: a.name, contentType: a.mimeType, content: a.content })),
    inReplyTo: confirmationId,
  });

  // Zpracování běží na pozadí API; přiřazení podle vlákna je hotové, až zpráva ve schránce patří k přihlášce.
  let emailId = '';
  await expect
    .poll(
      async () => {
        const list = await (
          await api.call(request, 'GET', `/api/organizers/${org.organizerId}/inbox?applicationId=${app.applicationId}&pageSize=100`, { session: org })
        ).json();
        emailId = (list.items as Array<{ id: string }>)[0]?.id ?? '';
        return list.totalCount as number;
      },
      { message: 'e-mail rodiče se přiřadí k přihlášce', timeout: 30_000 },
    )
    .toBe(1);

  return { org, camp, app, vaccination, emailId, subject, pdf, txt };
}

/** Uloží přílohy e-mailu: PDF jako dokument, TXT jako „Další soubor“ s poznámkou (API schránky, jako to udělá UI Pošty). */
async function saveAttachments(request: APIRequestContext, m: Mailed): Promise<void> {
  const detail = await (await api.call(request, 'GET', `/api/organizers/${m.org.organizerId}/inbox/${m.emailId}`, { session: m.org })).json();
  const attachments = detail.attachments as Array<{ id: string; fileName: string }>;
  const idOf = (name: string) => attachments.find((a) => a.fileName === name)!.id;
  expect(attachments.map((a) => a.fileName).sort(), 'obě přílohy jsou u e-mailu').toEqual([m.pdf.name, m.txt.name].sort());

  await api.call(request, 'POST', `/api/organizers/${m.org.organizerId}/inbox/${m.emailId}/attachments/${idOf(m.pdf.name)}/save-as-document`, {
    session: m.org,
    data: { applicationId: m.app.applicationId, requiredDocumentId: m.vaccination.id, approve: false },
    expectStatus: 201,
  });
  await api.call(request, 'POST', `/api/organizers/${m.org.organizerId}/inbox/${m.emailId}/attachments/${idOf(m.txt.name)}/save-as-file`, {
    session: m.org,
    data: { applicationId: m.app.applicationId, note: NOTE },
    expectStatus: 201,
  });
}

/** Detail přihlášky pořadatele na dané záložce (přímý odkaz, jako z přehledů). */
async function openOrganizerTab(page: Page, m: Mailed, tab: 'emails' | 'documents') {
  await useSession(page, m.org);
  await page.goto(`/organizer/camps/${m.camp.campId}/participants/${m.app.applicationId}?tab=${tab}`);
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: fullName(m.app) })).toBeVisible();
}

test.describe('e-mail rodiče s přílohami u přihlášky', () => {
  test('konverzace: odeslaný e-mail, přijatý e-mail s odkazem do Pošty a odpověď pořadatele', async ({ page, problems, request }) => {
    const m = await seedMailedApplication(request);
    await openOrganizerTab(page, m, 'emails');
    const entry = page.locator('[data-conversation-entry]');
    const messages = threadMessages(entry);

    await test.step('odeslané potvrzení a e-mail rodiče jsou jedna konverzace s nepřečtenou zprávou', async () => {
      await expect(entry).toHaveCount(1);
      await expect(entry.locator('[data-conversation-subject]')).toContainText('Přihláška přijata ke zpracování');
      await expect(entry.locator('[data-conversation-with]')).toContainText(m.app.parent.email);
      await expect(entry.locator('[data-conversation-count]')).toHaveText('2 zprávy');
      await expect(entry.locator('[data-conversation-unread]')).toContainText('1 nepřečtená');
      await expect(entry.locator('[data-conversation-attachments]')).toBeVisible();
      // Stav doručení je „co víme“: předáno k odeslání nebo odesláno (e2e stack odesílá do Mailpitu), nikdy „doručeno“.
      await expect(entry.locator('[data-delivery-status]')).toContainText(/Předáno k odeslání|Odesláno/);
      await expect(entry.locator('[data-delivery-hint]')).toHaveCount(0);
    });

    await test.step('po otevření je přijatý e-mail rozbalený pod sbaleným potvrzením a vede do Pošty', async () => {
      await entry.locator('[data-conversation-toggle]').click();
      await expect(messages).toHaveCount(2);
      await expect(messages.first()).toHaveAttribute('data-direction', 'outgoing');
      await expect(messages.first()).toHaveAttribute('data-expanded', 'false');
      const incoming = messages.last();
      await expect(incoming).toHaveAttribute('data-direction', 'incoming');
      await expect(incoming).toHaveAttribute('data-expanded', 'true');
      await expect(incoming.locator('[data-thread-message-subject]')).toHaveText(m.subject);
      await expect(incoming.locator('[data-inbox-from]')).toContainText(m.app.parent.email);
      await expect(incoming.locator('[data-inbox-attachment]')).toHaveCount(2);
      await expect(incoming.locator('a[data-open-in-inbox]')).toHaveAttribute('href', `/organizer/inbox/${m.emailId}`);
    });

    await test.step('odpověď pořadatele ze Pošty je v konverzaci jednou, jako odeslaná zpráva', async () => {
      await api.call(request, 'POST', `/api/organizers/${m.org.organizerId}/inbox/${m.emailId}/reply`, {
        session: m.org,
        multipart: { Body: 'Dobry den, dekujeme, soubory mame.' },
        expectStatus: 202,
      });
      const reply = await waitForMail(request, m.app.parent.email, `Re: ${m.subject}`);
      expect(reply.Text, 'odpověď došla rodiči').toContain('soubory mame');

      // Záložka načítá při každém zobrazení: přepnutí pryč a zpět ukáže odpověď.
      await page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Dokumenty/ }).click();
      await page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /E-maily/ }).click();
      await expect(entry.locator('[data-conversation-count]')).toHaveText('3 zprávy');
      await expect(entry.locator('[data-conversation-preview]')).toHaveText('Odchozí: Dobry den, dekujeme, soubory mame.');
      await expect(entry.locator('[data-delivery-status]')).toContainText(/Předáno k odeslání|Odesláno/);
      await entry.locator('[data-conversation-toggle]').click();
      await expect(messages).toHaveCount(3);
      const answer = messages.last();
      await expect(answer).toHaveAttribute('data-direction', 'outgoing');
      await expect(answer.locator('[data-thread-message-subject]')).toHaveText(`Re: ${m.subject}`);
      await expect(answer.locator('[data-inbox-text]')).toHaveText('Dobry den, dekujeme, soubory mame.');
    });

    expect(await seriousA11yViolations(page), 'axe na konverzaci').toEqual([]);
    await expectNoHorizontalOverflow(page, 'detail přihlášky, záložka E-maily');
    problems.assertClean();
  });

  test('pořadatel: dokument z e-mailu jde odebrat, „Další soubor“ stáhnout a smazat', async ({ page, problems, request }) => {
    const m = await seedMailedApplication(request);
    await saveAttachments(request, m);
    await openOrganizerTab(page, m, 'documents');

    const documents = page.locator('[data-document-id]');
    const saved = documents.filter({ hasText: 'Očkovací průkaz' });
    const parents = documents.filter({ hasText: 'Potvrzení o bezinfekčnosti' });
    const files = page.locator('[data-application-files]');

    await test.step('dokument z e-mailu nese štítek a „Odebrat“, dokument rodiče ne', async () => {
      await expect(documents).toHaveCount(2);
      await expect(saved).toContainText(m.pdf.name);
      await expect(saved.locator('[data-uploaded-by-organizer]')).toContainText('Nahrál pořadatel');
      await expect(saved.locator('[data-remove-document]')).toBeVisible();
      await expect(parents.locator('[data-uploaded-by-organizer]')).toHaveCount(0);
      await expect(parents.locator('[data-remove-document]')).toHaveCount(0);
    });

    await test.step('„Další soubory“: soubor z e-mailu s poznámkou a stažení', async () => {
      await expect(files.getByRole('heading', { name: 'Další soubory' })).toBeVisible();
      const row = files.locator('[data-file-id]');
      await expect(row).toHaveCount(1);
      await expect(row).toContainText(m.txt.name);
      await expect(row).toContainText('Z e-mailu');
      await expect(row.locator('[data-file-note]')).toContainText(`Poznámka (vidíte jen vy): ${NOTE}`);

      const download = await captureDownload(page, '/files/', () => row.locator('[data-download-file]').click());
      expect(download.body.equals(m.txt.content), 'stažený soubor je příloha e-mailu').toBe(true);
      await expect(toast(page, 'Soubor byl stažen.', 'success')).toBeVisible();
    });

    expect(await seriousA11yViolations(page), 'axe na záložce Dokumenty s dalšími soubory').toEqual([]);
    await expectNoHorizontalOverflow(page, 'detail přihlášky, záložka Dokumenty');

    await test.step('odebrání dokumentu: zrušení nic nezmění, potvrzení dokument odebere', async () => {
      const dialog = page.getByRole('dialog', { name: 'Odebrat dokument' });
      await saved.locator('[data-remove-document]').click();
      await expect(dialog).toContainText(m.pdf.name);
      await dialog.locator('[data-cancel]').click();
      await expect(dialog).toHaveCount(0);
      await expect(documents).toHaveCount(2);

      await saved.locator('[data-remove-document]').click();
      await dialog.locator('[data-confirm]').click();
      await expect(toast(page, 'Dokument byl odebrán.', 'success')).toBeVisible();
      await expect(documents).toHaveCount(1);
      await expect(documents).toContainText('Potvrzení o bezinfekčnosti');
      const left = await (await api.call(request, 'GET', `/api/applications/${m.app.applicationId}/documents`, { session: m.org })).json();
      expect((left as Array<{ fileName: string }>).map((d) => d.fileName), 'dokument rodiče zůstal').toEqual(['potvrzeni.pdf']);
    });

    await test.step('smazání souboru: potvrzení soubor smaže a sekce je prázdná', async () => {
      const dialog = page.getByRole('dialog', { name: 'Smazat soubor' });
      await files.locator('[data-delete-file]').click();
      await expect(dialog).toContainText(m.txt.name);
      await dialog.locator('[data-confirm]').click();
      await expect(toast(page, 'Soubor byl smazán.', 'success')).toBeVisible();
      await expect(files.locator('[data-file-id]')).toHaveCount(0);
      await expect(files).toContainText('Žádné další soubory');
      const left = await (await api.call(request, 'GET', `/api/applications/${m.app.applicationId}/files`, { session: m.org })).json();
      expect(left, 'soubor je i na serveru pryč').toEqual([]);
    });

    problems.assertClean();
  });

  test('rodič: vidí dokument z e-mailu a „Další soubory“ ke stažení, bez poznámky pořadatele', async ({ page, problems, request }) => {
    const m = await seedMailedApplication(request);
    await useSession(page, m.app.parent);
    await page.goto(`/parent/applications/${m.app.applicationId}`);
    await waitForAppReady(page);
    const tab = page.locator('[data-tab-content="documents"]');
    const documentsTab = page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Dokumenty/ });
    const waitForFiles = () => page.waitForResponse((r) => r.url().endsWith(`/api/applications/${m.app.applicationId}/files`) && r.request().method() === 'GET');
    const initialFiles = waitForFiles();
    await documentsTab.click();
    expect((await initialFiles).status()).toBe(200);
    await expect(page).toHaveURL(/\?tab=documents$/);

    await test.step('bez uložených příloh nabízí sekce „Další soubory“ jen přidání vlastního souboru', async () => {
      await expect(tab.locator(`article[data-required-document-id="${m.vaccination.id}"]`)).toBeVisible();
      const files = tab.locator('[data-application-files]');
      await expect(files.getByRole('heading', { name: 'Další soubory' })).toBeVisible();
      await expect(files.locator('[data-file-id]')).toHaveCount(0);
      await expect(files.locator('[data-add-file]')).toBeVisible();
    });

    await saveAttachments(request, m);
    const updatedFiles = waitForFiles();
    await page.reload();
    await waitForAppReady(page);
    expect((await updatedFiles).status()).toBe(200);
    await expect(documentsTab).toHaveAttribute('aria-selected', 'true');

    await test.step('dokument uložený pořadatelem je u požadovaného dokumentu', async () => {
      const article = tab.locator(`article[data-required-document-id="${m.vaccination.id}"]`);
      await expect(article).toContainText(m.pdf.name);
      await expect(article.locator('[data-doc-uploaded]')).toBeVisible();
    });

    await test.step('„Další soubory“: soubor ke stažení, bez poznámky a bez mazání', async () => {
      const files = tab.locator('[data-application-files]');
      await expect(files.getByRole('heading', { name: 'Další soubory' })).toBeVisible();
      const row = files.locator('[data-file-id]');
      await expect(row).toHaveCount(1);
      await expect(row).toContainText(m.txt.name);
      await expect(files).not.toContainText(NOTE);
      await expect(files.locator('[data-delete-file]')).toHaveCount(0);
      await expect(files, 'soubor, který uložil pořadatel, rodič smazat nemůže').not.toContainText('přidali jste vy');

      const download = await captureDownload(page, '/files/', () => row.locator('[data-download-file]').click());
      expect(download.body.equals(m.txt.content), 'stažený soubor je příloha e-mailu').toBe(true);
    });

    expect(await seriousA11yViolations(page), 'axe na záložce Dokumenty rodiče').toEqual([]);
    await expectNoHorizontalOverflow(page, 'detail přihlášky rodiče, záložka Dokumenty');
    problems.assertClean();
  });

  test('rodič: přidá k odeslané přihlášce vlastní soubor, stáhne ho a smaže', async ({ page, problems, request }) => {
    const m = await seedMailedApplication(request);
    await useSession(page, m.app.parent);
    await page.goto(`/parent/applications/${m.app.applicationId}`);
    await waitForAppReady(page);
    await page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Dokumenty/ }).click();
    const files = page.locator('[data-tab-content="documents"] [data-application-files]');
    const row = files.locator('[data-file-id]');
    const pdf = api.minimalPdf('Rozvrh e2e');

    await test.step('sekce říká, že pořadatel soubor uvidí, ale e-mail o něm nedostane', async () => {
      await expect(files.getByRole('heading', { name: 'Další soubory' })).toBeVisible();
      await expect(files).toContainText('Pořadatel přidaný soubor uvidí, ale e-mail o něm nedostane.');
      await expect(row).toHaveCount(0);
    });

    await test.step('soubor jde přidat: typy a limit stojí u pole, soubor se objeví s popiskem „přidali jste vy“', async () => {
      await files.locator('[data-add-file]').click();
      await expect(files.locator('[data-add-file-form] [data-upload-hint]')).toContainText('(max. 20 MB)');
      await files.locator('[data-add-file-form] input[type="file"]').setInputFiles({ name: 'rozvrh.pdf', mimeType: 'application/pdf', buffer: pdf });
      await expect(toast(page, 'Soubor byl přidán k přihlášce.', 'success')).toBeVisible();
      await expect(row).toHaveCount(1);
      await expect(row).toContainText('rozvrh.pdf');
      await expect(row).toContainText('přidali jste vy');
      await expect(files.locator('[data-add-file-form]')).toHaveCount(0);
    });

    await test.step('soubor je u pořadatele jako soubor rodiče a bez poznámky', async () => {
      const list = (await (await api.call(request, 'GET', `/api/applications/${m.app.applicationId}/files`, { session: m.org })).json()) as Array<{
        fileName: string;
        source: string;
        note: string | null;
      }>;
      expect(list.map((f) => [f.fileName, f.source, f.note])).toEqual([['rozvrh.pdf', 'Parent', null]]);
    });

    await test.step('stažení vrátí nahraný soubor', async () => {
      const download = await captureDownload(page, '/files/', () => row.locator('[data-download-file]').click());
      expect(download.body.equals(pdf), 'stažený soubor je ten nahraný').toBe(true);
    });

    expect(await seriousA11yViolations(page), 'axe na záložce Dokumenty rodiče s vlastním souborem').toEqual([]);
    await expectNoHorizontalOverflow(page, 'detail přihlášky rodiče, záložka Dokumenty');

    await test.step('smazání: zrušení nic nezmění, potvrzení soubor smaže', async () => {
      const dialog = page.getByRole('dialog', { name: 'Smazat soubor' });
      await row.locator('[data-delete-file]').click();
      await expect(dialog).toContainText('rozvrh.pdf');
      await dialog.locator('[data-cancel]').click();
      await expect(dialog).toHaveCount(0);
      await expect(row).toHaveCount(1);

      await row.locator('[data-delete-file]').click();
      await dialog.locator('[data-confirm]').click();
      await expect(toast(page, 'Soubor byl smazán.', 'success')).toBeVisible();
      await expect(row).toHaveCount(0);
      const left = await (await api.call(request, 'GET', `/api/applications/${m.app.applicationId}/files`, { session: m.org })).json();
      expect(left, 'soubor je i na serveru pryč').toEqual([]);
    });

    problems.assertClean();
  });

  test('pořadatel: přidá soubor ručně s poznámkou, u souboru od rodiče vidí „Přidal rodič“', async ({ page, problems, request }) => {
    const m = await seedMailedApplication(request);
    const parentPdf = api.minimalPdf('Od rodice e2e');
    await api.call(request, 'POST', `/api/applications/${m.app.applicationId}/files/by-parent`, {
      session: m.app.parent,
      multipart: { file: { name: 'od-rodice.pdf', mimeType: 'application/pdf', buffer: parentPdf } },
      expectStatus: 201,
    });
    await openOrganizerTab(page, m, 'documents');
    const files = page.locator('[data-application-files]');
    const rows = files.locator('[data-file-id]');
    const rozvrh = Buffer.from('Rozvrh tabora: snidane v 8.\n', 'ascii');

    await test.step('soubor od rodiče nese popisek „Přidal rodič“, bez poznámky', async () => {
      await expect(rows).toHaveCount(1);
      await expect(rows).toContainText('od-rodice.pdf');
      await expect(rows).toContainText('Přidal rodič');
      await expect(rows.locator('[data-file-note]')).toHaveCount(0);
    });

    await test.step('Přidat soubor: bez souboru dialog řekne, co chybí, a nic se neodešle', async () => {
      await files.locator('[data-add-file]').click();
      const dialog = page.getByRole('dialog', { name: 'Přidat další soubor' });
      await expect(dialog).toContainText('Rodič ho uvidí a může stáhnout, e-mail o tom ale nedostane.');
      await dialog.locator('[data-application-file-add-save]').click();
      await expect(dialog.locator('[data-application-file-add-error]')).toContainText('Vyberte soubor, který chcete přidat.');
      await expect(rows).toHaveCount(1);
    });

    await test.step('nepovolený typ se odmítne hned při výběru', async () => {
      const dialog = page.getByRole('dialog', { name: 'Přidat další soubor' });
      await dialog.locator('input[type="file"]').setInputFiles({ name: 'program.exe', mimeType: 'application/octet-stream', buffer: Buffer.from('MZ') });
      await expect(dialog.locator('[data-upload-error]')).toContainText('nepodporovaný typ');
      await expect(dialog.locator('[data-application-file-add-selected]')).toHaveCount(0);
    });

    await test.step('soubor s poznámkou se přidá jako „Přidáno ručně“', async () => {
      const dialog = page.getByRole('dialog', { name: 'Přidat další soubor' });
      await dialog.locator('input[type="file"]').setInputFiles({ name: 'rozvrh.txt', mimeType: 'text/plain', buffer: rozvrh });
      await expect(dialog.locator('[data-application-file-add-selected]')).toContainText('rozvrh.txt');
      await dialog.getByLabel('Poznámka').fill('Rozvrh poslat ostatnim vedoucim');
      expect(await seriousA11yViolations(page), 'axe na dialogu Přidat soubor').toEqual([]);
      await dialog.locator('[data-application-file-add-save]').click();
      await expect(toast(page, 'Soubor byl přidán.', 'success')).toBeVisible();
      await expect(dialog).toHaveCount(0);
      await expect(rows).toHaveCount(2);
      const added = rows.filter({ hasText: 'rozvrh.txt' });
      await expect(added).toContainText('Přidáno ručně');
      await expect(added.locator('[data-file-note]')).toContainText('Poznámka (vidíte jen vy): Rozvrh poslat ostatnim vedoucim');

      const download = await captureDownload(page, '/files/', () => added.locator('[data-download-file]').click());
      expect(download.body.equals(rozvrh), 'stažený soubor je ten přidaný').toBe(true);
    });

    await test.step('rodič soubor vidí, poznámku ne, a smazat ho nemůže', async () => {
      const list = (await (await api.call(request, 'GET', `/api/applications/${m.app.applicationId}/files`, { session: m.app.parent })).json()) as Array<{
        fileName: string;
        source: string;
        note: string | null;
      }>;
      expect(list.map((f) => [f.fileName, f.source, f.note]).sort()).toEqual([
        ['od-rodice.pdf', 'Parent', null],
        ['rozvrh.txt', 'Organizer', null],
      ]);
    });

    await test.step('pořadatel smaže i soubor od rodiče (po potvrzení, s upozorněním, že rodič se nedozví)', async () => {
      const dialog = page.getByRole('dialog', { name: 'Smazat soubor' });
      await rows.filter({ hasText: 'od-rodice.pdf' }).locator('[data-delete-file]').click();
      await expect(dialog).toContainText('Soubor přidal rodič; o smazání se nedozví.');
      await dialog.locator('[data-confirm]').click();
      await expect(toast(page, 'Soubor byl smazán.', 'success')).toBeVisible();
      await expect(rows).toHaveCount(1);
    });

    expect(await seriousA11yViolations(page), 'axe na záložce Dokumenty s dalšími soubory').toEqual([]);
    await expectNoHorizontalOverflow(page, 'detail přihlášky, záložka Dokumenty');
    problems.assertClean();
  });

  test('e-maily: náhled, celý text a odpověď přímo v záložce, odpověď se hned ukáže', async ({ page, problems, request }) => {
    const m = await seedMailedApplication(request);
    await openOrganizerTab(page, m, 'emails');
    const entry = page.locator('[data-conversation-entry]');
    const incoming = entry.locator(`[data-message-id="${m.emailId}"]`);
    const reply = `Dobry den, dekujeme, ockovani mame ${api.uid()}.`;

    await test.step('konverzace má náhled poslední zprávy a příchod na záložku ji nepřečte', async () => {
      await expect(entry).toHaveCount(1);
      await expect(entry.locator('[data-conversation-preview]')).toContainText('Dobry den, posilam ockovani a informaci o alergii.');
      await expect(entry.locator('[data-conversation-unread]')).toBeVisible();
      const detail = await (await api.call(request, 'GET', `/api/organizers/${m.org.organizerId}/inbox/${m.emailId}`, { session: m.org })).json();
      expect(detail.isRead, 'záložka sama e-mail nepřečte').toBe(false);
    });

    await test.step('otevření konverzace ukáže celý text, označí e-mail za přečtený a nabídne odpověď', async () => {
      await entry.locator('[data-conversation-toggle]').click();
      await expect(incoming.locator('[data-inbox-text]')).toContainText('Dobry den, posilam ockovani a informaci o alergii.');
      await expect(entry.locator('[data-conversation-unread]')).toHaveCount(0);
      await expect(entry.locator('[data-inbox-reply-address]')).toHaveText(m.app.parent.email);
      const detail = await (await api.call(request, 'GET', `/api/organizers/${m.org.organizerId}/inbox/${m.emailId}`, { session: m.org })).json();
      expect(detail.isRead, 'otevření u přihlášky e-mail označilo za přečtený').toBe(true);
    });

    expect(await seriousA11yViolations(page), 'axe na otevřené konverzaci s formulářem odpovědi').toEqual([]);
    await expectNoHorizontalOverflow(page, 'detail přihlášky, záložka E-maily, otevřená konverzace');

    await test.step('odpověď odejde rodiči a ukáže se pod zprávou, jednou a bez načtení stránky', async () => {
      await entry.locator('[data-inbox-reply] textarea').fill(reply);
      await entry.locator('[data-inbox-reply-send]').click();
      await expect(entry.locator('[data-inbox-reply-sent]')).toContainText(`Odpověď byla odeslána na adresu ${m.app.parent.email}.`);
      const mail = await waitForMail(request, m.app.parent.email, `Re: ${m.subject}`);
      expect(mail.Text, 'odpověď došla rodiči').toContain('ockovani mame');

      await expect(threadMessages(entry)).toHaveCount(3);
      const sent = threadMessages(entry).last();
      await expect(sent).toHaveAttribute('data-direction', 'outgoing');
      await expect(sent.locator('[data-thread-message-subject]')).toHaveText(`Re: ${m.subject}`);
      await expect(sent.locator('[data-inbox-text]')).toHaveText(reply);
      await expect(entry.locator('[data-conversation-count]')).toHaveText('3 zprávy');
      await expect(incoming.locator('[data-inbox-text]'), 'zpráva zůstala otevřená').toBeVisible();
    });

    await test.step('zavřená konverzace má v náhledu odpověď', async () => {
      await entry.locator('[data-conversation-toggle]').click();
      await expect(threadMessages(entry)).toHaveCount(0);
      await expect(entry.locator('[data-conversation-preview]')).toHaveText(`Odchozí: ${reply}`);
    });

    problems.assertClean();
  });
});
