import { expect, type APIRequestContext } from '@playwright/test';
import * as api from './api';
import { execSql } from './db';
import { createMailbox, GREENMAIL_SMTP, MAILBOX_SERVER, type Mailbox } from './greenmail';
import { deliver, rfc822Mime, type MimeAttachment } from './smtp';
import { scaled } from './timeouts';

// Schránka pořadatele (D-098, D-101): zprávy se do ní dostávají jen stažením z vlastní schránky pořadatele (D-100). Test pořadateli připojí
// schránku v GreenMailu (support/greenmail.ts), zprávu do ní doručí SMTP GreenMailu a počká, až ji API stáhne (kolo každé 2 s v e2e stacku)
// a zpracování na pozadí ji zařadí do schránky v aplikaci (`GET api/organizers/{id}/inbox`).

/** Řádek seznamu schránky, jen pole, která e2e čte (`InboxListItemResponse`). */
export interface InboxItem {
  id: string;
  subject: string;
  isRead: boolean;
  isArchived: boolean;
  campId: string | null;
  applicationId: string | null;
  attachmentCount: number;
  /** Začátek textu zprávy bez citací a podpisu (B-280). */
  preview: string;
  /** Pořadatel na zprávu odpověděl (B-282). */
  isReplied: boolean;
}

/** Odeslaná odpověď u zprávy (`InboxSentReplyResponse`, B-282), jen pole, která e2e čte. */
export interface InboxReply {
  recipient: string;
  subject: string;
  body: string;
  attachments: Array<{ fileName: string; size: number }>;
  deliveryStatus: string;
}

/** Odpovědi, které pořadatel u zprávy odeslal (detail zprávy), nejstarší první. */
export async function listReplies(request: APIRequestContext, org: api.OrganizerAccount, emailId: string): Promise<InboxReply[]> {
  const res = await api.call(request, 'GET', `/api/organizers/${org.organizerId}/inbox/${emailId}`, { session: org });
  return ((await res.json()) as { replies: InboxReply[] }).replies;
}

/** Zprávy schránky pořadatele (výchozí pohled: bez archivu), nejnovější první. */
export async function listInbox(request: APIRequestContext, org: api.OrganizerAccount, query: Record<string, string> = {}): Promise<InboxItem[]> {
  const search = new URLSearchParams({ pageSize: '50', ...query });
  const res = await api.call(request, 'GET', `/api/organizers/${org.organizerId}/inbox?${search}`, { session: org });
  return ((await res.json()) as { items: InboxItem[] }).items;
}

/** Přiřadí zprávu k přihlášce, jako to udělá pořadatel v dialogu „Přiřazení zprávy“ (`PUT …/inbox/{id}/assignment`); příjem pošty ji nepřiřazuje sám, jen navrhne. */
export async function assignInboxMessage(request: APIRequestContext, org: api.OrganizerAccount, emailId: string, applicationId: string): Promise<void> {
  await api.call(request, 'PUT', `/api/organizers/${org.organizerId}/inbox/${emailId}/assignment`, { session: org, data: { applicationId } });
}

/**
 * Připojí pořadateli novou schránku v GreenMailu (IMAP, jak ji zadá v „Nastavení pošty“) a ověří ji testem spojení: test určí výchozí bod,
 * od kterého se stahuje, takže všechno, co do schránky přijde potom, API stáhne.
 */
export async function connectMailbox(request: APIRequestContext, org: api.OrganizerAccount): Promise<Mailbox> {
  const mailbox = await createMailbox();
  await api.call(request, 'PUT', `/api/organizers/${org.organizerId}/mail-settings/mailbox`, {
    session: org,
    data: {
      protocol: 'Imap',
      host: MAILBOX_SERVER.host,
      port: MAILBOX_SERVER.imapPort,
      security: 'StartTls',
      username: mailbox.login,
      password: mailbox.password,
      enabled: true,
    },
  });
  const test = await api.call(request, 'POST', `/api/organizers/${org.organizerId}/mail-settings/mailbox/test`, { session: org });
  const result = (await test.json()) as { success: boolean; category?: string | null };
  expect(result.success, `test schránky pořadatele (${result.category ?? 'bez kategorie'})`).toBe(true);
  return mailbox;
}

