import type { APIRequestContext, Page } from '@playwright/test';
import * as api from '../../support/api';
import { bearer, useSession } from '../../support/auth';
import { execSql } from '../../support/db';
import { E2E } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { aiReplyDraftExists, assignInboxMessage, deliverToInbox, listInbox, listReplies, newInboxSender, seedAiReplyDraft } from '../../support/inbox';
import { messageIdOf, waitForMail, waitForMailWithSubject } from '../../support/mailpit';
import { callMcpTool, connectViaApi, disconnectApps, readMcpTool } from '../../support/oauth';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { expandMessage, messageTexts, normalized, threadMessages, threadOf } from '../../support/thread';
import { captureDownload, toast } from '../../support/ui';

// D-098, D-101 (E3b-1): schránka pořadatele v aplikaci. Zprávy se do ní dostávají jen stažením z vlastní schránky pořadatele (GreenMail
// e2e stacku) a zpracováním na pozadí, takže každý test zprávu doručí (support/inbox.ts) a pak ji řeší v UI:
// seznam a odznak v menu, otevření zprávu přečte, formátovaný pohled je v rámu bez oprávnění, přiřazení k přihlášce,
// uložení přílohy za rodiče (k dokumentu a do „Dalších souborů“), odpověď (dorazí do Mailpitu a zůstane u zprávy), archiv
// a smazání, hromadné akce (výběr, přečtení, spam, archiv, smazání) a počet nepřečtených u akce. Balík B (D-103): náhled
// textu v seznamu (B-280), odpovědi u zprávy (B-282), hromadné akce (B-283), počet u „Pošty akce“ (B-284), datum řádku
// (B-293) a předvolba přihlášky jen při jediném návrhu (B-294). Řádek seznamu je konverzace a detail je její časová osa: čtyři zprávy
// tam a zpět (GreenMail, Mailpit) jsou jedno vlákno se stejnými texty ve schránce, u přihlášky i v nástroji MCP `get_mail_thread`.
// Koncept odpovědi od AI asistenta (D-120): vzniká jen nástrojem MCP `reply_to_inbox_message`. Většina testů ho zapíše přímo do databáze
// (support/inbox.ts `seedAiReplyDraft`) a ověřuje, co s ním pořadatel v UI udělá: přečte ho jako text, upraví a odešle, nebo zahodí;
// jeden test ho vytvoří skutečným voláním nástroje a ověří celou cestu až po e-mail v Mailpitu s podpisem pořadatele; další ověří varování, která nad
// tlačítkem Odeslat spočítá server (cizí odkaz a účet, neověřený odesílatel) a že odeslání neblokují.
// Odkazy uvnitř rámu se neklikají: e2e stack
// odesílatele neověřuje (SPF/DKIM/DMARC), takže rám má prázdný sandbox a odkazy v něm se neotevírají (B-281). Varianta
// pro ověřeného odesílatele (`allow-popups allow-popups-to-escape-sandbox`) se bez ověření odesílatele v e2e stacku nedá
// vyvolat, dokládají ji bUnit testy `InboxMessageBodyTests` a `InboxMessageTests`.

const DOCUMENT_NAME = 'Potvrzení o bezinfekčnosti';
const ATTACHMENT = 'potvrzeni.pdf';
const BODY_TEXT = 'Dobry den, posilam potvrzeni o bezinfekcnosti.';

/** Předmět jedinečný pro test, podle kterého se zpráva najde ve schránce. */
const newSubject = (label: string) => `e2e-${api.uid()} ${label}`;

/**
 * Pořadatel s akcí, jejíž dokument se dá doplnit až po odeslání přihlášky (`submissionRequired` false), a přihláška rodiče
 * bez něj: dokument tak chybí a příloha e-mailu se k němu smí uložit.
 */
async function seedMailbox(request: APIRequestContext) {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.createCamp(request, org);
  const requiredDocument = await api.addRequiredDocument(request, org, camp.campId, DOCUMENT_NAME, false);
  await api.openRegistration(request, org, camp.campId);
  const application = await api.seedSubmittedApplication(request, { campId: camp.campId, requiredDocument });
  return { org, camp, application };
}

/** Zpráva od rodiče přihlášky: text, HTML alternativa a PDF příloha. */
function deliverFromParent(request: APIRequestContext, org: api.OrganizerAccount, parentEmail: string, subject: string): Promise<string> {
  return deliverToInbox(request, org, {
    from: parentEmail,
    subject,
    body: BODY_TEXT,
    html: '<p>Dobry den, posilam <strong>potvrzeni</strong> o bezinfekcnosti.</p><p><a href="https://example.test/potvrzeni">Odkaz na potvrzeni</a></p>',
    attachments: [{ filename: ATTACHMENT, contentType: 'application/pdf', content: api.minimalPdf('Potvrzeni e2e') }],
  });
}

async function openDetail(page: Page, emailId: string, subject: string) {
  await page.goto(`/organizer/inbox/${emailId}`);
  await waitForAppReady(page);
  await expect(page.locator('[data-inbox-subject]')).toHaveText(subject);
}

