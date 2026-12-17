// Copies the public description of the REST API (src/Tabormat.Api/contract/Tabormat.Api_rest.json, only the operations a key may call) to
// public/rest-api/openapi.json before every build (npm prebuild/predev), so the web serves the description of the version it documents.
// The copy is ignored by Git.
import { copyFileSync, mkdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const source = fileURLToPath(new URL('../../src/Tabormat.Api/contract/Tabormat.Api_rest.json', import.meta.url));
const folder = fileURLToPath(new URL('../public/rest-api/', import.meta.url));

mkdirSync(folder, { recursive: true });
copyFileSync(source, `${folder}openapi.json`);
