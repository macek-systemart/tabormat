import type { ProblemWatcher } from './problems';

/**
 * Chromium hlásí do konzole každý pokus spustit skript v rámu se sandboxem bez allow-scripts (náhled podpisu v „Nastavení
 * pošty“, HTML přijatého e-mailu v poště). Rám sám skript nemá (srcdoc s HTML bez skriptů); pokusy dělá Playwright: init
 * skripty při vzniku rámu a čtení přes frameLocator (podle trace). Hláška je důkaz, že sandbox drží, ne chyba aplikace, a
 * vzniká už tím, že stránka rám vykreslí. Povoluje se proto jen v testech, které takovou stránku otevírají, nikdy globálně.
 */
export function allowSandboxFrameNotice(problems: Pick<ProblemWatcher, 'allowConsole'>): void {
  problems.allowConsole(/^Blocked script execution in 'about:srcdoc' because the document's frame is sandboxed/);
}
