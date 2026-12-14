// Časové limity a počet workerů z prostředí (nastavuje je tools/hw-profile.mjs, pro kontejner Playwrightu je předává deploy/e2e/compose.yml).
// Na pomalém stroji (4 jádra) a při zátěži od cizích běhů by pevné limity padaly na vyhladovění procesoru, ne na chybě (D-137, D-148).

function numberFrom(name: string, fallback: number, allowZero = false): number {
  const raw = process.env[name];
  if (raw === undefined || raw.trim() === '') return fallback;
  const value = Number(raw);
  return Number.isFinite(value) && (value > 0 || (allowZero && value === 0)) ? value : fallback;
}

/** Násobitel časových limitů (`TABORMAT_TIMEOUT_FACTOR`, výchozí 1). */
export const TIMEOUT_FACTOR = numberFrom('TABORMAT_TIMEOUT_FACTOR', 1);

/** Limit v ms vynásobený `TABORMAT_TIMEOUT_FACTOR`; pro explicitní limity ve specech (`test.setTimeout(scaled(120_000))`). */
export function scaled(ms: number): number {
  return Math.round(ms * TIMEOUT_FACTOR);
}

/** Celkový limit běhu v ms (`E2E_GLOBAL_TIMEOUT_MIN`, výchozí 60 min, 0 = bez limitu). */
export const GLOBAL_TIMEOUT_MS = Math.round(numberFrom('E2E_GLOBAL_TIMEOUT_MIN', 60, true) * 60_000);

/** Počet workerů z `E2E_WORKERS` (celé číslo od 1), jinak `undefined`. */
export function workersFromEnv(): number | undefined {
  const value = numberFrom('E2E_WORKERS', 0);
  return Number.isInteger(value) && value >= 1 ? value : undefined;
}
