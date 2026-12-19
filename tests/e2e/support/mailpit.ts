import { expect, type APIRequestContext, type APIResponse } from '@playwright/test';
import { E2E } from './env';

// Mailpit REST API (deploy/e2e/compose.yml): GET /api/v1/search?query=…, GET /api/v1/message/{id}.

export interface MailSummary {
  ID: string;
  Subject: string;
  To: Array<{ Address: string }>;
  Snippet: string;
}

/** Adresa z hlavičky e-mailu (Mailpit ji rozkóduje: `Name` je zobrazované jméno bez kódování). */
export interface MailAddress {
  Name: string;
  Address: string;
}

export interface MailDetail extends MailSummary {
  From: MailAddress;
  /** Bez hlavičky Reply-To Mailpit vrací prázdné pole (nebo null). */
  ReplyTo: MailAddress[] | null;
  HTML: string;
  Text: string;
  Attachments: Array<{ PartID: string; FileName: string; ContentType: string; Size: number }>;
}

/** Část předmětu e-mailu s ověřovacím kódem (šablona `email-verification`, D-059); kód sám v předmětu není. */
export const VERIFICATION_SUBJECT = 'ověřte svůj e-mail';
/** Část předmětu zkušebního e-mailu prvního nastavení („Ověřovací kód pro první nastavení: 123456“); posílá ho API přímo přes nový SMTP server. */
export const SETUP_CODE_SUBJECT = 'Ověřovací kód pro první nastavení';
/** Část předmětu upozornění „Účet s tímto e-mailem už máte“ (šablona `registration-existing-account`, D-059). */
export const EXISTING_ACCOUNT_SUBJECT = 'účet s tímto e-mailem už máte';

/**
 * E-maily registrace (D-059) čtou seedy (`api.registerParent` / `registerOrganizer` ověří účet kódem) a testy
 * registrace jejich vlastními pomocníky níže. Obecné pomocníky (`waitForMail`, `countMails`, `waitForNewMail`) je
 * vynechávají, takže testy dál počítají jen e-maily svého toku, jako před ověřením e-mailu.
 */
const isRegistrationMail = (mail: MailSummary) =>
  mail.Subject.includes(VERIFICATION_SUBJECT) || mail.Subject.includes(EXISTING_ACCOUNT_SUBJECT);

/**
 * GET na Mailpit API. Když server zavře keep-alive spojení ve chvíli, kdy po něm klient posílá další dotaz, skončí GET
 * chybou přenosu `ECONNRESET` („socket hang up“) bez odpovědi (stalo se v gate full 2026-12-03). Dotazy jsou jen čtení,
 * takže takovou chybu přenosu zopakujeme (nejvýš třikrát); odpověď s chybovým stavem HTTP se neopakuje a jiné chyby
 * projdou beze změny. `expect.poll` výjimku z callbacku neopakuje, jedno shozené spojení by jinak shodilo celý test.
 */
async function mailpitGet(request: APIRequestContext, path: string): Promise<APIResponse> {
  for (let attempt = 1; ; attempt++) {
    try {
      return await request.get(`${E2E.mailpitUrl}${path}`);
    } catch (error) {
      if (attempt >= 3 || !/ECONNRESET|socket hang up/.test(String(error))) {
        throw error;
      }
    }
  }
}

/** E-maily pro adresáta bez e-mailů registrace, nejnovější první (Mailpit řadí od nejnovějšího). */
async function mailsTo(request: APIRequestContext, to: string, subjectPart?: string): Promise<MailSummary[]> {
  const query = encodeURIComponent(`to:"${to}"${subjectPart ? ` subject:"${subjectPart}"` : ''}`);
  const res = await mailpitGet(request, `/api/v1/search?query=${query}&limit=50`);
  const body = (await res.json()) as { messages: MailSummary[] };
  return body.messages.filter((m) => !isRegistrationMail(m));
}

/** Počká, až do Mailpitu dorazí e-mail pro daného adresáta (volitelně s částí předmětu), a vrátí jeho detail. */
export async function waitForMail(
  request: APIRequestContext,
  to: string,
  subjectPart?: string,
  timeoutMs = 30_000,
): Promise<MailDetail> {
  expect(E2E.mailpitUrl, 'Mailpit je dostupný jen v lokálním e2e stacku').not.toBe('');
  let found: MailSummary | undefined;
  await expect
    .poll(
      async () => {
        found = (await mailsTo(request, to, subjectPart))[0];
        return Boolean(found);
      },
      { timeout: timeoutMs, message: `e-mail pro ${to}${subjectPart ? ` („${subjectPart}“)` : ''} nedorazil` },
    )
    .toBe(true);
  const detail = await mailpitGet(request, `/api/v1/message/${found!.ID}`);
  return (await detail.json()) as MailDetail;
}