// Schránky připojené v tomto workeru, podle pořadatele: druhá zpráva téhož pořadatele jde do stejné schránky.
const mailboxes = new Map<string, Promise<Mailbox>>();

/** Schránka pořadatele v GreenMailu; při první zprávě se připojí (`connectMailbox`). */
export function organizerMailbox(request: APIRequestContext, org: api.OrganizerAccount): Promise<Mailbox> {
  let mailbox = mailboxes.get(org.organizerId);
  if (!mailbox) {
    mailbox = connectMailbox(request, org);
    mailboxes.set(org.organizerId, mailbox);
    mailbox.catch(() => mailboxes.delete(org.organizerId));
  }
  return mailbox;
}

/**
 * Doručí zprávu do schránky pořadatele v GreenMailu (hlavička `To` je `to`, jinak adresa schránky; `inReplyTo` je Message-Id e-mailu, na který
 * zpráva odpovídá) a počká, až ji API stáhne a zařadí do schránky v aplikaci. Předmět musí být pro test jedinečný (podle něj se zpráva najde).
 * Vrací id zprávy ve schránce.
 */
export async function deliverToInbox(
  request: APIRequestContext,
  org: api.OrganizerAccount,
  options: { from: string; subject: string; body: string; html?: string; attachments?: MimeAttachment[]; to?: string; inReplyTo?: string },
): Promise<string> {
  const mailbox = await organizerMailbox(request, org);
  const message = rfc822Mime({
    from: options.from,
    to: [options.to ?? mailbox.address],
    subject: options.subject,
    body: options.body,
    html: options.html,
    attachments: options.attachments,
    inReplyTo: options.inReplyTo,
  });
  const result = await deliver({ from: options.from, to: [mailbox.address], message, server: GREENMAIL_SMTP });
  expect(result.rcpt.map((reply) => reply.code), 'GreenMail přijme poštu pro schránku').toEqual([250]);
  expect(result.data?.code, 'GreenMail zprávu uložil').toBe(250);

  let id: string | undefined;
  await expect
    .poll(
      async () => {
        id = (await listInbox(request, org, { search: options.subject }))[0]?.id;
        return id !== undefined;
      },
      { timeout: scaled(45_000), message: `zpráva „${options.subject}“ se neobjevila ve schránce` },
    )
    .toBe(true);
  return id!;
}

/** Odesílatel jedinečný pro test (smyšlená doména; ověření odesílatele je v e2e stacku vypnuté, MailVerification__Enabled). */
export const newInboxSender = () => `e2e-${api.uid()}@odesilatel.example.test`;

/**
 * Koncept odpovědi, který by napsal AI asistent (D-120, `InboxReplyDraft`). Vznikne jen nástrojem MCP `reply_to_inbox_message`, který
 * e2e stack nevolá (OAuth klient s tokenem je mimo prohlížeč), takže se řádek zapíše přímo do databáze lokálního stacku, jako to
 * dělá `support/db.ts` u stavu, který API vyrobit neumí. Pořadatel i jeho uživatel jsou z přihlášení; jméno klienta je to, co by uživatel viděl.
 */
export async function seedAiReplyDraft(org: api.OrganizerAccount, emailId: string, clientName: string, body: string): Promise<void> {
  const inserted = await execSql(
    'INSERT INTO "InboxReplyDrafts" ("Id", "InboundEmailId", "CreatedByUserId", "ClientName", "Body", "CreatedAt", "UpdatedAt") VALUES (gen_random_uuid(), $1, $2, $3, $4, now(), now())',
    [emailId, org.userId, clientName, body],
  );
  expect(inserted, 'koncept se zapsal').toBe(1);
}

/** Zbývá u zprávy koncept (řádek v `InboxReplyDrafts`)? */
export async function aiReplyDraftExists(emailId: string): Promise<boolean> {
  return (await execSql('SELECT 1 FROM "InboxReplyDrafts" WHERE "InboundEmailId" = $1', [emailId])) > 0;
}
