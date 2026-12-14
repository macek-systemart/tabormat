import { expect, type Browser, type BrowserContext, type Page, type WorkerInfo } from '@playwright/test';
import type { Role, RouteSpec } from '../routes';
import { useSession } from './auth';
import { newContextLikeProject } from './contexts';
import { watchForProblems, type ProblemWatcher } from './problems';
import { waitForAppReady } from './ready';
import type { World } from './world';

// Stránka, která přežívá víc obrazovek matice (specs/spa/screens.spec.ts, D-148): jeden start aplikace na workera a roli, další obrazovky se
// otevírají přechodem uvnitř SPA (`Blazor.navigateTo`, tedy tím, co dělá router po kliknutí na odkaz). Start z hlubokého odkazu každé routy
// zkouší specs/screens.spec.ts (desktop-light) a specs/access-control.spec.ts. Co se pro obrazovku kontroluje, je totéž (support/screenChecks.ts).
//
// Co se oproti testu s vlastní stránkou mění, a jak je to ošetřené:
//  - `problems` hlídá jen dobu jedné obrazovky (nový hlídač na obrazovku, s vlastními povoleními); co dorazí po ověření obrazovky, ale
//    před otevřením další (pozdní odpověď), shodí test následující obrazovky s jejím jménem, takže se neztratí.
//  - Dokončení přechodu se pozná podle změny DOM (router vykreslil novou routu), klidu DOM, konce všech požadavků a zmizení skeletonů:
//    samotné `networkidle` by po přechodu uvnitř SPA hned prošlo, protože stránka už ho dosáhla.
//  - Po přechodu se vrátí posuv scrolleru AppShellu na začátek (po startu je nahoře).
//  - Kontext je na worker, ne na test, takže Playwright k němu nepřipojí stopu při chybě; test při pádu přiloží snímek obrazovky.

declare global {
  interface Window {
    Blazor: { navigateTo(uri: string): void };
    __tmNav?: { changes: number; last: number };
  }
}

const QUIET_MS = 500;

interface Hosted {
  context: BrowserContext;
  page: Page;
  inflight: { count: number };
}

export interface ScreenVisit {
  page: Page;
  problems: ProblemWatcher;
  /** Obrazovka se otevřela startem aplikace (první pro roli na tomto workeru), ne přechodem uvnitř SPA. */
  booted: boolean;
}

interface Previous {
  template: string;
  watcher: ProblemWatcher;
  /** Počet problémů v okamžiku, kdy je obrazovka ověřila `assertClean`; co přibude potom, je pozdní. */
  assertedAt?: number;
}

export class ScreenHost {
  private readonly pages = new Map<Role, Hosted>();
  private previous?: Previous;

  constructor(
    private readonly browser: Browser,
    private readonly workerInfo: WorkerInfo,
    private readonly world: World,
  ) {}

  /** Otevře routu (první obrazovka role na workeru startem aplikace, další přechodem uvnitř SPA) a vrátí stránku s hlídačem problémů. */
  async visit(route: RouteSpec, target: string, configure?: (problems: ProblemWatcher) => void): Promise<ScreenVisit> {
    this.finishPrevious();
    const booted = !this.pages.has(route.role);
    const hosted = this.pages.get(route.role) ?? (await this.create(route.role));
    const problems = watchForProblems(hosted.page);
    const previous: Previous = { template: route.template, watcher: problems };
    const assertClean = problems.assertClean.bind(problems);
    problems.assertClean = () => {
      previous.assertedAt = problems.problems.length;
      assertClean();
    };
    this.previous = previous;
    configure?.(problems);

    if (booted) {
      await hosted.page.goto(target);
      await waitForAppReady(hosted.page);
      await this.observeDom(hosted.page);
    } else {
      await this.navigate(hosted, target);
    }
    return { page: hosted.page, problems, booted };
  }

  async dispose(): Promise<void> {
    try {
      this.finishPrevious();
    } finally {
      for (const { context } of this.pages.values()) await context.close();
      this.pages.clear();
    }
  }

  /** Zastaví hlídač předchozí obrazovky; problémy, které přišly po jejím ověření, shodí aktuální test. */
  private finishPrevious(): void {
    const previous = this.previous;
    this.previous = undefined;
    if (!previous) return;
    previous.watcher.stop();
    if (previous.assertedAt === undefined) return; // předchozí test spadl dřív, než obrazovku ověřil: ten už selhal
    const late = previous.watcher.problems.slice(previous.assertedAt);
    if (late.length > 0) throw new Error(`pozdní problémy obrazovky ${previous.template}, která už byla ověřená:\n${late.join('\n')}`);
  }

  private async create(role: Role): Promise<Hosted> {
    const context = await newContextLikeProject(this.browser, this.workerInfo);
    const page = await context.newPage();
    const inflight = { count: 0 };
    page.on('request', () => inflight.count++);
    page.on('requestfinished', () => inflight.count--);
    page.on('requestfailed', () => inflight.count--);
    if (role !== 'anonymous') await useSession(page, await this.world.session(role));
    const hosted = { context, page, inflight };
    this.pages.set(role, hosted);
    return hosted;
  }

  /** Počítá změny DOM (nové a odebrané uzly, text) a čas té poslední: podle nich se pozná, že router vykreslil novou routu a že se ustálila. */
  private async observeDom(page: Page): Promise<void> {
    await page.evaluate(() => {
      const nav = (window.__tmNav = { changes: 0, last: performance.now() });
      new MutationObserver((records) => {
        if (records.some((r) => r.type === 'childList' || r.type === 'characterData')) {
          nav.changes += 1;
          nav.last = performance.now();
        }
      }).observe(document.documentElement, { childList: true, characterData: true, subtree: true });
    });
  }

  private async navigate({ page, inflight }: Hosted, target: string): Promise<void> {
    // Stránka se mohla načíst znovu (celá navigace místo přechodu uvnitř SPA): pozorovatel DOM je pak pryč.
    if (!(await page.evaluate(() => window.__tmNav !== undefined))) await this.observeDom(page);
    await page.evaluate((url) => {
      window.__tmNav!.changes = 0;
      window.Blazor.navigateTo(url);
    }, target);
    await expect
      .poll(() => page.evaluate(() => window.__tmNav?.changes ?? 0), { timeout: 30_000, message: 'po přechodu uvnitř SPA se nic nevykreslilo' })
      .toBeGreaterThan(0);
    await expect
      .poll(
        async () => {
          if (inflight.count > 0) return `čeká ${inflight.count} požadavků`;
          const state = await page.evaluate(() => {
            const busy = Array.from(document.querySelectorAll('.animate-pulse, .animate-spin, .animate-shimmer, [aria-busy="true"]')).filter(
              (el) => (el as HTMLElement).offsetParent !== null,
            ).length;
            return { quiet: performance.now() - window.__tmNav!.last, busy };
          });
          if (state.busy > 0) return `skeleton nebo spinner (${state.busy})`;
          if (state.quiet < QUIET_MS) return 'DOM se ještě mění';
          return inflight.count > 0 ? 'nový požadavek' : 'ustáleno';
        },
        { timeout: 45_000, intervals: [100], message: 'stránka po přechodu uvnitř SPA se neustálila' },
      )
      .toBe('ustáleno');
    await expect(page.locator('#blazor-error-ui')).toBeHidden();
    await page.evaluate(() => document.querySelector('[data-app-scroll]')?.scrollTo(0, 0));
  }
}
