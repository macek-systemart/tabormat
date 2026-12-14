import { expect } from '@playwright/test';
import { uid } from './api';
import { deliver, rfc822 } from './smtp';

// „Schránka pořadatele“ e2e stacku (D-100, E5): GreenMail (deploy/e2e/compose.yml), skutečný IMAP a POP3 server, ke kterému se API
// přihlásí. Test ho vidí zvenku (REST API a SMTP na loopbacku), API uvnitř sítě stacku jako `greenmail:3143` (IMAP) a `greenmail:3110`
// (POP3), bez TLS (stráž to povolí jen v E2E, MailSecurity__AllowPrivateHosts). Heslo je ASCII: GreenMail čte heslo IMAP `LOGIN` jako Latin-1.

/** Jak se k serveru připojuje API (v síti stacku). */
export const MAILBOX_SERVER = { host: 'greenmail', imapPort: 3143, pop3Port: 3110 } as const;

const REST = 'http://127.0.0.1:18081';
/** SMTP GreenMailu, kterým testy doručují do schránek (obálka určuje schránku, hlavička `To` může nést cokoli). */
export const GREENMAIL_SMTP = { host: '127.0.0.1', port: 13025 } as const;
const DOMAIN = 'schranka.example.test';

export interface Mailbox {
  /** Přihlašovací jméno (IMAP i POP3 se přihlašují jménem, ne adresou). */
  login: string;
  password: string;
  /** Adresa schránky: sem se doručuje (SMTP obálka). */
  address: string;
}

/** Založí uživatele v GreenMailu; počká, až server odpovídá (kontejner naběhne později než API). */
export async function createMailbox(): Promise<Mailbox> {
  const id = uid();
  const mailbox: Mailbox = { login: `e2e-${id}`, password: `heslo-ke-schrance-${id}`, address: `e2e-${id}@${DOMAIN}` };
  const deadline = Date.now() + 60_000;
  let lastError = '';
  for (;;) {
    try {
      const response = await fetch(`${REST}/api/user`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ login: mailbox.login, email: mailbox.address, password: mailbox.password }),
      });
      if (response.ok) return mailbox;
      lastError = `HTTP ${response.status}`;
    } catch (error) {
      lastError = error instanceof Error ? error.message : String(error);
    }
    if (Date.now() > deadline) throw new Error(`GreenMail (${REST}) neodpovídá: ${lastError}`);
    await new Promise((resolve) => setTimeout(resolve, 500));
  }
}

/**
 * Vloží do schránky zprávu, jako by ji někdo poslal na adresu pořadatele a ten ji přeposlal do své schránky (hlavička `To` nese
 * `recipients`, obálka schránku). Vrací odesílatele a předmět, podle kterých se zpráva v databázi najde.
 */
export async function putMail(mailbox: Mailbox, options: { recipients: string[]; subject?: string; body?: string }): Promise<{ from: string; subject: string }> {
  const from = `e2e-${uid()}@odesilatel.example.test`;
  const subject = options.subject ?? `Dotaz ${uid()}`;
  const result = await deliver({
    from,
    to: [mailbox.address],
    message: rfc822({ from, to: options.recipients, subject, body: options.body ?? 'Dobry den, ptam se na tabor.' }),
    server: GREENMAIL_SMTP,
  });
  expect(result.rcpt.map((reply) => reply.code), 'GreenMail přijme poštu pro schránku').toEqual([250]);
  expect(result.data?.code, 'GreenMail zprávu uložil').toBe(250);
  return { from, subject };
}
