#!/usr/bin/env node
// Přesměruje adresy e2e stacku na služby v síti Dockeru a pak spustí příkaz (D-136): běží uvnitř kontejneru s Playwrightem
// (deploy/e2e/compose.yml, služba playwright), ve vlastním síťovém prostoru jmen, odděleném od hostu.
//
// Aplikace i testy mluví s `localhost:15081` (aplikace: frontend i API, jeden origin), `localhost:15082` (veřejné demo), `localhost:18025` (Mailpit), `127.0.0.1:15432`
// (Postgres) a dalšími (viz MAP). Origin `http://localhost:15081` je pevný (CORS, odkazy v e-mailech, loopback návrat OAuth), a
// proto se nemění adresy, ale na stejných portech uvnitř kontejneru poslouchá tenhle skript a spojení předá službě stacku.
//
//   node tools/e2e-forward.mjs <příkaz> [argumenty…]    # spustí příkaz, skončí s jeho kódem
//
// Proč kontejner: Docker na hostu při každém Testcontainers testu vytváří a ruší síťová rozhraní a Chromium na hostu to hlásí
// jako net::ERR_NETWORK_CHANGED a přeruší rozběhnuté požadavky (stahování .wasm). V kontejneru se síť nikdy nemění.
import { spawn } from 'node:child_process';
import net from 'node:net';

/** [port na localhostu kontejneru, služba stacku, port služby] — musí odpovídat portům v deploy/e2e/compose.yml a tests/e2e/support/env.ts. */
const MAP = [
  [15081, 'tabormat', 8080],
  [15082, 'tabormat-demo', 8080],
  [18025, 'mailpit', 8025],
  [15432, 'postgres', 5432],
  [18081, 'greenmail', 8080],
  [13025, 'greenmail', 3025],
  [18090, 'fake-google', 8080],
];

function forward(port, host, targetPort, bindAddress) {
  return new Promise((resolve, reject) => {
    const server = net.createServer((client) => {
      const upstream = net.connect(targetPort, host);
      client.pipe(upstream);
      upstream.pipe(client);
      const close = () => {
        client.destroy();
        upstream.destroy();
      };
      client.on('error', close);
      upstream.on('error', close);
      client.on('close', close);
      upstream.on('close', close);
    });
    server.once('error', reject);
    server.listen(port, bindAddress, () => resolve(server));
  });
}

const command = process.argv.slice(2);
if (command.length === 0) {
  console.error('usage: node tools/e2e-forward.mjs <command> [args…]');
  process.exit(2);
}

for (const [port, host, targetPort] of MAP) {
  // `localhost` se v Chromiu i Node převádí na 127.0.0.1 i ::1; IPv6 loopback v kontejneru nemusí existovat, pak stačí IPv4.
  await forward(port, host, targetPort, '127.0.0.1');
  await forward(port, host, targetPort, '::1').catch(() => undefined);
}

const child = spawn(command[0], command.slice(1), { stdio: 'inherit' });
for (const signal of ['SIGINT', 'SIGTERM']) process.on(signal, () => child.kill(signal));
child.on('exit', (code, signal) => process.exit(code ?? (signal ? 1 : 0)));
