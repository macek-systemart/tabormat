import pg from 'pg';
import { E2E } from './env';

// Přímý zápis do databáze lokálního e2e stacku — jen pro stav, který API vyrobit neumí (data z doby před nějakou
// změnou pravidel, např. schránka vypnutá po opakovaných selháních). Každý test mění jen řádky, které sám
// založil přes API. Postgres je publikovaný jen na 127.0.0.1 (deploy/e2e/compose.yml); proti veřejnému demu se nespustí.

async function withClient<T>(run: (client: pg.Client) => Promise<T>): Promise<T> {
  if (!E2E.isLocal || !E2E.dbUrl) throw new Error(`přímý přístup do databáze je jen pro lokální e2e stack, ne pro cíl ${E2E.target}`);
  const client = new pg.Client({ connectionString: E2E.dbUrl });
  await client.connect();
  try {
    return await run(client);
  } finally {
    await client.end();
  }
}

/** Provede jeden parametrizovaný příkaz a vrátí počet dotčených řádků. */
export async function execSql(sql: string, params: unknown[] = []): Promise<number> {
  return withClient(async (client) => (await client.query(sql, params)).rowCount ?? 0);
}

/** Jeden parametrizovaný dotaz, který jen čte: vrátí řádky. */
export async function querySql<T extends Record<string, unknown>>(sql: string, params: unknown[] = []): Promise<T[]> {
  return withClient(async (client) => (await client.query<T>(sql, params)).rows);
}
