import net from 'node:net';

// Syrový SMTP klient e2e testů: doručuje poštu do schránek pořadatelů v GreenMailu (support/greenmail.ts, support/inbox.ts), odkud ji API
// stáhne přes IMAP nebo POP3 (D-100); jiná cesta příchozí pošty není. Mluví se ručně přes `net`, aby test viděl přesné kódy odpovědí.

/** SMTP server, se kterým `deliver` mluví (GreenMail e2e stacku: support/greenmail.ts). */
export interface SmtpServer {
  host: string;
  port: number;
}

export interface SmtpReply {
  code: number;
  /** Všechny řádky odpovědi, oddělené \n. */
  text: string;
}

class SmtpSession {
  private buffer = '';
  private wake: (() => void) | undefined;
  private failure: Error | undefined;
  private closed = false;

  private constructor(private readonly socket: net.Socket) {
    socket.setEncoding('utf8');
    socket.on('data', (chunk: string) => {
      this.buffer += chunk;
      this.notify();
    });
    socket.on('error', (error) => {
      this.failure = error;
      this.notify();
    });
    socket.on('close', () => {
      this.closed = true;
      this.notify();
    });
  }

  static async connect(server: SmtpServer): Promise<{ session: SmtpSession; greeting: SmtpReply }> {
    const socket = net.connect(server.port, server.host);
    const session = new SmtpSession(socket);
    const greeting = await session.readReply();
    return { session, greeting };
  }

  private notify(): void {
    const wake = this.wake;
    this.wake = undefined;
    wake?.();
  }

  /** Přečte jednu odpověď (všechny její řádky, `250-` pokračuje, `250 ` končí). */
  async readReply(timeoutMs = 10_000): Promise<SmtpReply> {
    const deadline = Date.now() + timeoutMs;
    const lines: string[] = [];
    for (;;) {
      const end = this.buffer.indexOf('\r\n');
      if (end >= 0) {
        const line = this.buffer.slice(0, end);
        this.buffer = this.buffer.slice(end + 2);
        lines.push(line);
        if (!/^\d{3}-/.test(line)) return { code: Number(line.slice(0, 3)), text: lines.join('\n') };
        continue;
      }
      if (this.failure) throw this.failure;
      if (this.closed) throw new Error('SMTP: server zavřel spojení bez odpovědi');
      const left = deadline - Date.now();
      if (left <= 0) throw new Error(`SMTP: odpověď nedorazila do ${timeoutMs} ms`);
      await new Promise<void>((resolve) => {
        const timer = setTimeout(resolve, left);
        this.wake = () => {
          clearTimeout(timer);
          resolve();
        };
      });
    }
  }

  async command(line: string): Promise<SmtpReply> {
    this.socket.write(`${line}\r\n`);
    return this.readReply();
  }

  /** Pošle zprávu za DATA (řádky bez tečkového zdvojení) a ukončovací tečku; vrátí odpověď na konec dat. */
  async data(lines: string[]): Promise<SmtpReply> {
    const start = await this.command('DATA');
    if (start.code !== 354) return start;
    this.socket.write(`${lines.join('\r\n')}\r\n`);
    return this.command('.');
  }

  close(): void {
    this.socket.destroy();
  }
}

export interface Delivery {
  greeting: SmtpReply;
  ehlo: SmtpReply;
  mailFrom: SmtpReply;
  /** Odpověď na každé RCPT TO, ve stejném pořadí jako příjemci. */
  rcpt: SmtpReply[];
  /** Odpověď na konec dat; jen když aspoň jeden příjemce prošel (jinak se DATA neposílá). */
  data?: SmtpReply;
}

/**
 * Zpráva v podobě řádků RFC 5322 (hlavičky, prázdný řádek, tělo); ASCII, ať je velikost řádků = velikost bajtů. `inReplyTo` je Message-Id
 * zprávy, na kterou zpráva odpovídá (bez `<>`): podle něj API odpověď rodiče spáruje s přihláškou.
 */
export function rfc822(options: { from: string; to: string[]; subject: string; body: string; inReplyTo?: string }): string[] {
  return [
    `From: <${options.from}>`,
    `To: ${options.to.map((address) => `<${address}>`).join(', ')}`,
    `Subject: ${options.subject}`,
    `Message-ID: <e2e-${Date.now().toString(36)}${Math.floor(Math.random() * 1e6).toString(36)}@odesilatel.example.test>`,
    ...(options.inReplyTo ? [`In-Reply-To: <${options.inReplyTo}>`, `References: <${options.inReplyTo}>`] : []),
    '',
    options.body,
  ];
}