/** Počet e-mailů pro adresáta bez e-mailů registrace (pro ověření, že se něco NEposlalo nebo neposlalo dvakrát). */
export async function countMails(request: APIRequestContext, to: string): Promise<number> {
  return (await mailsTo(request, to)).length;
}

/**
 * Počká na NOVÝ e-mail pro adresáta (počet zpráv > `afterCount`) a vrátí nejnovější detail.
 * Pro opakované akce (např. několik žádostí o reset hesla), kde by waitForMail vrátil starší zprávu.
 */
export async function waitForNewMail(
  request: APIRequestContext,
  to: string,
  afterCount: number,
  timeoutMs = 30_000,
): Promise<MailDetail> {
  await expect
    .poll(() => countMails(request, to), { timeout: timeoutMs, message: `nový e-mail pro ${to} nedorazil` })
    .toBeGreaterThan(afterCount);
  const newest = (await mailsTo(request, to))[0];
  const detail = await mailpitGet(request, `/api/v1/message/${newest.ID}`);
  return (await detail.json()) as MailDetail;
}

// ---------------------------------------------------------------------------------------------------------------
// Registrace s ověřením e-mailu (D-059): nový účet dostane 6místný kód (i jako odkaz), existující e-mail upozornění.
// Seedy i journeys čtou kód odsud, jako by ho četl majitel schránky — žádné obcházení ověření v testech.

/** E-maily pro adresáta, jejichž předmět obsahuje `subjectPart` (nejnovější první; Mailpit řadí od nejnovějšího). */
async function mailsWithSubject(request: APIRequestContext, to: string, subjectPart: string): Promise<MailSummary[]> {
  const query = encodeURIComponent(`to:"${to}"`);
  const res = await mailpitGet(request, `/api/v1/search?query=${query}&limit=50`);
  const body = (await res.json()) as { messages: MailSummary[] };
  return body.messages.filter((m) => m.Subject.includes(subjectPart));
}

/** Kolik e-mailů s částí předmětu `subjectPart` už adresát v Mailpitu má. */
export async function countMailsWithSubject(request: APIRequestContext, to: string, subjectPart: string): Promise<number> {
  return (await mailsWithSubject(request, to, subjectPart)).length;
}

/**
 * Počká, až pro adresáta dorazí aspoň `count` e-mailů s částí předmětu `subjectPart` (diakritika se porovnává tady,
 * ne ve vyhledávání Mailpitu), a vrátí detail nejnovějšího.
 */
export async function waitForMailWithSubject(
  request: APIRequestContext,
  to: string,
  subjectPart: string,
  count = 1,
  timeoutMs = 30_000,
): Promise<MailDetail> {
  expect(E2E.mailpitUrl, 'Mailpit je dostupný jen v lokálním e2e stacku').not.toBe('');
  let newest: MailSummary | undefined;
  await expect
    .poll(
      async () => {
        const mails = await mailsWithSubject(request, to, subjectPart);
        newest = mails[0];
        return mails.length;
      },
      { timeout: timeoutMs, message: `e-mail „${subjectPart}“ pro ${to} (${count}.) nedorazil` },
    )
    .toBeGreaterThanOrEqual(count);
  const detail = await mailpitGet(request, `/api/v1/message/${newest!.ID}`);
  return (await detail.json()) as MailDetail;
}

/**
 * Ověřovací kód registrace z nejnovějšího e-mailu s kódem pro adresáta; čeká, až jich dorazí aspoň `count`
 * (po „Poslat nový kód“ o jeden víc). Kód se čte z odkazu e-mailu `…/auth/verify-email#email=…&code=123456`.
 */
export async function waitForVerificationCode(request: APIRequestContext, to: string, count = 1): Promise<string> {
  const mail = await waitForMailWithSubject(request, to, VERIFICATION_SUBJECT, count);
  const match = /code=(\d{6})/.exec(mail.Text ?? '') ?? /code=(\d{6})/.exec(mail.HTML ?? '');
  expect(match, `e-mail s kódem pro ${to} nese odkaz s kódem`).not.toBeNull();
  return match![1];
}

/**
 * Kód prvního nastavení instance (`/setup`) z nejnovějšího zkušebního e-mailu pro adresáta; čeká, až jich dorazí aspoň `count`
 * (po „Poslat nový kód“ o jeden víc). Kód je 6místný v předmětu e-mailu, jako ho čte majitel schránky.
 */
export async function waitForSetupCode(request: APIRequestContext, to: string, count = 1): Promise<string> {
  const mail = await waitForMailWithSubject(request, to, SETUP_CODE_SUBJECT, count);
  const match = /(\d{6})\s*$/.exec(mail.Subject);
  expect(match, `předmět e-mailu s kódem pro ${to} končí 6místným kódem: „${mail.Subject}“`).not.toBeNull();
  return match![1];
}

