// Statický server pro tools/ux-preview.sh: servíruje publikovaný frontend (Blazor WASM) a požadavky /api a /health
// přeposílá na aplikaci běžícího e2e stacku. Frontend volá API na vlastním originu (adresa stránky), takže stejný origin = žádný CORS.
//   node tools/ux-preview-server.mjs <wwwroot> <port> [apiBase]
import { createServer, request } from 'node:http';
import { readFile, stat } from 'node:fs/promises';
import { extname, join, normalize } from 'node:path';

const [root, portArg, apiBase = 'http://localhost:15081'] = process.argv.slice(2);
if (!root || !portArg) {
  console.error('usage: node tools/ux-preview-server.mjs <wwwroot> <port> [apiBase]');
  process.exit(2);
}
const port = Number(portArg);
const api = new URL(apiBase);
const types = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css',
  '.json': 'application/json', '.wasm': 'application/wasm', '.dll': 'application/octet-stream',
  '.dat': 'application/octet-stream', '.pdb': 'application/octet-stream', '.blat': 'application/octet-stream',
  '.webcil': 'application/octet-stream', '.png': 'image/png', '.svg': 'image/svg+xml', '.ico': 'image/x-icon',
  '.woff2': 'font/woff2', '.woff': 'font/woff', '.ttf': 'font/ttf', '.txt': 'text/plain; charset=utf-8',
};

createServer(async (req, res) => {
  const path = decodeURIComponent(new URL(req.url, 'http://x').pathname);
  if (path.startsWith('/api/') || path === '/health') {
    const upstream = request(
      { hostname: api.hostname, port: api.port, path: req.url, method: req.method, headers: { ...req.headers, host: api.host } },
      (up) => { res.writeHead(up.statusCode, up.headers); up.pipe(res); },
    );
    upstream.on('error', () => { res.writeHead(502); res.end('e2e API nedostupné'); });
    req.pipe(upstream);
    return;
  }
  let file = normalize(join(root, path));
  if (!file.startsWith(normalize(root))) { res.writeHead(400); res.end(); return; }
  try {
    if ((await stat(file)).isDirectory()) file = join(file, 'index.html');
  } catch {
    // SPA routa (např. /organizer/camps) → index.html; chybějící soubor s příponou → 404.
    if (extname(path)) { res.writeHead(404); res.end(); return; }
    file = join(root, 'index.html');
  }
  try {
    const body = await readFile(file);
    res.writeHead(200, { 'content-type': types[extname(file)] ?? 'application/octet-stream', 'cache-control': 'no-store' });
    res.end(body);
  } catch {
    res.writeHead(404); res.end();
  }
}).listen(port, '127.0.0.1', () => console.log(`ux-preview: http://localhost:${port} (aplikace stacku ${apiBase})`));

// The server ends with the script that started it or any shell above it (tools/ux-preview.sh passes their pids,
// comma-separated): a killed script or wrapper shell must not leave the port taken. node's own parent is not enough on
// Windows, where Git Bash runs a background node under a forked stub that outlives the killed script, and stopping an
// agent's task kills only the outermost `bash -c "… && bash tools/ux-preview.sh"`, not the script below it.
const watched = (process.env.UX_PREVIEW_WATCH_PID ?? '').split(',').map(Number).filter((pid) => pid > 1);
if (watched.length > 0) {
  setInterval(() => {
    for (const pid of watched) {
      try {
        process.kill(pid, 0);
      } catch {
        process.exit(0);
      }
    }
  }, 2000).unref();
}