export interface MimeAttachment {
  filename: string;
  contentType: string;
  content: Buffer;
}

/**
 * Zpráva MIME (RFC 2045): textová část, volitelně HTML alternativa (`multipart/alternative`) a přílohy v base64
 * (`multipart/mixed`). Hlavičky dává `rfc822`; název přílohy a HTML jsou ASCII, ať je velikost řádků = velikost bajtů, text smí mít
 * diakritiku (pak jde jako UTF-8). Bez HTML a příloh je to prostá textová zpráva s hlavičkami MIME.
 */
export function rfc822Mime(options: {
  from: string;
  to: string[];
  subject: string;
  body: string;
  html?: string;
  attachments?: MimeAttachment[];
  inReplyTo?: string;
}): string[] {
  const stamp = `${Date.now().toString(36)}${Math.floor(Math.random() * 1e6).toString(36)}`;
  const mixed = `e2e-mixed-${stamp}`;
  const alternative = `e2e-alternative-${stamp}`;
  const attachments = options.attachments ?? [];
  // rfc822 končí prázdným řádkem a tělem; tady se tělo skládá z částí MIME, takže se oba odřežou.
  const headers = rfc822({ from: options.from, to: options.to, subject: options.subject, body: '', inReplyTo: options.inReplyTo }).slice(0, -2);
  const ascii = Buffer.byteLength(options.body) === options.body.length;
  const text = [`Content-Type: text/plain; charset=${ascii ? 'us-ascii' : 'utf-8'}`, `Content-Transfer-Encoding: ${ascii ? '7bit' : '8bit'}`, '', options.body];
  const textPart =
    options.html === undefined
      ? text
      : [
          `Content-Type: multipart/alternative; boundary="${alternative}"`,
          '',
          `--${alternative}`,
          ...text,
          `--${alternative}`,
          'Content-Type: text/html; charset=us-ascii',
          'Content-Transfer-Encoding: 7bit',
          '',
          options.html,
          `--${alternative}--`,
        ];
  if (attachments.length === 0) return [...headers, 'MIME-Version: 1.0', ...textPart];
  return [
    ...headers,
    'MIME-Version: 1.0',
    `Content-Type: multipart/mixed; boundary="${mixed}"`,
    '',
    `--${mixed}`,
    ...textPart,
    ...attachments.flatMap((attachment) => [
      `--${mixed}`,
      `Content-Type: ${attachment.contentType}; name="${attachment.filename}"`,
      'Content-Transfer-Encoding: base64',
      `Content-Disposition: attachment; filename="${attachment.filename}"`,
      '',
      ...(attachment.content.toString('base64').match(/.{1,76}/g) ?? []),
    ]),
    `--${mixed}--`,
  ];
}

/**
 * Jedna SMTP transakce: EHLO, MAIL FROM, RCPT TO za každého příjemce a, projde-li aspoň jeden, DATA se zprávou.
 * Spojení se na konci vždy zavře. Vrací odpovědi serveru, aby test mohl ověřit kódy.
 */
export async function deliver(options: {
  from: string;
  to: string[];
  message?: string[];
  helo?: string;
  /** Kam se zpráva doručuje. */
  server: SmtpServer;
}): Promise<Delivery> {
  const { session, greeting } = await SmtpSession.connect(options.server);
  try {
    const ehlo = await session.command(`EHLO ${options.helo ?? 'odesilatel.example.test'}`);
    const mailFrom = await session.command(`MAIL FROM:<${options.from}>`);
    const rcpt: SmtpReply[] = [];
    for (const recipient of options.to) rcpt.push(await session.command(`RCPT TO:<${recipient}>`));
    const delivery: Delivery = { greeting, ehlo, mailFrom, rcpt };
    if (rcpt.some((reply) => reply.code === 250)) {
      delivery.data = await session.data(options.message ?? rfc822({ from: options.from, to: options.to, subject: 'e2e', body: 'e2e' }));
    }
    await session.command('QUIT').catch(() => undefined);
    return delivery;
  } finally {
    session.close();
  }
}