/** Odkaz „Ověřit e-mail a přihlásit se“ z nejnovějšího e-mailu s kódem (kód je ve fragmentu za #). */
export async function waitForVerificationLink(request: APIRequestContext, to: string, count = 1): Promise<string> {
  const mail = await waitForMailWithSubject(request, to, VERIFICATION_SUBJECT, count);
  const match = /href="([^"]*\/auth\/verify-email#[^"]*)"/.exec(mail.HTML ?? '');
  expect(match, `e-mail s kódem pro ${to} nese odkaz na ověření`).not.toBeNull();
  return match![1].replace(/&amp;/g, '&');
}

// ---------------------------------------------------------------------------------------------------------------
// Odesílatel e-mailů: všechno, co nejde vlastním SMTP pořadatele, odchází SMTP instance (`Smtp__*`, v e2e stacku Mailpit) z adresy
// instance; e-mail pořadatele rodiči nese v Reply-To kontaktní e-mail pořadatele, takže odpověď rodiče dojde pořadateli.

/** Hlavičky e-mailu tak, jak je vrací Mailpit (název → hodnoty; `Message-Id` bývá s `<…>`). */
export async function mailHeaders(request: APIRequestContext, mail: MailDetail): Promise<Record<string, string[]>> {
  const res = await mailpitGet(request, `/api/v1/message/${mail.ID}/headers`);
  expect(res.status(), 'hlavičky e-mailu').toBe(200);
  return (await res.json()) as Record<string, string[]>;
}

/** Message-Id e-mailu bez `<>`: odpověď, která ho nese v In-Reply-To, API přiřadí k přihlášce, ke které e-mail patřil. */
export async function messageIdOf(request: APIRequestContext, mail: MailDetail): Promise<string> {
  const id = (await mailHeaders(request, mail))['Message-Id']?.[0]?.replace(/^<|>$/g, '');
  expect(id, 'e-mail má Message-Id').toBeTruthy();
  return id!;
}

/** Odesílatel e-mailů e2e stacku (`Smtp__FromEmail`). */
export const SYSTEM_SENDER = 'noreply@tabormat.test';

/**
 * E-mail rodiči od pořadatele odešel SMTP instance: From je adresa instance, Reply-To je právě jedna adresa, kontaktní e-mail pořadatele
 * (`replyTo`) se jménem organizace (`replyToName`), a Message-Id je `<{32 hexa}@doména odesílatele>`: podle něj se odpověď rodiče
 * spáruje s přihláškou (In-Reply-To, References).
 */
export async function expectOrganizerSender(
  request: APIRequestContext,
  mail: MailDetail,
  expected: { replyTo: string; replyToName: string },
): Promise<void> {
  expect(mail.From.Address, 'From: adresa instance').toBe(SYSTEM_SENDER);
  const replyTo = mail.ReplyTo ?? [];
  expect(replyTo, 'Reply-To je právě jedna adresa').toHaveLength(1);
  expect(replyTo[0].Address, 'Reply-To: kontaktní e-mail pořadatele').toBe(expected.replyTo);
  expect(replyTo[0].Name, 'Reply-To: jméno organizace').toBe(expected.replyToName);
  const messageId = (await mailHeaders(request, mail))['Message-Id'] ?? [];
  expect(messageId, 'Message-Id z domény odesílatele').toHaveLength(1);
  expect(messageId[0]).toMatch(new RegExp(`^<[0-9a-f]{32}@${escapeRegExp(SYSTEM_SENDER.split('@')[1])}>$`));
}

/** Systémový e-mail (účet, registrace, e-mail pořadateli) odešel z adresy instance, bez Reply-To, s Message-Id z její domény. */
export async function expectSystemSender(request: APIRequestContext, mail: MailDetail): Promise<void> {
  expect(mail.From.Address, 'From: adresa instance').toBe(SYSTEM_SENDER);
  expect(mail.ReplyTo ?? [], 'systémový e-mail nemá Reply-To').toHaveLength(0);
  const messageId = (await mailHeaders(request, mail))['Message-Id'] ?? [];
  expect(messageId, 'Message-Id z domény instance').toHaveLength(1);
  expect(messageId[0]).toMatch(new RegExp(`^<[0-9a-f]{32}@${escapeRegExp(SYSTEM_SENDER.split('@')[1])}>$`));
}

function escapeRegExp(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

/** Obsah přílohy e-mailu. */
export async function mailAttachment(request: APIRequestContext, mail: MailDetail, partId: string): Promise<Buffer> {
  const res = await mailpitGet(request, `/api/v1/message/${mail.ID}/part/${partId}`);
  expect(res.status(), 'příloha e-mailu').toBe(200);
  return res.body();
}