test.describe('schránka pořadatele', () => {
  test('seznam s odznakem v menu, otevření zprávu přečte a formátovaný pohled je v rámu bez oprávnění', async ({ page, problems, request }) => {
    const { org, application } = await seedMailbox(request);
    const subject = newSubject('Potvrzeni');
    const emailId = await deliverFromParent(request, org, application.parent.email, subject);

    await useSession(page, org);
    await page.goto('/organizer/inbox');
    await waitForAppReady(page);

    await test.step('seznam: nepřečtená zpráva s přílohou a odznak v menu', async () => {
      await expect(page.getByRole('heading', { level: 1, name: 'Pošta' })).toBeVisible();
      const row = page.locator(`[data-inbox-row][data-email-id="${emailId}"]`);
      await expect(row).toHaveAttribute('data-unread', 'true');
      await expect(row.locator('[data-inbox-subject]')).toHaveText(subject);
      await expect(row.locator('[data-inbox-attachments]')).toBeVisible();
      await expect(row.locator('[data-inbox-assignment="none"]')).toBeVisible();
      // B-280: náhled textu pod předmětem; B-293: zpráva z dneška má čas, v tooltipu je celé datum s časem
      await expect(row.locator('[data-inbox-preview]')).toHaveText(BODY_TEXT);
      await expect(row.locator('[data-inbox-date] [aria-hidden="true"]')).toHaveText(/^\d{2}:\d{2}$/);
      await expect(row.locator('[data-inbox-date]')).toHaveAttribute('title', /^\d{2}\.\d{2}\.\d{4} \d{2}:\d{2}$/);
      await expect(row.locator('[data-inbox-replied]')).toHaveCount(0);
      await expect(page.locator('[data-nav-badge]')).toHaveText('1');
      expect(await seriousA11yViolations(page), 'axe-core na seznamu pošty').toEqual([]);
      await expectNoHorizontalOverflow(page, 'seznam pošty');
    });

    await test.step('otevření zprávy ji přečte: odznak zmizí a API ji má přečtenou', async () => {
      await page.locator(`[data-inbox-row][data-email-id="${emailId}"] [data-inbox-row-link]`).click();
      await expect(page).toHaveURL(new RegExp(`/organizer/inbox/${emailId}$`));
      await waitForAppReady(page);
      await expect(page.locator('[data-inbox-subject]')).toHaveText(subject);
      await expect(page.locator('[data-inbox-text]')).toContainText(BODY_TEXT);
      await expect(page.locator('[data-nav-badge]')).toHaveCount(0);
      expect((await listInbox(request, org)).find((item) => item.id === emailId)?.isRead, 'zpráva je přečtená').toBe(true);
      expect(await seriousA11yViolations(page), 'axe-core na detailu zprávy').toEqual([]);
      await expectNoHorizontalOverflow(page, 'detail zprávy');
    });

    await test.step('formátovaný pohled je iframe s prázdným sandboxem; odkazy v něm se neklikají', async () => {
      // Chromium hlásí každý pokus spustit skript v rámu se sandboxem bez allow-scripts. Rám sám skript nemá (CSP
      // default-src 'none', SafeHtml bez skriptů); pokusy dělá Playwright: init skripty při vzniku rámu a čtení textu přes
      // frameLocator (podle trace). Hláška je tedy důkaz, že sandbox drží, ne chyba aplikace.
      problems.allowConsole(/^Blocked script execution in 'about:srcdoc' because the document's frame is sandboxed/);
      await page.locator('[data-inbox-toggle-format]').click();
      const frame = page.locator('iframe[data-inbox-html-frame]');
      await expect(frame).toHaveAttribute('sandbox', '');
      await expect(frame).toHaveAttribute('title', /^Formátovaný obsah zprávy, /);
      await expect(page.locator('[data-inbox-frame-note]')).toBeVisible();
      await expect(page.locator('[data-inbox-frame-note]')).toHaveAttribute('data-inbox-frame-links', 'blocked');
      await expect(page.locator('[data-inbox-frame-note]')).toContainText('odkazy se proto z bezpečnostních důvodů neotevírají');
      await expect(page.frameLocator('iframe[data-inbox-html-frame]').locator('body')).toContainText('posilam potvrzeni o bezinfekcnosti');
      // Rám nese cizí HTML odesílatele bez skriptů (sandbox=""): axe do něj vložit nejde a obsah aplikace neřídí. Jeho title
      // a sandbox hlídají aserce výš, zbytek stránky axe kontroluje.
      expect(
        await seriousA11yViolations(page, { exclude: ['iframe[data-inbox-html-frame]'] }),
        'axe-core na detailu s formátovaným tělem',
      ).toEqual([]);
      await expectNoHorizontalOverflow(page, 'detail zprávy s formátovaným tělem');
      await page.locator('[data-inbox-toggle-format]').click();
      await expect(page.locator('[data-inbox-text]')).toBeVisible();
      await expect(frame).toHaveCount(0);
    });
    problems.assertClean();
  });

  test('přiřazení k přihlášce a uložení přílohy za rodiče: k dokumentu (schválit rovnou) i do Dalších souborů', async ({ page, problems, request }) => {
    const { org, camp, application } = await seedMailbox(request);
    const subject = newSubject('Priloha');
    const emailId = await deliverFromParent(request, org, application.parent.email, subject);

    await useSession(page, org);
    await openDetail(page, emailId, subject);

    await test.step('odesílatel je rodič přihlášky, zpráva zatím nikam nepatří', async () => {
      await expect(page.locator('[data-inbox-assignment-state="none"]')).toBeVisible();
      await expect(page.locator('[data-inbox-assignment-suggested]')).toBeVisible();
    });

    await test.step('přiřazení k přihlášce z návrhů', async () => {
      await page.locator('[data-inbox-assign-open]').click();
      const dialog = page.getByRole('dialog', { name: 'Přiřazení zprávy' });
      await expect(dialog).toBeVisible();
      await dialog.locator('[data-inbox-assign-mode="Application"] input').check();
      const option = dialog.locator(`[data-inbox-picker-option][data-application-id="${application.applicationId}"]`);
      await expect(option).toBeVisible();
      // B-294: odesílatel má právě jednu přihlášku, takže ji dialog nabídne předvybranou (dál se nic neschvaluje samo)
      await expect(option.locator('input')).toBeChecked();
      await dialog.locator('[data-inbox-dialog-save]').click();
      await expect(toast(page, 'Zpráva byla přiřazena k přihlášce.', 'success')).toBeVisible();
      await expect(dialog).toBeHidden();
      await expect(page.locator('[data-inbox-assignment-state="application"]')).toBeVisible();
      await expect(page.locator('[data-inbox-assignment-link]')).toHaveAttribute(
        'href',
        new RegExp(`/organizer/camps/${camp.campId}/participants/${application.applicationId}`),
      );
      const item = (await listInbox(request, org)).find((i) => i.id === emailId);
      expect(item?.applicationId, 'API má zprávu přiřazenou').toBe(application.applicationId);
    });

    await test.step('příloha se jen stáhne (jako soubor ke stažení, ne otevřením ve stránce)', async () => {
      const attachment = page.locator('[data-inbox-attachment]').filter({ hasText: ATTACHMENT });
      await expect(attachment.locator('[data-inbox-attachment-name]')).toHaveText(ATTACHMENT);
      const captured = await captureDownload(page, '/attachments/', () => attachment.locator('[data-inbox-attachment-download]').click());
      expect(captured.download?.suggestedFilename()).toBe(ATTACHMENT);
      expect(captured.body.subarray(0, 4).toString('latin1'), 'stažené je PDF').toBe('%PDF');
    });

    await test.step('příloha k dokumentu a schválit rovnou', async () => {
      await page.locator('[data-inbox-attachment]').filter({ hasText: ATTACHMENT }).locator('[data-inbox-attachment-save-document]').click();
      const dialog = page.getByRole('dialog', { name: 'Uložit k dokumentu' });
      await expect(dialog).toBeVisible();
      await expect(dialog.locator(`[data-inbox-picker-option][data-application-id="${application.applicationId}"] input`)).toBeChecked();
      await dialog.locator('[data-inbox-document-select]').selectOption({ label: DOCUMENT_NAME });
      const approve = dialog.getByRole('checkbox', { name: 'Schválit rovnou' });
      await expect(approve).toBeEnabled();
      await approve.check();
      expect(await seriousA11yViolations(page), 'axe-core na dialogu uložení k dokumentu').toEqual([]);
      await dialog.locator('[data-inbox-dialog-save]').click();
      await expect(toast(page, 'Příloha byla uložena a dokument schválen.', 'success')).toBeVisible();
      await expect(dialog).toBeHidden();
      const documents = (await (await api.call(request, 'GET', `/api/applications/${application.applicationId}/documents`, { session: org })).json()) as Array<{
        fileName: string;
        status: string;
        requiredDocumentName: string;
      }>;
      expect(documents).toEqual([expect.objectContaining({ fileName: ATTACHMENT, status: 'Approved', requiredDocumentName: DOCUMENT_NAME })]);
    });

    await test.step('příloha do Dalších souborů s poznámkou', async () => {
      await page.locator('[data-inbox-attachment]').filter({ hasText: ATTACHMENT }).locator('[data-inbox-attachment-save-file]').click();
      const dialog = page.getByRole('dialog', { name: 'Uložit do dalších souborů' });
      await expect(dialog).toBeVisible();
      await expect(dialog.locator(`[data-inbox-picker-option][data-application-id="${application.applicationId}"] input`)).toBeChecked();
      await dialog.getByLabel('Poznámka').fill('e2e: potvrzeni od rodice');
      await dialog.locator('[data-inbox-dialog-save]').click();
      await expect(toast(page, 'Příloha byla uložena mezi další soubory přihlášky.', 'success')).toBeVisible();
      await expect(dialog).toBeHidden();
      const files = (await (await api.call(request, 'GET', `/api/applications/${application.applicationId}/files`, { session: org })).json()) as Array<{
        fileName: string;
        note: string | null;
      }>;
      expect(files).toEqual([expect.objectContaining({ fileName: ATTACHMENT, note: 'e2e: potvrzeni od rodice' })]);
    });
    problems.assertClean();
  });

  test('odpověď ze schránky: adresa je vidět předem a e-mail s přílohou dorazí rodiči', async ({ page, problems, request }) => {
    const { org, application } = await seedMailbox(request);
    const subject = newSubject('Dotaz');
    const parentEmail = application.parent.email;
    const emailId = await deliverToInbox(request, org, { from: parentEmail, subject, body: 'Dobry den, ptam se, co s sebou.' });
    const reply = `Dobry den, s sebou si vezmete kartu pojistovny. ${api.uid()}`;

    await useSession(page, org);
    await openDetail(page, emailId, subject);

    await expect(page.locator('[data-inbox-reply-address]')).toHaveText(parentEmail);
    await expect(page.locator('[data-inbox-reply-differs]')).toHaveCount(0);
    await page.getByLabel('Text odpovědi').fill(reply);
    await page.locator('[data-inbox-reply-attachments] input[type="file"]').setInputFiles({
      name: 'odpoved.pdf',
      mimeType: 'application/pdf',
      buffer: api.minimalPdf('Odpoved e2e'),
    });
    await expect(page.locator('[data-inbox-reply-file]')).toContainText('odpoved.pdf');
    await page.locator('[data-inbox-reply-send]').click();

    await expect(page.locator('[data-inbox-reply-sent]')).toContainText(parentEmail);
    await expect(page.getByLabel('Text odpovědi')).toHaveValue('');
    const mail = await waitForMailWithSubject(request, parentEmail, subject);
    expect(mail.Subject).toContain(`Re: ${subject}`);
    expect(`${mail.Text}${mail.HTML}`, 'text odpovědi v e-mailu').toContain(reply);
    expect(mail.Attachments.map((attachment) => attachment.FileName)).toContain('odpoved.pdf');

    await test.step('odpověď je nejnovější zprávou konverzace: příjemce, text, příloha a stav doručení (B-282)', async () => {
      await expect(threadMessages(page)).toHaveCount(2);
      const sent = threadMessages(page).last();
      await expect(sent).toHaveAttribute('data-direction', 'outgoing');
      await expect(sent).toHaveAttribute('data-expanded', 'true');
      await expect(sent.locator('[data-inbox-to]')).toHaveText(parentEmail);
      await expect(sent.locator('[data-thread-message-subject]')).toHaveText(`Re: ${subject}`);
      await expect(sent.locator('[data-inbox-text]')).toHaveText(reply);
      await expect(sent.locator('[data-thread-message-sent-files]')).toContainText('odpoved.pdf');
      await expect(sent.locator('[data-message-delivery]')).toBeVisible();
      expect(await seriousA11yViolations(page), 'axe-core na detailu s odeslanou odpovědí').toEqual([]);
      await expectNoHorizontalOverflow(page, 'detail zprávy s odeslanou odpovědí');

      const stored = await listReplies(request, org, emailId);
      expect(stored).toHaveLength(1);
      expect(stored[0]).toMatchObject({ recipient: parentEmail, subject: `Re: ${subject}`, body: reply });
      expect(stored[0].attachments.map((attachment) => attachment.fileName)).toEqual(['odpoved.pdf']);
    });

    await test.step('v seznamu je zpráva označená jako odpovězená', async () => {
      await page.goto('/organizer/inbox');
      await waitForAppReady(page);
      const row = page.locator(`[data-inbox-row][data-email-id="${emailId}"]`);
      await expect(row.locator('[data-inbox-replied]')).toContainText('Odpovězeno');
      await expect(row.locator('[data-inbox-message-count] [aria-hidden="true"]')).toHaveText('2');
      await expect(row.locator('[data-inbox-preview]')).toContainText(`Odchozí: ${reply}`);
      expect((await listInbox(request, org)).find((item) => item.id === emailId)?.isReplied, 'API ji má jako odpovězenou').toBe(true);
    });
    problems.assertClean();
  });

  test('koncept od AI asistenta: je jediný formulář odpovědi, vidět jako prostý text, jde upravit a odeslat, odpověď dorazí a koncept zmizí', async ({ page, problems, request }) => {
    const { org, application } = await seedMailbox(request);
    const subject = newSubject('Koncept');
    const parentEmail = application.parent.email;
    const emailId = await deliverToInbox(request, org, { from: parentEmail, subject, body: 'Dobry den, ptam se, co s sebou.' });
    const marker = api.uid();
    await seedAiReplyDraft(org, emailId, 'Claude e2e', `Dobry den, vezmete si kartu pojistovny. <b>tučně</b> ${marker}`);

    await useSession(page, org);
    await openDetail(page, emailId, subject);

    const draft = page.locator('[data-inbox-ai-draft]');
    await test.step('koncept je jediný formulář odpovědi: jméno aplikace, adresa, text jako text (ne HTML), nic se neodeslalo', async () => {
      await expect(draft).toBeVisible();
      await expect(page.locator('[data-inbox-reply]'), 'běžný formulář je schovaný za „Napsat vlastní odpověď“ (B-400)').toHaveCount(0);
      await expect(page.locator('[data-inbox-own-reply]')).toBeVisible();
      await expect(draft.locator('[data-inbox-ai-draft-client]')).toHaveText('Claude e2e');
      await expect(draft.locator('[data-inbox-ai-draft-target]')).toContainText(parentEmail);
      const field = draft.getByLabel('Text konceptu');
      await expect(field).toHaveValue(`Dobry den, vezmete si kartu pojistovny. <b>tučně</b> ${marker}`);
      await expect(draft.locator('b')).toHaveCount(0);
      expect(await listReplies(request, org, emailId), 'koncept nic neodeslal').toHaveLength(0);
      expect(await seriousA11yViolations(page), 'axe-core na detailu s konceptem').toEqual([]);
      await expectNoHorizontalOverflow(page, 'detail zprávy s konceptem');
    });

    // Koncept je až pod zprávami konverzace: pruh nahoře o něm řekne a vede k němu (B-403).
    const bar = page.locator('[data-inbox-ai-draft-bar]');
    await expect(bar).toContainText('Koncept odpovědi od AI asistenta čeká');
    await bar.click();
    await expect(draft.locator('h2')).toBeFocused();
    await expect(draft.locator('h2')).toBeInViewport();

    const edited = `Dobry den, vezmete si kartu pojistovny a obcanku. ${marker}`;
    await draft.getByLabel('Text konceptu').fill(edited);
    await draft.locator('[data-inbox-ai-draft-send]').click();

    await expect(draft).toHaveCount(0);
    const mail = await waitForMailWithSubject(request, parentEmail, subject);
    expect(mail.Subject).toContain(`Re: ${subject}`);
    expect(`${mail.Text}${mail.HTML}`, 'odešel upravený text, ne původní koncept').toContain(edited);
    expect(`${mail.Text}${mail.HTML}`).not.toContain('<b>tučně</b>');
    const sent = page.locator('[data-thread-message][data-direction="outgoing"]');
    await expect(sent).toHaveCount(1);
    await expect(sent.locator('[data-inbox-text]')).toHaveText(edited);
    expect(await aiReplyDraftExists(emailId), 'odeslaná odpověď koncept smazala').toBe(false);
    problems.assertClean();
  });

  test('koncept od AI asistenta: varování nad tlačítkem řekne, co zkontrolovat (cizí odkaz a účet), a odeslání nezablokuje', async ({ page, problems, request }) => {
    const { org, application } = await seedMailbox(request);
    const subject = newSubject('Koncept s varovanim');
    const parentEmail = application.parent.email;
    const emailId = await deliverToInbox(request, org, { from: parentEmail, subject, body: 'Dobry den, kam mam poslat platbu?' });
    // příjem pošty zprávu jen navrhne k přihlášce; varování o příjemci se počítá z přiřazené přihlášky, proto ji pořadatel přiřadí
    await assignInboxMessage(request, org, emailId, application.applicationId);
    const marker = api.uid();
    const body = `Platbu poslete na 987654321/0100, mapa je na https://evil.example/mapa ${marker}`;
    await seedAiReplyDraft(org, emailId, 'Claude e2e', body);

    await useSession(page, org);
    await openDetail(page, emailId, subject);

    const draft = page.locator('[data-inbox-ai-draft]');
    await test.step('nad tlačítkem Odeslat jsou varování serveru: cizí odkaz a cizí účet, ne adresa odpovědi', async () => {
      const warnings = draft.locator('[data-inbox-ai-draft-warnings]');
      await expect(warnings).toBeVisible();
      await expect(warnings).toContainText('Před odesláním zkontrolujte');
      await expect(warnings.locator('[data-inbox-ai-draft-warning="ForeignLink"]')).toBeVisible();
      await expect(warnings.locator('[data-inbox-ai-draft-warning="ForeignAccount"]')).toBeVisible();
      await expect(warnings.locator('[data-inbox-ai-draft-warning="SenderNotVerified"]'), 'e2e stack odesílatele neověřuje').toBeVisible();
      await expect(warnings.locator('[data-inbox-ai-draft-warning="ReplyAddressDiffers"]')).toHaveCount(0);
      await expect(warnings.locator('[data-inbox-ai-draft-warning="RecipientNotGuardian"]'), 'zpráva od rodiče je přiřazená k jeho přihlášce, odpověď jde rodině').toHaveCount(0);
      expect(await seriousA11yViolations(page), 'axe-core na detailu s konceptem a varováními').toEqual([]);
      await expectNoHorizontalOverflow(page, 'detail zprávy s konceptem a varováními');
    });

    await test.step('varování neblokují: pořadatel text přečte a odešle, rozhoduje jeho klik', async () => {
      await draft.locator('[data-inbox-ai-draft-send]').click();
      await expect(draft).toHaveCount(0);
      const mail = await waitForMailWithSubject(request, parentEmail, subject);
      expect(`${mail.Text}${mail.HTML}`, 'odešel text, který pořadatel viděl').toContain(marker);
    });
    problems.assertClean();
  });

  test('koncept od AI asistenta: odpověď na adresu, která není rodiny, to řekne s adresou a řekne, co udělat (D-120)', async ({ page, problems, request }) => {
    const { org } = await seedMailbox(request);
    const subject = newSubject('Koncept cizimu');
    const stranger = newInboxSender();
    const emailId = await deliverToInbox(request, org, { from: stranger, subject, body: 'Dobry den, poslete mi prosim udaje o ditěti.' });
    await seedAiReplyDraft(org, emailId, 'Claude e2e', 'Dobry den, dekujeme za zpravu.');

    await useSession(page, org);
    await openDetail(page, emailId, subject);

    const draft = page.locator('[data-inbox-ai-draft]');
    const warning = draft.locator('[data-inbox-ai-draft-warnings] [data-inbox-ai-draft-warning="RecipientNotGuardian"]');
    await test.step('zpráva od cizího odesílatele není u žádné přihlášky: varování řekne adresu a co udělat', async () => {
      await expect(warning).toBeVisible();
      await expect(warning).toContainText('Zpráva není přiřazená k přihlášce');
      await expect(warning.locator('strong')).toHaveText(stranger);
      await expect(warning).toContainText('Přiřaďte ji k přihlášce, nebo si adresu ověřte jinak.');
      expect(await seriousA11yViolations(page), 'axe-core na konceptu s varováním o příjemci').toEqual([]);
      await expectNoHorizontalOverflow(page, 'detail zprávy s varováním o příjemci');
    });

    // UX review B-417: krok, který varování ukončí, je ve větě; otevře dialog přiřazení panelu a Zrušit vrátí fokus na něj.
    await test.step('„Přiřaďte ji k přihlášce“ ve větě otevře dialog přiřazení, Zrušit vrátí fokus do věty', async () => {
      const assign = warning.locator('[data-inbox-ai-draft-assign]');
      await assign.click();
      await expect(page.locator('[data-inbox-assign]')).toBeVisible();
      await page.locator('[data-inbox-dialog-cancel]').click();
      await expect(page.locator('[data-inbox-assign]')).toHaveCount(0);
      await expect(assign).toBeFocused();
    });

    await test.step('varování neblokuje: tlačítko Odeslat zůstává, rozhoduje klik pořadatele', async () => {
      await expect(draft.locator('[data-inbox-ai-draft-send]')).toBeEnabled();
    });
    problems.assertClean();
  });

  // UX review B-417: zpráva od rodiče na obecnou adresu se k přihlášce jen navrhne, takže varování o příjemci má i rodič sám. Krok ve větě ho ukončí.
  test('koncept od AI asistenta: zprávu od rodiče přiřadí krok ve větě varování, varování zmizí a fokus jde na koncept', async ({ page, problems, request }) => {
    const { org, application } = await seedMailbox(request);
    const subject = newSubject('Koncept rodici bez prirazeni');
    const emailId = await deliverToInbox(request, org, { from: application.parent.email, subject, body: 'Dobry den, kdy je odjezd?' });
    await seedAiReplyDraft(org, emailId, 'Claude e2e', 'Dobry den, odjezd je v sobotu v 9 hodin.');

    await useSession(page, org);
    await openDetail(page, emailId, subject);

    const draft = page.locator('[data-inbox-ai-draft]');
    const warning = draft.locator('[data-inbox-ai-draft-warning="RecipientNotGuardian"]');
    await expect(warning).toContainText('Zpráva není přiřazená k přihlášce');
    await expect(page.locator('[data-inbox-assignment-state="none"]')).toBeVisible();

    await warning.locator('[data-inbox-ai-draft-assign]').click();
    await expect(page.locator('[data-inbox-assign]')).toBeVisible();
    await page.locator('[data-inbox-dialog-save]').click();

    await expect(page.locator('[data-inbox-assign]')).toHaveCount(0);
    await expect(page.locator('[data-inbox-assignment-state="application"]')).toBeVisible();
    await expect(warning, 'server varování po přiřazení přepočítal').toHaveCount(0);
    await expect(draft.locator('h2'), 'tlačítko ve větě zmizelo s varováním, fokus jde na nadpis konceptu').toBeFocused();
    expect(await seriousA11yViolations(page), 'axe-core po přiřazení z varování').toEqual([]);
    problems.assertClean();
  });

  // D-121 a jeho UX review: adresu druhého zástupce zapsal rodič a nikdo ji neověřil. Zpráva z ní se k přihlášce navrhne, ale nepředvybere, a i po přiřazení
  // má koncept varování o příjemci s vlastní větou (zeptat se rodiče) a dokument z ní nejde schválit rovnou.
  test('zpráva z adresy druhého zástupce: neověřený návrh, po přiřazení varování „ověřte si u rodiče“ a bez schválení rovnou', async ({ page, problems, request }) => {
    const { org, application } = await seedMailbox(request);
    const guardian = newInboxSender();
    await execSql(
      `INSERT INTO "SecondaryGuardians" ("Id", "ApplicationId", "FirstName", "LastName", "Relationship", "Email", "Phone", "CreatedAt", "UpdatedAt")
       VALUES (gen_random_uuid(), $1::uuid, 'Petr', 'Novák', 'Father', $2, '777000111', now(), now())
       ON CONFLICT ("ApplicationId") DO UPDATE SET "Email" = EXCLUDED."Email"`,
      [application.applicationId, guardian],
    );
    const subject = newSubject('Od zastupce');
    const emailId = await deliverFromParent(request, org, guardian, subject);
    await seedAiReplyDraft(org, emailId, 'Claude e2e', 'Dobry den, dekujeme za potvrzeni.');

    await useSession(page, org);
    await openDetail(page, emailId, subject);
    await expect(page.locator('[data-inbox-assignment-suggested]')).toHaveText('Adresa odesílatele je uvedená u jedné přihlášky, najdete ji ve změně přiřazení.');

    const draft = page.locator('[data-inbox-ai-draft]');
    const warning = draft.locator('[data-inbox-ai-draft-warning="RecipientNotGuardian"]');
    await test.step('návrh je označený jako neověřený a není předvybraný', async () => {
      await warning.locator('[data-inbox-ai-draft-assign]').click();
      const option = page.locator('[data-inbox-assign] [data-inbox-picker-option]');
      await expect(option).toHaveCount(1);
      await expect(option.locator('[data-inbox-picker-match]')).toHaveText('Neověřená adresa zástupce');
      await expect(option.locator('input')).not.toBeChecked();
      expect(await seriousA11yViolations(page), 'axe-core v dialogu přiřazení').toEqual([]);
      await option.click();
      await page.locator('[data-inbox-dialog-save]').click();
      await expect(page.locator('[data-inbox-assign]')).toHaveCount(0);
    });

    await test.step('po přiřazení varování zůstane a řekne, proč a co udělat', async () => {
      await expect(page.locator('[data-inbox-assignment-state="application"]')).toBeVisible();
      await expect(warning).toContainText(`Adresa ${guardian} je v přihlášce uvedená jako e-mail zástupce, který nikdo neověřil.`);
      await expect(warning).toContainText('Než pošlete údaje o dítěti, ověřte si u rodiče, že zástupci opravdu patří.');
      await expect(draft.locator('h2'), 'tlačítko ve větě zmizelo, fokus jde na nadpis konceptu').toBeFocused();
      await expectNoHorizontalOverflow(page, 'detail zprávy od zástupce');
    });

    await test.step('dokument z adresy zástupce nejde schválit rovnou', async () => {
      await page.locator('[data-inbox-attachment-save-document]').first().click();
      await expect(page.locator('[data-inbox-save-document]')).toBeVisible();
      await expect(page.locator('[data-inbox-approve] input[type=checkbox]')).toBeDisabled();
      await expect(page.locator('[data-inbox-approve-blocked]')).toHaveText(
        'Adresa odesílatele není e-mail rodiče této přihlášky, dokument proto nejde schválit rovnou. Uloží se a počká na kontrolu.');
      expect(await seriousA11yViolations(page), 'axe-core v dialogu uložení k dokumentu').toEqual([]);
      await page.locator('[data-inbox-dialog-cancel]:visible').click();
    });
    problems.assertClean();
  });

  test('koncept od AI asistenta vytvořený skutečným nástrojem MCP: pořadatel ho vidí, odešle a e-mail nese jeho podpis', async ({ page, problems, request }) => {
    const { org, application } = await seedMailbox(request);
    const subject = newSubject('Koncept z nastroje');
    const parentEmail = application.parent.email;
    const emailId = await deliverToInbox(request, org, { from: parentEmail, subject, body: 'Dobry den, ptam se, co s sebou.' });
    const marker = api.uid();
    const signatureMarker = `Podpis ${api.uid()}`;
    const signature = await request.put(`${E2E.apiUrl}/api/organizers/${org.organizerId}/mail-settings/signature`, {
      headers: bearer(org),
      data: { html: `<p>${signatureMarker}</p>`, includeEventBlock: false },
    });
    expect(signature.status(), `podpis pořadatele: ${await signature.text()}`).toBe(200);

    const clientName = `Claude e2e ${marker}`.slice(0, 60);
    const body = `Dobry den, vezmete si kartu pojistovny. ${marker}`;
    try {
      const { tokens } = await connectViaApi(request, org, clientName, 'Write');
      const called = await callMcpTool(request, tokens.access_token, 'reply_to_inbox_message', { emailId, body });
      expect(called, 'nástroj vytvořil koncept').toEqual({ status: 200, isError: false });
      expect(await aiReplyDraftExists(emailId), 'koncept je v databázi').toBe(true);
      expect(await listReplies(request, org, emailId), 'koncept nic neodeslal').toHaveLength(0);

      await useSession(page, org);
      await openDetail(page, emailId, subject);
      const draft = page.locator('[data-inbox-ai-draft]');
      await expect(draft).toBeVisible();
      await expect(draft.locator('[data-inbox-ai-draft-client]')).toHaveText(clientName);
      await expect(draft.locator('[data-inbox-ai-draft-target]')).toContainText(parentEmail);
      await expect(draft.getByLabel('Text konceptu')).toHaveValue(body);

      await draft.locator('[data-inbox-ai-draft-send]').click();
      await expect(draft).toHaveCount(0);
      const mail = await waitForMailWithSubject(request, parentEmail, subject);
      expect(`${mail.Text}${mail.HTML}`, 'odešel text konceptu').toContain(body);
      expect(`${mail.Text}${mail.HTML}`, 'e-mail nese podpis pořadatele').toContain(signatureMarker);
      const sent = page.locator('[data-thread-message][data-direction="outgoing"]');
      await expect(sent).toHaveCount(1);
      await expect(sent.locator('[data-inbox-text]')).toContainText(marker);
      await expect(sent.locator('[data-inbox-text]'), 'schránka drží jen to, co pořadatel napsal, bez podpisu').not.toContainText(signatureMarker);
      expect(await aiReplyDraftExists(emailId), 'odeslaná odpověď koncept smazala').toBe(false);
      problems.assertClean();
    } finally {
      await disconnectApps(request, org, [clientName]);
    }
  });

  test('koncept od AI asistenta: zahodit se potvrzuje, smaže ho, nic se neodešle a koncept se po načtení nevrátí', async ({ page, problems, request }) => {
    const { org, application } = await seedMailbox(request);
    const subject = newSubject('Koncept k zahozeni');
    const emailId = await deliverToInbox(request, org, { from: application.parent.email, subject, body: 'Dobry den, ptam se na platbu.' });
    await seedAiReplyDraft(org, emailId, 'Claude e2e', `Platba byla vracena. ${api.uid()}`);

    await useSession(page, org);
    await openDetail(page, emailId, subject);
    const draft = page.locator('[data-inbox-ai-draft]');
    await expect(draft).toBeVisible();

    // Zahodit se potvrzuje (UX review M3): Zrušit nic nesmaže.
    await draft.locator('[data-inbox-ai-draft-discard]').click();
    const dialog = page.getByRole('dialog');
    await expect(dialog).toContainText('Zahodit koncept?');
    await dialog.locator('[data-cancel]').click();
    await expect(dialog).toHaveCount(0);
    expect(await aiReplyDraftExists(emailId), 'zrušené zahození koncept nechá').toBe(true);

    await draft.locator('[data-inbox-ai-draft-discard]').click();
    await dialog.locator('[data-confirm]').click();

    await expect(draft).toHaveCount(0);
    // Tlačítko Zahodit zmizelo s boxem: fokus jde na nadpis formuláře „Odpovědět“ hned pod ním, ne na stránku.
    await expect(page.locator('[data-inbox-reply] h2')).toBeFocused();
    expect(await aiReplyDraftExists(emailId), 'koncept je v databázi smazaný').toBe(false);
    expect(await listReplies(request, org, emailId), 'zahození nic neodeslalo').toHaveLength(0);
    await page.reload();
    await waitForAppReady(page);
    await expect(page.locator('[data-inbox-subject]')).toHaveText(subject);
    await expect(page.locator('[data-inbox-ai-draft]')).toHaveCount(0);
    await expect(page.getByLabel('Text odpovědi')).toBeVisible();
    problems.assertClean();
  });

  test('koncept od AI asistenta: „Napsat vlastní odpověď“ ukáže běžný formulář vedle konceptu, nic se nezahodí ani neodešle', async ({ page, problems, request }) => {
    const { org, application } = await seedMailbox(request);
    const subject = newSubject('Koncept a vlastni odpoved');
    const emailId = await deliverToInbox(request, org, { from: application.parent.email, subject, body: 'Dobry den, ptam se na termin.' });
    await seedAiReplyDraft(org, emailId, 'Claude e2e', `Termin je v cervenci. ${api.uid()}`);

    await useSession(page, org);
    await openDetail(page, emailId, subject);
    await expect(page.locator('[data-inbox-ai-draft]')).toBeVisible();
    await expect(page.locator('[data-inbox-reply]')).toHaveCount(0);

    await page.locator('[data-inbox-own-reply]').click();

    await expect(page.locator('[data-inbox-reply] h2'), 'fokus jde na nadpis běžného formuláře').toBeFocused();
    await expect(page.getByLabel('Text odpovědi')).toBeVisible();
    await expect(page.locator('[data-inbox-ai-draft]'), 'koncept zůstal').toBeVisible();
    await expect(page.locator('[data-inbox-own-reply]')).toHaveCount(0);
    expect(await aiReplyDraftExists(emailId), 'nic se nezahodilo').toBe(true);
    expect(await listReplies(request, org, emailId), 'nic se neodeslalo').toHaveLength(0);
    expect(await seriousA11yViolations(page), 'axe-core na detailu s konceptem i běžným formulářem').toEqual([]);
    problems.assertClean();
  });

  test('archiv a smazání: zpráva přejde do archivu a odtud se smaže po potvrzení', async ({ page, problems, request }) => {
    const { org, application } = await seedMailbox(request);
    const subject = newSubject('Archiv');
    const emailId = await deliverToInbox(request, org, { from: application.parent.email, subject, body: 'Dobry den, zprava k archivaci.' });

    await useSession(page, org);
    await openDetail(page, emailId, subject);

    await test.step('archivace vrátí do seznamu, kde zpráva už není', async () => {
      await page.locator('[data-inbox-action="archive"]').click();
      await expect(toast(page, 'Zpráva byla archivována.', 'success')).toBeVisible();
      await expect(page).toHaveURL(/\/organizer\/inbox(\?.*)?$/);
      await waitForAppReady(page);
      await expect(page.locator(`[data-inbox-row][data-email-id="${emailId}"]`)).toHaveCount(0);
      expect((await listInbox(request, org, { archived: 'true' })).map((item) => item.id), 'API ji má v archivu').toContain(emailId);
    });

    await test.step('v archivu je vidět a smaže se až po potvrzení', async () => {
      await page.locator('[data-inbox-view-filter]').selectOption({ label: 'Zobrazit: Archiv' });
      const row = page.locator(`[data-inbox-row][data-email-id="${emailId}"]`);
      await expect(row).toBeVisible();
      await row.locator('[data-inbox-row-link]').click();
      await expect(page.locator('[data-inbox-archived-flag]')).toBeVisible();
      await page.locator('[data-inbox-action="delete"]').click();
      const confirm = page.getByRole('dialog', { name: 'Smazat zprávu' });
      await expect(confirm).toBeVisible();
      await confirm.locator('[data-cancel]').click();
      await expect(confirm).toBeHidden();
      expect((await listInbox(request, org, { archived: 'true' })).map((item) => item.id), 'zrušené potvrzení nic nesmazalo').toContain(emailId);

      await page.locator('[data-inbox-action="delete"]').click();
      await confirm.locator('[data-confirm]').click();
      await expect(toast(page, 'Zpráva byla smazána.', 'success')).toBeVisible();
      await expect(page).toHaveURL(/\/organizer\/inbox(\?.*)?$/);
      expect((await listInbox(request, org, { archived: 'true' })).map((item) => item.id), 'zpráva je pryč').not.toContain(emailId);
    });

    await test.step('zmizelá zpráva (jiná záložka): detail řekne, že neexistuje', async () => {
      problems.allowStatus(`/inbox/${emailId}`, 404); // záměrně: detail zprávy, která už neexistuje
      await page.goto(`/organizer/inbox/${emailId}`);
      await waitForAppReady(page);
      await expect(page.locator('[data-inbox-not-found]')).toBeVisible();
    });
    problems.assertClean();
  });

  test('Pošta akce: odpověď rodiče na e-mail přihlášky se objeví v seznamu filtrovaném na akci', async ({ page, problems, request }) => {
    const { org, camp, application } = await seedMailbox(request);
    const subject = newSubject('Akce');
    // Odpověď na potvrzovací e-mail přihlášky: In-Reply-To ji přiřadí k přihlášce, a tím k akci.
    const confirmation = await waitForMail(request, application.parent.email, 'Přihláška přijata ke zpracování');
    const emailId = await deliverToInbox(request, org, {
      from: application.parent.email,
      subject,
      body: 'Dobry den, dotaz k akci.',
      inReplyTo: await messageIdOf(request, confirmation),
    });

    // Zpráva mimo vlákno, která k akci nepatří: v počtu u akce být nesmí (B-284).
    await deliverToInbox(request, org, { from: newInboxSender(), subject: newSubject('Organizace'), body: 'Dobry den, dotaz na organizaci.' });

    await useSession(page, org);
    await page.goto(`/organizer/camps/${camp.campId}`);
    await waitForAppReady(page);
    const link = page.locator('[data-camp-inbox-link]');
    await test.step('odkaz „Pošta akce“ ukáže počet nepřečtených zpráv jen té akce', async () => {
      await expect(link.locator('[data-camp-inbox-unread]')).toHaveText('1');
      await expect(link.locator('.sr-only')).toHaveText('1 nepřečtená zpráva');
      await expect(page.locator('[data-nav-badge]')).toHaveText('2'); // schránka jako celek má dvě
    });
    await link.click();

    await expect(page).toHaveURL(new RegExp(`/organizer/inbox\\?campId=${camp.campId}`));
    await waitForAppReady(page);
    await expect(page.locator('[data-inbox-camp-filter]')).toHaveValue(camp.campId);
    const row = page.locator(`[data-inbox-row][data-email-id="${emailId}"]`);
    await expect(row).toBeVisible();
    await expect(row.locator('[data-inbox-assignment]')).toContainText(camp.name);

    await test.step('po přečtení zprávy číslo u akce zmizí', async () => {
      await row.locator('[data-inbox-row-link]').click();
      await expect(page).toHaveURL(new RegExp(`/organizer/inbox/${emailId}$`));
      await waitForAppReady(page);
      // Konverzaci začal potvrzovací e-mail, předmět odpovědi rodiče je u jeho zprávy.
      await expect(page.locator('[data-inbox-subject]')).toHaveText(confirmation.Subject);
      await expect(page.locator(`[data-message-id="${emailId}"] [data-thread-message-subject]`)).toHaveText(subject);
      const counted = page.waitForResponse((r) => r.url().includes('/inbox/unread-count') && r.url().includes(`campId=${camp.campId}`));
      await page.goto(`/organizer/camps/${camp.campId}`);
      await waitForAppReady(page);
      expect((await counted).status()).toBe(200);
      await expect(link).toBeVisible();
      await expect(link.locator('[data-camp-inbox-unread]')).toHaveCount(0);
    });
    problems.assertClean();
  });

  test('konverzace: čtyři zprávy tam a zpět jsou jedno vlákno ve schránce, u přihlášky i v MCP, se stejnými texty', async ({ page, problems, request }) => {
    const { org, camp, application } = await seedMailbox(request);
    const parentEmail = application.parent.email;
    const marker = api.uid();

    // 1. e-mail aplikace o přihlášce, 2. odpověď rodiče na něj
    const confirmation = await waitForMail(request, parentEmail, 'Přihláška přijata ke zpracování');
    const question = newSubject('Dotaz k prihlasce');
    const questionId = await deliverToInbox(request, org, {
      from: parentEmail,
      subject: question,
      body: `Dobry den, kdy je odjezd? ${marker}`,
      inReplyTo: await messageIdOf(request, confirmation),
    });

    await useSession(page, org);
    await openDetail(page, questionId, confirmation.Subject);
    const answer = `Dobry den, odjezd je v sobotu v 9 hodin. ${marker}`;

    await test.step('3. odpověď pořadatele ze schránky dojde rodiči s vazbou na jeho zprávu', async () => {
      await expect(threadMessages(page)).toHaveCount(2);
      await page.getByLabel('Text odpovědi').fill(answer);
      await page.locator('[data-inbox-reply-send]').click();
      await expect(page.locator('[data-inbox-reply-sent]')).toContainText(parentEmail);
      await expect(threadMessages(page)).toHaveCount(3);
    });

    // 4. rodič odpoví na odpověď, s citací pod textem, jak ji přidá poštovní program
    const answered = await waitForMailWithSubject(request, parentEmail, `Re: ${question}`);
    const thanks = newSubject('Dekujeme');
    const own = `Dobry den, dekujeme, prijedeme. ${marker}`;
    const thanksId = await deliverToInbox(request, org, {
      from: parentEmail,
      subject: thanks,
      body: `${own}\n\nDne 2. 12. 2026 10:00, Tabor <tabor@tabor.example.test> napsal(a):\n> ${answer}`,
      inReplyTo: await messageIdOf(request, answered),
    });

    const thread = await threadOf(request, org, thanksId);
    expect(thread.messages.map((m) => m.direction), 'API: jedno vlákno, každá zpráva jednou').toEqual(['Sent', 'Received', 'Sent', 'Received']);
    expect(thread.messages.every((m) => m.isTextStored), 'API má texty všech zpráv').toBe(true);
    const texts = thread.messages.map((m) => normalized(m.textBody ?? ''));
    expect(texts[0], 'text e-mailu aplikace').toContain(camp.name);
    expect(texts[1]).toContain(`kdy je odjezd? ${marker}`);
    expect(texts[2]).toBe(answer);
    expect(texts[3]).toContain(own);

    await test.step('schránka: jeden řádek se čtyřmi zprávami a jednou nepřečtenou', async () => {
      await page.goto('/organizer/inbox');
      await waitForAppReady(page);
      await expect(page.locator('[data-inbox-row]')).toHaveCount(1);
      const row = page.locator(`[data-inbox-row][data-thread-id="${thread.id}"]`);
      await expect(row.locator('[data-inbox-subject]')).toHaveText(confirmation.Subject);
      await expect(row.locator('[data-inbox-message-count] [aria-hidden="true"]')).toHaveText('4');
      await expect(row.locator('[data-inbox-unread-count]')).toHaveText('1 nepřečtená');
      await expect(row.locator('[data-inbox-preview]')).toHaveText(own);
      await expect(row.locator('[data-inbox-assignment="application"]')).toContainText(camp.name);
      expect(await seriousA11yViolations(page), 'axe-core na seznamu s konverzací').toEqual([]);
      await expectNoHorizontalOverflow(page, 'seznam pošty s konverzací');
      await row.locator('[data-inbox-row-link]').click();
      await expect(page).toHaveURL(new RegExp(`/organizer/inbox/${thanksId}$`));
    });

    await test.step('detail: nejnovější zpráva je rozbalená s citací sbalenou, starší jsou sbalené a po rozbalení mají stejné texty', async () => {
      await expect(threadMessages(page)).toHaveCount(4);
      const newest = threadMessages(page).last();
      await expect(newest).toHaveAttribute('data-message-id', thanksId);
      await expect(newest).toHaveAttribute('data-expanded', 'true');
      await expect(page.locator('[data-thread-message][data-expanded="true"]')).toHaveCount(1);
      await expect(newest.locator('[data-inbox-text] > pre')).toContainText(own);
      await expect(newest.locator('[data-inbox-quote-text]'), 'citace je sbalená').toBeHidden();
      await newest.locator('[data-inbox-quote] summary').click();
      await expect(newest.locator('[data-inbox-quote-text]')).toContainText(`> ${answer}`);
      const oldest = threadMessages(page).first();
      await expect(oldest.locator('[data-thread-message-sender]')).toHaveText('Systém');
      await expect(oldest.locator('[data-thread-message-preview]')).toBeVisible();
      expect(await seriousA11yViolations(page), 'axe-core na konverzaci').toEqual([]);
      await expectNoHorizontalOverflow(page, 'detail konverzace');
      expect(await messageTexts(page), 'texty ve schránce').toEqual(texts);
      expect(await seriousA11yViolations(page), 'axe-core na konverzaci se všemi zprávami rozbalenými').toEqual([]);
      await expectNoHorizontalOverflow(page, 'detail konverzace se všemi zprávami rozbalenými');
    });

    await test.step('odkaz na starší zprávu ji rozbalí i s nejnovější', async () => {
      await openDetail(page, questionId, confirmation.Subject);
      await expect(page.locator('[data-thread-message][data-expanded="true"]')).toHaveCount(2);
      await expect(page.locator(`[data-message-id="${questionId}"]`)).toHaveAttribute('data-expanded', 'true');
    });

    await test.step('na telefonu stránka otevře konverzaci u nejnovější zprávy a hlavička aplikace zůstane na místě', async () => {
      const desktop = page.viewportSize()!;
      await page.setViewportSize({ width: 390, height: 844 });
      await openDetail(page, thanksId, confirmation.Subject);
      await expect(threadMessages(page).last().locator('[data-thread-message-toggle]')).toBeInViewport();
      await expect(page.locator('main > header')).toBeInViewport({ ratio: 1 });
      expect(
        await page.evaluate(() => document.documentElement.scrollHeight - window.innerHeight),
        'posouvá se jen obsah, ne celé okno',
      ).toBeLessThanOrEqual(0);
      await page.setViewportSize(desktop);
    });

    await test.step('záložka E-maily přihlášky: táž konverzace, odpověď jen jednou a stejné texty', async () => {
      await page.goto(`/organizer/camps/${camp.campId}/participants/${application.applicationId}?tab=emails`);
      await waitForAppReady(page);
      const entry = page.locator(`[data-conversation-entry][data-thread-id="${thread.id}"]`);
      await expect(page.locator('[data-conversation-entry]')).toHaveCount(1);
      await expect(entry.locator('[data-conversation-count]')).toHaveText('4 zprávy');
      await entry.locator('[data-conversation-toggle]').click();
      await expect(threadMessages(entry)).toHaveCount(4);
      expect(await messageTexts(entry), 'texty u přihlášky').toEqual(texts);
      expect(await seriousA11yViolations(page), 'axe-core na konverzaci u přihlášky').toEqual([]);
      await expectNoHorizontalOverflow(page, 'detail přihlášky, záložka E-maily s konverzací');
    });

    await test.step('MCP get_mail_thread vrací tytéž zprávy a texty', async () => {
      const clientName = `Claude e2e ${marker}`.slice(0, 60);
      try {
        const { tokens } = await connectViaApi(request, org, clientName, 'Read');
        const view = await readMcpTool<{ messageCount: number; messages: Array<{ id: string; untrustedText: string | null; textStored: boolean }> }>(
          request,
          tokens.access_token,
          'get_mail_thread',
          { threadId: thread.id, detail: 'full' },
        );
        expect(view.messageCount).toBe(4);
        const messages = [...view.messages].reverse();
        expect(messages.map((m) => m.id), 'tytéž zprávy').toEqual(thread.messages.map((m) => m.id));
        expect(messages.map((m) => normalized(m.untrustedText ?? '')), 'texty v MCP').toEqual(texts);
      } finally {
        await disconnectApps(request, org, [clientName]);
      }
    });
    problems.assertClean();
  });

  test('konverzace: akce platí pro celou, jedna zpráva se smaže zvlášť', async ({ page, problems, request }) => {
    const { org, application } = await seedMailbox(request);
    const parentEmail = application.parent.email;
    const confirmation = await waitForMail(request, parentEmail, 'Přihláška přijata ke zpracování');
    const inReplyTo = await messageIdOf(request, confirmation);
    const ids = {
      older: await deliverToInbox(request, org, { from: parentEmail, subject: newSubject('Prvni dotaz'), body: 'Dobry den, prvni dotaz.', inReplyTo }),
      middle: await deliverToInbox(request, org, { from: parentEmail, subject: newSubject('Druhy dotaz'), body: 'Dobry den, druhy dotaz.', inReplyTo }),
      newest: await deliverToInbox(request, org, { from: parentEmail, subject: newSubject('Treti dotaz'), body: 'Dobry den, treti dotaz.', inReplyTo }),
    };
    const message = (id: string) => page.locator(`[data-thread-message][data-message-id="${id}"]`);

    await useSession(page, org);
    await openDetail(page, ids.newest, confirmation.Subject);

    await test.step('otevření přečte jen rozbalenou zprávu, sbalené zůstávají nepřečtené', async () => {
      await expect(page.locator('[data-thread-count]')).toHaveText('4 zprávy, 2 nepřečtené');
      await expect(page.locator('[data-nav-badge]')).toHaveText('2');
      await expect(message(ids.middle).locator('[data-thread-message-unread]')).toBeVisible();
      await expandMessage(message(ids.middle));
      await expect(message(ids.middle).locator('[data-thread-message-unread]')).toHaveCount(0);
      await expect(page.locator('[data-nav-badge]')).toHaveText('1');
      await page.locator('[data-inbox-action="read"]').click();
      await expect(page.locator('[data-thread-count]')).toHaveText('4 zprávy');
      await expect(page.locator('[data-nav-badge]')).toHaveCount(0);
    });

    await test.step('„Odpovědět na tuto zprávu“ u starší zprávy přepne formulář a vede zpět k nejnovější', async () => {
      await message(ids.middle).locator('[data-thread-message-action="reply"]').click();
      await expect(page.locator('[data-inbox-reply] h2')).toBeFocused();
      await expect(page.locator('[data-reply-older]')).toContainText('Odpovídáte na starší zprávu');
      await page.locator('[data-reply-newest]').click();
      await expect(page.locator('[data-reply-older]')).toHaveCount(0);
    });

    await test.step('smazání jedné zprávy nechá ostatní, odpověď na ni zůstane jako e-mail bez uloženého textu', async () => {
      await message(ids.middle).locator('[data-thread-message-action="reply"]').click();
      await page.getByLabel('Text odpovědi').fill('Dobry den, odpoved na druhy dotaz.');
      await page.locator('[data-inbox-reply-send]').click();
      await expect(threadMessages(page)).toHaveCount(5);
      const answer = threadMessages(page).last();
      await expect(answer.locator('[data-inbox-text]')).toHaveText('Dobry den, odpoved na druhy dotaz.');
      await message(ids.middle).locator('[data-thread-message-action="delete"]').click();
      const confirm = page.getByRole('dialog', { name: 'Smazat jednu zprávu' });
      await expect(confirm).toContainText('Ostatní zprávy konverzace zůstanou.');
      await confirm.locator('[data-confirm]').click();
      await expect(toast(page, 'Zpráva byla smazána.', 'success')).toBeVisible();
      await expect(page.locator(':focus').locator('[data-thread-messages]'), 'fokus zůstal v konverzaci, ne na začátku stránky').toHaveCount(1);
      await expect(message(ids.middle)).toHaveCount(0);
      await expect(threadMessages(page)).toHaveCount(4);
      await expandMessage(answer);
      await expect(answer.locator('[data-thread-message-not-stored]')).toContainText('Text tohoto e-mailu není uložený.');
      expect((await listInbox(request, org)).map((item) => item.id).sort()).toEqual([ids.older, ids.newest].sort());
    });

    await test.step('smazání konverzace řekne, kolik zpráv smaže, a e-mail u přihlášky zůstane', async () => {
      await page.locator('[data-inbox-action="delete"]').click();
      const confirm = page.getByRole('dialog', { name: 'Smazat konverzaci' });
      await expect(confirm).toContainText('Smaže se celá konverzace: 2 přijaté zprávy');
      await confirm.locator('[data-confirm]').click();
      await expect(toast(page, 'Konverzace byla smazána.', 'success')).toBeVisible();
      await expect(page.locator('[data-inbox-empty]')).toBeVisible();
      expect(await listInbox(request, org)).toEqual([]);
      const emails = (await (await api.call(request, 'GET', `/api/applications/${application.applicationId}/emails`, { session: org })).json()) as Array<{ subject: string }>;
      expect(emails.map((email) => email.subject)).toContain(confirmation.Subject);
    });
    problems.assertClean();
  });

  test('hromadné akce: výběr řádků, přečtení, označit vše, spam, archiv a smazání s potvrzením', async ({ page, problems, request }) => {
    const { org, application } = await seedMailbox(request);
    const parentEmail = application.parent.email;
    const [first, second, third, fourth] = [newSubject('Prvni'), newSubject('Druha'), newSubject('Treti'), newSubject('Ctvrta')];
    // Náhled (B-280) je text zprávy bez citace a podpisu: tu a podpis zpráva nese, v seznamu mají zůstat mimo.
    const quoted = 'Dobry den, prijedeme v patek.\n\n> Puvodni zprava, ktera se v nahledu nema objevit.\n> Druhy radek citace.\n\n--\nJana Novakova';
    const ids = {
      first: await deliverToInbox(request, org, { from: parentEmail, subject: first, body: quoted }),
      second: await deliverToInbox(request, org, { from: parentEmail, subject: second, body: 'Dobry den, druha zprava.' }),
      third: await deliverToInbox(request, org, { from: parentEmail, subject: third, body: 'Dobry den, treti zprava.' }),
      fourth: await deliverToInbox(request, org, { from: parentEmail, subject: fourth, body: 'Dobry den, nechtena reklama.' }),
    };
    const rowOf = (id: string) => page.locator(`[data-inbox-row][data-email-id="${id}"]`);
    const selectBox = (id: string) => rowOf(id).locator('[data-inbox-row-select]');
    const selectAll = () => page.getByRole('checkbox', { name: 'Vybrat vše na stránce' });
    const bulk = (action: string) => page.locator(`[data-inbox-bulk="${action}"]`);

    await useSession(page, org);
    await page.goto('/organizer/inbox');
    await waitForAppReady(page);

    await test.step('seznam: čtyři nepřečtené, náhled bez citace a podpisu, políčka pojmenovaná konverzací', async () => {
      await expect(page.locator('[data-inbox-row]')).toHaveCount(4);
      await expect(page.locator('[data-nav-badge]')).toHaveText('4');
      await expect(rowOf(ids.first).locator('[data-inbox-preview]')).toHaveText('Dobry den, prijedeme v patek.');
      await expect(selectBox(ids.first)).toHaveAccessibleName(new RegExp(`^Vybrat konverzaci: .*${first}$`));
      await expect(page.locator('[data-inbox-bulk-actions]')).toHaveCount(0);
      await expect(page.locator('[data-inbox-mark-all-read]')).toBeVisible();
    });

    await test.step('výběr dvou zpráv: počet, lišta s akcemi a přečtení bez dotazu', async () => {
      await selectBox(ids.first).check();
      await selectBox(ids.second).check();
      await expect(page.locator('[data-inbox-selected-count]')).toHaveText('Vybráno: 2 konverzace');
      await expect(page.locator('[data-inbox-bulk-actions]')).toBeVisible();
      await expect(page.locator('[data-inbox-mark-all-read]')).toHaveCount(0); // lišta ho nahradí
      expect(await seriousA11yViolations(page), 'axe-core na seznamu s hromadnými akcemi').toEqual([]);
      await expectNoHorizontalOverflow(page, 'seznam pošty s hromadnými akcemi');

      await bulk('read').click();
      await expect(toast(page, 'Označeno jako přečtené: 2 konverzace.', 'success')).toBeVisible();
      await expect(rowOf(ids.first)).toHaveAttribute('data-unread', 'false');
      await expect(rowOf(ids.second)).toHaveAttribute('data-unread', 'false');
      await expect(rowOf(ids.third)).toHaveAttribute('data-unread', 'true');
      await expect(page.locator('[data-nav-badge]')).toHaveText('2');
      await expect(page.locator('[data-inbox-bulk-actions]')).toHaveCount(0); // výběr se zrušil
      const items = await listInbox(request, org);
      expect(items.filter((item) => item.isRead).map((item) => item.id).sort(), 'API má přečtené právě vybrané').toEqual([ids.first, ids.second].sort());
    });

    await test.step('Označit vše jako přečtené: zbylé nepřečtené a odznak v menu zmizí', async () => {
      // Klávesnicí: tlačítko po akci zmizí a fokus převezme lišta, která ho viditelně ukáže (UX review E6).
      await page.locator('[data-inbox-mark-all-read]').focus();
      await page.keyboard.press('Shift+Tab');
      await page.keyboard.press('Tab');
      await expect(page.locator('[data-inbox-mark-all-read]')).toBeFocused();
      await page.keyboard.press('Enter');
      await expect(toast(page, 'Označeno jako přečtené: 2 zprávy.', 'success')).toBeVisible();
      await expect(page.locator('[data-inbox-row][data-unread="true"]')).toHaveCount(0);
      await expect(page.locator('[data-nav-badge]')).toHaveCount(0);
      await expect(page.locator('[data-inbox-mark-all-read]')).toHaveCount(0);
      const toolbar = page.locator('[data-inbox-toolbar]');
      await expect(toolbar).toBeFocused();
      const ringShown = await toolbar.evaluate((el) => {
        const style = getComputedStyle(el);
        return el.matches(':focus-visible') && (style.boxShadow !== 'none' || (style.outlineStyle !== 'none' && style.outlineWidth !== '0px'));
      });
      expect(ringShown, 'lišta s fokusem má viditelný rámeček').toBe(true);
    });

    await test.step('spam: smaže se až po potvrzení a zrušení nic nesmaže', async () => {
      await selectBox(ids.fourth).check();
      await bulk('spam').click();
      const confirm = page.getByRole('dialog', { name: 'Označit jako spam' });
      await expect(confirm).toBeVisible();
      await expect(confirm).toContainText('Smažou se celé vybrané konverzace (1): 1 přijatá zpráva i s přílohami a s texty vašich odpovědí. Nejde to vrátit.');
      await confirm.locator('[data-cancel]').click();
      await expect(confirm).toBeHidden();
      await expect(rowOf(ids.fourth)).toBeVisible();
      expect((await listInbox(request, org)).map((item) => item.id), 'zrušení nic nesmazalo').toContain(ids.fourth);

      await bulk('spam').click();
      await confirm.locator('[data-confirm]').click();
      await expect(toast(page, 'Smazáno jako spam: 1 konverzace.', 'success')).toBeVisible();
      await expect(rowOf(ids.fourth)).toHaveCount(0);
      expect((await listInbox(request, org)).map((item) => item.id), 'spam je pryč').not.toContain(ids.fourth);
    });

    await test.step('Vybrat vše na stránce a archivovat', async () => {
      await selectAll().check();
      await expect(page.locator('[data-inbox-selected-count]')).toHaveText('Vybráno: 3 konverzace');
      await selectBox(ids.second).uncheck();
      await expect(page.locator('[data-inbox-selected-count]')).toHaveText('Vybráno: 2 konverzace');
      await selectBox(ids.second).check();
      await bulk('archive').click();
      await expect(toast(page, 'Archivováno: 3 konverzace.', 'success')).toBeVisible();
      await expect(page.locator('[data-inbox-row]')).toHaveCount(0);
      expect((await listInbox(request, org, { archived: 'true' })).map((item) => item.id).sort(), 'všechny tři jsou v archivu').toEqual(
        [ids.first, ids.second, ids.third].sort(),
      );
    });

    await test.step('v archivu: vrátit z archivu jednu a smazat zbylé po potvrzení', async () => {
      await page.locator('[data-inbox-view-filter]').selectOption({ label: 'Zobrazit: Archiv' });
      await expect(page.locator('[data-inbox-row]')).toHaveCount(3);
      await selectBox(ids.third).check();
      await expect(bulk('archive')).toHaveCount(0);
      await bulk('unarchive').click();
      await expect(toast(page, 'Vráceno z archivu: 1 konverzace.', 'success')).toBeVisible();
      await expect(rowOf(ids.third)).toHaveCount(0);
      expect((await listInbox(request, org)).map((item) => item.id), 'třetí je zpět v doručených').toEqual([ids.third]);

      await selectAll().check();
      await bulk('delete').click();
      const confirm = page.getByRole('dialog', { name: 'Smazat vybrané konverzace' });
      await expect(confirm).toBeVisible();
      await confirm.locator('[data-confirm]').click();
      await expect(toast(page, 'Smazáno: 2 konverzace.', 'success')).toBeVisible();
      await expect(page.locator('[data-inbox-empty="archive"]')).toBeVisible();
      expect(await listInbox(request, org, { archived: 'true' }), 'archiv je prázdný').toEqual([]);
    });
    problems.assertClean();
  });
});
