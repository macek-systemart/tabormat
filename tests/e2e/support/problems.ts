import { expect, type ConsoleMessage, type Page, type Request, type Response } from '@playwright/test';
import { E2E } from './env';

// Na každé stránce platí: 0 chyb v konzoli, 0 nezachycených výjimek, 0 neočekávaných HTTP ≥ 400 a 0 požadavků mimo
// aplikaci (frontend, API). Výjimky se povolují jen explicitně a s důvodem (allow*), nikdy globálně.

const appOrigins = () => [new URL(E2E.baseUrl).origin, new URL(E2E.apiUrl).origin];

export interface ProblemOptions {
  /**
   * Origin aplikace, na které test běží, když to není hlavní instance (projekt `demo`: E2E.demoUrl); jen ten pak není cizí požadavek.
   * Výchozí jsou baseUrl a apiUrl hlavní instance.
   */
  appOrigin?: string;
  /** HTTP odpovědi ≥ 400, které daný test záměrně vyvolává (např. 401 při špatném hesle). */
  allowStatus?: Array<{ urlPart: string; status: number }>;
  /** Texty konzolových chyb, které test záměrně vyvolává. */
  allowConsole?: RegExp[];
  /** Další originy, na které test záměrně posílá prohlížeč (falešný Google stacku); jinak je každý požadavek mimo aplikaci problém. */
  allowOrigins?: string[];
}

export interface ProblemWatcher {
  problems: string[];
  /** Povolí HTTP status, který test záměrně vyvolává (vždy s komentářem proč). */
  allowStatus(urlPart: string, status: number): void;
  /** Povolí konzolovou chybu, kterou test záměrně vyvolává (vždy s komentářem proč). */
  allowConsole(pattern: RegExp): void;
  /** Povolí požadavky na další origin, kam test záměrně posílá prohlížeč (vždy s komentářem proč). */
  allowOrigin(url: string): void;
  assertClean(): void;
  /** Přestane poslouchat (stránka, která přežívá víc testů, viz support/screenHost.ts); nalezené problémy zůstávají v `problems`. */
  stop(): void;
}

export function watchForProblems(page: Page, options: ProblemOptions = {}): ProblemWatcher {
  const problems: string[] = [];
  const origins = options.appOrigin ? [new URL(options.appOrigin).origin] : appOrigins();

  const onConsole = (msg: ConsoleMessage) => {
    if (msg.type() !== 'error') return;
    const text = msg.text();
    if (options.allowConsole?.some((r) => r.test(text))) return;
    // Prohlížeč loguje každou odpověď ≥ 400 i jako konzolovou chybu; ty řeší handler 'response' s allowlistem.
    if (/Failed to load resource: the server responded with a status of/.test(text)) return;
    problems.push(`console.error: ${text}`);
  };
  const onPageError = (err: Error) => problems.push(`pageerror: ${err.message}`);
  const onResponse = (res: Response) => {
    const status = res.status();
    if (status < 400) return;
    const url = res.url();
    if (options.allowStatus?.some((a) => a.status === status && url.toLowerCase().includes(a.urlPart.toLowerCase()))) return;
    problems.push(`HTTP ${status}: ${res.request().method()} ${url}`);
  };
  const onRequestFailed = (req: Request) => {
    const failure = req.failure()?.errorText ?? '';
    // Zrušené požadavky při navigaci nejsou chyba.
    if (/ERR_ABORTED|NS_BINDING_ABORTED/.test(failure)) return;
    problems.push(`request failed: ${req.method()} ${req.url()} ${failure}`);
  };
  const onRequest = (req: Request) => {
    const url = req.url();
    if (url.startsWith('data:') || url.startsWith('blob:')) return;
    const origin = new URL(url).origin;
    if (!origins.includes(origin) && !options.allowOrigins?.some((allowed) => new URL(allowed).origin === origin)) {
      problems.push(`foreign request: ${url}`);
    }
  };
  page.on('console', onConsole);
  page.on('pageerror', onPageError);
  page.on('response', onResponse);
  page.on('requestfailed', onRequestFailed);
  page.on('request', onRequest);

  return {
    problems,
    allowStatus(urlPart, status) {
      (options.allowStatus ??= []).push({ urlPart, status });
    },
    allowConsole(pattern) {
      (options.allowConsole ??= []).push(pattern);
    },
    allowOrigin(url) {
      (options.allowOrigins ??= []).push(url);
    },
    assertClean() {
      expect(problems, 'konzole, síť a cizí požadavky musí být čisté').toEqual([]);
    },
    stop() {
      page.off('console', onConsole);
      page.off('pageerror', onPageError);
      page.off('response', onResponse);
      page.off('requestfailed', onRequestFailed);
      page.off('request', onRequest);
    },
  };
}
