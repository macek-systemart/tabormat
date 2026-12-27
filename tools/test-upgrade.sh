#!/usr/bin/env bash
# Test of an update with data (deploy/compose of this tree) between two local images, without building Tabormat:
#   1. install.sh installs --from as 1.0.0-rc.1, the first-run wizard is completed through its API (the code comes from the test SMTP
#      server), the owner signs in, uploads a logo, saves the privacy policy, creates an event and opens it, and a parent registers and submits an
#      application (fictional data with the prefix e2e-, no birth number);
#   2. update.sh moves the installation to --to (1.0.0-rc.2 in a throw-away registry): the data survived and the owner and the parent
#      still sign in, the logo of the organization in /data/uploads is the same, --to applied at least one new migration (compared
#      as sets of migration ids), the application dumped the database before it
#      (/data/backups/pre-migration-*.dump) and update.sh made its own backup (backups/<time>_1.0.0-rc.1/);
#   3. both dumps restore into an empty PostgreSQL 17 and hold the data, and none of the new migrations;
#   4. restore.sh brings the backup of update.sh back over 1.0.0-rc.2 (--force): the database and the logo in /data/uploads
#      (data.tar) return, rc2 migrates again.
#
#   bash tools/test-upgrade.sh --from IMAGE --to IMAGE
#
# --from is the version an operator runs (before a release the previous release, e.g. ghcr.io/macek-systemart/tabormat:1.0.0), --to the
# candidate (docker build -t tabormat:local .). --to must bring a migration --from does not have. Without one, build a probe image in a
# copy of the tree (nothing of it goes to the repository): a nullable property on an entity, e.g. `public string? UpgradeProbe { get; set; }`
# in src/Tabormat.Domain/Entities/Camp.cs, then `dotnet restore src/Tabormat.Api/Tabormat.Api.csproj`, `SkipTailwind=true dotnet ef
# migrations add UpgradeProbe -p src/Tabormat.Infrastructure -s src/Tabormat.Api -o Migrations` (a fresh copy has no node_modules for
# the Tailwind step of the build; the image builds the CSS itself) and `docker build -t tabormat:probe .`.
#
# The wizard tests the SMTP server under the production rules (a public address, port 587, STARTTLS with a trusted certificate). The
# test runs Mailpit with a certificate of a CA of its own on a Docker network whose subnet is outside the private ranges (11.73.N.0/24,
# routed only locally while the test runs), connects the application to that network and adds SSL_CERT_FILE (the CAs of the image and
# the test CA, in /data) to .env. Like tools/test-install.sh: its own Compose project, plain HTTP (TABORMAT_HTTP_ONLY=1) on random
# loopback ports.
#
# Needs docker with the compose plugin, curl, node, openssl, setsid and access to Docker Hub (registry:2, postgres:17, caddy:2,
# axllent/mailpit). Removes everything it made: containers, volumes, networks, the images it tagged or pulled (images that were here
# before stay, the tested ones too) and its temporary folder. Exit 0 = every check passed.
set -euo pipefail
export LC_ALL=C

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd -P)"
SRC="$ROOT/deploy/compose"
FROM=""
TO=""
usage() { echo "použití: bash tools/test-upgrade.sh --from IMAGE --to IMAGE" >&2; exit 2; }
while (( $# > 0 )); do
  case "$1" in
    --from|--to) [ $# -ge 2 ] || { echo "$1 vyžaduje hodnotu" >&2; exit 2; }; if [ "$1" = --from ]; then FROM="$2"; else TO="$2"; fi; shift 2 ;;
    -h|--help) sed -n '2,31p' "${BASH_SOURCE[0]}"; exit 0 ;;
    *) echo "neznámý argument '$1'" >&2; usage ;;
  esac
done
[ -n "$FROM" ] && [ -n "$TO" ] || usage
# The shell of the caller must not reach Compose or the box scripts: a variable of the environment beats .env in Compose, and an exported
# COMPOSE_PROJECT_NAME would aim `docker compose` in the installation at another project. The test passes what it needs itself.
unset COMPOSE_FILE COMPOSE_PROFILES COMPOSE_PROJECT_NAME COMPOSE_ENV_FILES
while IFS= read -r key; do unset "$key"; done < <(sed -n 's/^#\{0,1\} \{0,1\}\([A-Za-z_][A-Za-z0-9_]*\)=.*/\1/p' "$SRC/env.example")

RUN="$(od -An -tx1 -N4 /dev/urandom | tr -d ' \n')"
PROJECT="tabormat-up-$RUN"
REGISTRY_NAME="tabormat-up-registry-$RUN"
MAIL_NAME="tabormat-up-mail-$RUN"
MAIL_NET="tabormat-up-mail-$RUN"
RESTORE_NAME="tabormat-up-restore-$RUN"
DOMAIN="tabormat-up.test"
SMTP_NAME="smtp.mailtest.example"
# The same Mailpit as deploy/e2e/compose.yml.
MAILPIT_IMAGE="axllent/mailpit:v1.31.6"
HELPERS=(registry:2 postgres:17 caddy:2 "$MAILPIT_IMAGE")
PASSWORD="E2e-Upgrade-Heslo-123!"
WORK=""
REPO=""
PASSED=0
FAILURES=0
PREEXISTING="" # " ref ref … " once the preflight has looked; empty until then, so an early exit removes no helper image

say() { printf '%s\n' "$*"; }
ok() { printf 'OK     %s\n' "$*"; PASSED=$((PASSED + 1)); }
bad() { printf 'CHYBA  %s\n' "$*"; FAILURES=$((FAILURES + 1)); }
check() { local what="$1"; shift; if "$@"; then ok "$what"; else bad "$what"; fi; }
fatal() { printf 'CHYBA  %s (test končí)\n' "$*" >&2; exit 1; }
step() { printf '\n== %s (%ss)\n' "$*" "$SECONDS"; }

# --- cleanup ----------------------------------------------------------------------------------------------------------
remove_project() {
  local p="$1" ids=()
  mapfile -t ids < <(docker ps -aq --filter "label=com.docker.compose.project=$p")
  if (( ${#ids[@]} > 0 )); then docker rm -fv "${ids[@]}" >/dev/null 2>&1 || true; fi
  mapfile -t ids < <(docker volume ls -q --filter "label=com.docker.compose.project=$p")
  if (( ${#ids[@]} > 0 )); then docker volume rm "${ids[@]}" >/dev/null 2>&1 || true; fi
  mapfile -t ids < <(docker network ls -q --filter "label=com.docker.compose.project=$p")
  if (( ${#ids[@]} > 0 )); then docker network rm "${ids[@]}" >/dev/null 2>&1 || true; fi
}

cleanup() {
  local rc=$? ref left
  trap - EXIT
  say ""
  say "== Úklid"
  remove_project "$PROJECT"
  docker rm -fv "$REGISTRY_NAME" "$MAIL_NAME" "$RESTORE_NAME" >/dev/null 2>&1 || true
  docker network rm "$MAIL_NET" >/dev/null 2>&1 || true
  if [ -n "$REPO" ]; then
    while IFS= read -r ref; do
      docker rmi "$ref" >/dev/null 2>&1 || true
    done < <(docker image ls "$REPO" --format '{{.Repository}}:{{.Tag}}' 2>/dev/null || true)
  fi
  if [ -n "$PREEXISTING" ]; then
    for ref in "${HELPERS[@]}"; do
      case "$PREEXISTING" in *" $ref "*) ;; *) docker rmi "$ref" >/dev/null 2>&1 || true ;; esac
    done
  fi
  case "$WORK" in
    "${TMPDIR:-/tmp}"/tabormat-up.*) rm -rf -- "$WORK" ;;
  esac
  left="$(docker ps -aq --filter "label=com.docker.compose.project=$PROJECT")$(docker volume ls -q --filter "label=com.docker.compose.project=$PROJECT")"
  left+="$(docker ps -aq --filter "name=tabormat-up-.*-$RUN")$(docker network ls -q --filter "name=$MAIL_NET")"
  if [ -n "$REPO" ]; then left+="$(docker image ls -q "$REPO")"; fi
  if [ -n "$left" ]; then printf 'CHYBA  po testu zůstaly objekty Dockeru (%s)\n' "$(printf '%s' "$left" | tr '\n' ' ')" >&2; rc=1; fi
  say "Úklid hotový."
  exit "$rc"
}
trap cleanup EXIT

# --- helpers ----------------------------------------------------------------------------------------------------------
INST=""
# tdc: docker compose over the tested installation, as an operator would run it there.
tdc() { docker compose -p "$PROJECT" --project-directory "$INST" -f "$INST/compose.yml" "$@"; }

env_value() { sed -n "s/^$1=//p" "$INST/.env" | tail -n 1; }

caddy_addr() { tdc port caddy 80 | head -n 1; }

http_status() { curl -sS -o /dev/null -w '%{http_code}' --max-time 20 -H "Host: $DOMAIN" "http://$(caddy_addr)$1"; }

psql_val() { tdc exec -T postgres psql -U tabormat -d tabormat -Atqc "$1" < /dev/null; }

# restored_val <database> <sql>: a query over a dump restored into the throw-away PostgreSQL.
restored_val() { docker exec "$RESTORE_NAME" psql -U tabormat -d "$1" -Atqc "$2" < /dev/null; }

container_image() { docker inspect -f '{{.Image}}' "$(tdc ps -q tabormat | head -n 1)"; }

wait_health() {
  local i
  for (( i = 0; i < 100; i++ )); do
    if [ "$(http_status /health 2>/dev/null)" = 200 ]; then return 0; fi
    sleep 3
  done
  return 1
}

publish() {
  docker push -q "$REPO:$1" >/dev/null
  # The installation has to pull it from the registry like a released version.
  docker rmi "$REPO:$1" >/dev/null
}

has() { grep -qF -- "$2" "$1"; }

# --- preflight --------------------------------------------------------------------------------------------------------
step "Příprava"
for tool in docker curl node openssl setsid sha256sum; do command -v "$tool" >/dev/null 2>&1 || fatal "chybí program $tool"; done
docker compose version >/dev/null 2>&1 || fatal "chybí plugin docker compose"
ID_FROM="$(docker image inspect -f '{{.Id}}' "$FROM" 2>/dev/null)" || fatal "image $FROM neexistuje"
ID_TO="$(docker image inspect -f '{{.Id}}' "$TO" 2>/dev/null)" || fatal "image $TO neexistuje"
# publish() removes its tag after the push: an image without another tag (a bare id) would go with it.
for ref in "$FROM" "$TO"; do
  [ "$(docker image inspect -f '{{len .RepoTags}}' "$ref")" -gt 0 ] || fatal "image $ref nemá značku (holé ID by test po sobě smazal): docker tag $ref <jméno>:<značka>"
done
[ "$ID_FROM" != "$ID_TO" ] || fatal "--from a --to jsou tentýž image"
for f in compose.yml caddy/Caddyfile env.example install.sh update.sh restore.sh; do [ -f "$SRC/$f" ] || fatal "ve stromu chybí deploy/compose/$f"; done
PREEXISTING=" "
for ref in "${HELPERS[@]}"; do
  if docker image inspect "$ref" >/dev/null 2>&1; then PREEXISTING+="$ref "; fi
done
WORK="$(mktemp -d "${TMPDIR:-/tmp}/tabormat-up.XXXXXX")"
chmod 700 "$WORK"
say "Z $FROM do $TO, projekt $PROJECT, složka $WORK"

docker run -d --name "$REGISTRY_NAME" -p 127.0.0.1::5000 registry:2 >/dev/null
REGISTRY="$(docker port "$REGISTRY_NAME" 5000/tcp | head -n 1)"
REPO="$REGISTRY/tabormat-up-$RUN"
for (( i = 0; i < 30; i++ )); do
  if curl -fsS -o /dev/null "http://$REGISTRY/v2/"; then break; fi
  sleep 1
done
docker tag "$ID_FROM" "$REPO:1.0.0-rc.1"
docker tag "$ID_TO" "$REPO:1.0.0-rc.2"
for tag in 1.0.0-rc.1 1.0.0-rc.2; do publish "$tag"; done
say "Registr $REGISTRY: 1.0.0-rc.1 = $FROM, 1.0.0-rc.2 = $TO"

# The test SMTP server: a CA of the test, a certificate for SMTP_NAME, Mailpit with STARTTLS on 587 on a network with a public-looking subnet.
openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj "/CN=Tabormat upgrade test CA" -keyout "$WORK/ca.key" -out "$WORK/ca.crt" 2>/dev/null
openssl req -newkey rsa:2048 -nodes -subj "/CN=$SMTP_NAME" -keyout "$WORK/smtp.key" -out "$WORK/smtp.csr" 2>/dev/null
printf 'subjectAltName=DNS:%s\nextendedKeyUsage=serverAuth\n' "$SMTP_NAME" > "$WORK/smtp.ext"
openssl x509 -req -in "$WORK/smtp.csr" -CA "$WORK/ca.crt" -CAkey "$WORK/ca.key" -CAcreateserial -days 2 -extfile "$WORK/smtp.ext" \
  -out "$WORK/smtp.crt" 2>/dev/null
mkdir "$WORK/certs"
cp "$WORK/smtp.crt" "$WORK/smtp.key" "$WORK/certs/"
chmod 755 "$WORK/certs"; chmod 644 "$WORK/certs/"*
MAIL_SUBNET=""
for (( i = 0; i < 5; i++ )); do
  subnet="11.73.$(( $(od -An -tu1 -N1 /dev/urandom | tr -d ' ') % 250 + 1 )).0/24"
  if docker network create --subnet "$subnet" "$MAIL_NET" >/dev/null 2>&1; then MAIL_SUBNET="$subnet"; break; fi
done
[ -n "$MAIL_SUBNET" ] || fatal "síť pro testovací SMTP server nejde vytvořit"
docker run -d --name "$MAIL_NAME" --network "$MAIL_NET" --network-alias "$SMTP_NAME" -p 127.0.0.1::8025 -v "$WORK/certs:/certs:ro" \
  -e MP_SMTP_BIND_ADDR=0.0.0.0:587 -e MP_SMTP_TLS_CERT=/certs/smtp.crt -e MP_SMTP_TLS_KEY=/certs/smtp.key \
  -e MP_SMTP_REQUIRE_STARTTLS=true -e MP_SMTP_AUTH_ACCEPT_ANY=true "$MAILPIT_IMAGE" >/dev/null
MAILPIT="http://$(docker port "$MAIL_NAME" 8025/tcp | head -n 1)"
say "Testovací SMTP server $SMTP_NAME:587 (STARTTLS) v síti $MAIL_SUBNET, Mailpit $MAILPIT"

# --- 1. install and data ----------------------------------------------------------------------------------------------
step "Instalace 1.0.0-rc.1 (install.sh)"
INST="$WORK/tabormat"
# TABORMAT_NO_PRUNE_TIMER: the daily timer of the retention never goes to the systemd of this machine (tools/test-install.sh tests it).
( cd "$SRC" && env TABORMAT_DOMAIN="$DOMAIN" TABORMAT_ACME_EMAIL=it@example.com TABORMAT_VERSION=1.0.0-rc.1 TABORMAT_HTTP_ONLY=1 \
    TABORMAT_NO_PRUNE_TIMER=1 TABORMAT_IMAGE="$REPO" TABORMAT_HTTP_PORT=127.0.0.1: TABORMAT_HTTPS_PORT=127.0.0.1: TABORMAT_PROJECT="$PROJECT" TABORMAT_DIR="$INST" \
    setsid -w bash "$SRC/install.sh" > "$WORK/install.log" 2>&1 < /dev/null ) || { cat "$WORK/install.log" >&2; fatal "install.sh selhal"; }
TOKEN="$(sed -n 's/^  Setup token: //p' "$WORK/install.log" | tail -n 1)"
check "install.sh vypsal setup token" test "${#TOKEN}" -ge 16
check "kontejner aplikace běží z --from" test "$(container_image)" = "$ID_FROM"
check "/health přes Caddy vrací 200" test "$(http_status /health)" = 200

step "Důvěra v testovací SMTP server (SSL_CERT_FILE v .env) a síť k němu"
{ tdc exec -T tabormat cat /etc/ssl/certs/ca-certificates.crt < /dev/null; cat "$WORK/ca.crt"; } > "$WORK/ca-bundle.pem"
tdc exec -T tabormat sh -c 'cat > /data/it-ca-bundle.pem' < "$WORK/ca-bundle.pem"
printf 'SSL_CERT_FILE=/data/it-ca-bundle.pem\n' >> "$INST/.env"
tdc up -d > "$WORK/recreate.log" 2>&1 < /dev/null || { cat "$WORK/recreate.log" >&2; fatal "docker compose up -d selhal"; }
wait_health || fatal "aplikace po úpravě .env nenaběhla"
docker network connect "$MAIL_NET" "$(tdc ps -q tabormat | head -n 1)"
check "aplikace vidí SMTP server na adrese z $MAIL_SUBNET" bash -c '[[ "$(docker compose --project-directory "$1" -f "$1/compose.yml" exec -T tabormat getent hosts "$2" < /dev/null)" == 11.73.* ]]' _ "$INST" "$SMTP_NAME"

step "Data přes API: průvodce prvním spuštěním, zásady, akce, rodič a odeslaná přihláška"
cat > "$WORK/seed.mjs" <<'JS'
// Fictional data through the API of the installation (the e2e- prefix, no birth number, no health data). Prints KEY=VALUE lines.
import http from 'node:http';

const { BASE, DOMAIN, MAILPIT, TOKEN, PASSWORD, RUN, SMTP_NAME } = process.env;
const base = new URL(BASE);

function call(method, path, { body, raw, token, expect } = {}) {
  return new Promise((resolve, reject) => {
    const data = raw ? raw.data : body === undefined ? undefined : Buffer.from(JSON.stringify(body));
    const headers = { Host: DOMAIN, Accept: 'application/json' };
    if (data) Object.assign(headers, { 'Content-Type': raw ? raw.type : 'application/json', 'Content-Length': data.length });
    if (token) headers.Authorization = `Bearer ${token}`;
    const req = http.request({ host: base.hostname, port: base.port, path, method, headers, timeout: 60_000 }, (res) => {
      let text = '';
      res.setEncoding('utf8');
      res.on('data', (chunk) => (text += chunk));
      res.on('end', () => {
        const okStatus = expect ? res.statusCode === expect : res.statusCode >= 200 && res.statusCode < 300;
        if (!okStatus) return reject(new Error(`${method} ${path} -> HTTP ${res.statusCode} ${text.slice(0, 400)}`));
        resolve(text ? JSON.parse(text) : null);
      });
    });
    req.on('timeout', () => req.destroy(new Error(`${method} ${path}: timeout`)));
    req.on('error', reject);
    if (data) req.write(data);
    req.end();
  });
}

async function mail(to, subjectPart) {
  for (let i = 0; i < 60; i++) {
    const res = await fetch(`${MAILPIT}/api/v1/search?query=${encodeURIComponent(`to:"${to}"`)}&limit=50`);
    const found = (await res.json()).messages.filter((m) => m.Subject.includes(subjectPart));
    if (found.length > 0) return (await fetch(`${MAILPIT}/api/v1/message/${found[0].ID}`)).json();
    await new Promise((r) => setTimeout(r, 1000));
  }
  throw new Error(`no e-mail '${subjectPart}' for ${to}`);
}

const out = (key, value) => console.log(`${key}=${value}`);
const ownerEmail = `e2e-upgrade-owner-${RUN}@example.com`;
const organizationName = `e2e-Upgrade ${RUN}`;

await call('POST', '/api/setup/smtp-test', {
  body: {
    setupToken: TOKEN, organizationName, ico: '12345678', street: 'Táborská 1', city: 'Praha', postalCode: '110 00',
    ownerEmail, password: PASSWORD, smtpHost: SMTP_NAME, smtpPort: 587, smtpSecurity: 'StartTls',
    smtpUsername: `e2e-upgrade-${RUN}`, smtpPassword: `e2e-upgrade-smtp-${RUN}`, fromEmail: `e2e-upgrade-${RUN}@example.com`, fromName: organizationName,
  },
});
const setupMail = await mail(ownerEmail, 'Ověřovací kód');
const setupCode = /(\d{6})\s*$/.exec(setupMail.Subject)?.[1];
if (!setupCode) throw new Error('no code in the subject of the setup e-mail');
await call('POST', '/api/setup/complete', { body: { setupToken: TOKEN, ownerEmail, code: setupCode } });
const owner = await call('POST', '/api/auth/login', { body: { email: ownerEmail, password: PASSWORD } });
out('OWNER_EMAIL', ownerEmail);
out('ORGANIZER_ID', owner.organizerId);

// A file in /data/uploads: the logo of the organization (a 1×1 PNG; the application stores its own re-encoded copy).
const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==', 'base64');
const boundary = `tabormat-upgrade-${RUN}`;
const multipart = Buffer.concat([
  Buffer.from(`--${boundary}\r\nContent-Disposition: form-data; name="file"; filename="logo.png"\r\nContent-Type: image/png\r\n\r\n`),
  png,
  Buffer.from(`\r\n--${boundary}--\r\n`),
]);
await call('POST', `/api/organizers/${owner.organizerId}/logo`, { token: owner.token, raw: { type: `multipart/form-data; boundary=${boundary}`, data: multipart } });

// Obviously invented legal texts: Tabormat ships no wording. An image from before the consent texts has no such endpoint (404) and opens without them.
const placeholder = (what) => `Ukázkový text ${what} (test aktualizace) – není právní vzor.`;
await call('PUT', `/api/organizers/${owner.organizerId}/privacy-policy`, {
  token: owner.token,
  body: { content: `${placeholder('zásad ochrany osobních údajů')} Skutečná organizace sem vloží vlastní zásady ochrany osobních údajů.` },
});
await call('PUT', `/api/organizers/${owner.organizerId}/consent-texts`, {
  token: owner.token,
  body: {
    dataProcessingText: placeholder('souhlasu se zpracováním osobních údajů'),
    privacyPolicyConsentText: placeholder('potvrzení zásad'),
    selfDepartureText: placeholder('souhlasu se samostatným odjezdem'),
  },
}).catch((error) => { if (!/ -> HTTP 404 /.test(error.message)) throw error; });

const day = (n) => { const d = new Date(); d.setUTCHours(8, 0, 0, 0); d.setUTCDate(d.getUTCDate() + n); return d.toISOString(); };
const campName = `e2e-Upgrade tábor ${RUN}`;
const camp = await call('POST', '/api/camps', {
  token: owner.token,
  expect: 201,
  body: {
    name: campName, eventType: 'Camp', startDate: day(60), endDate: day(67), capacity: 30, price: 4500, currency: 'CZK',
    description: 'Akce testu aktualizace.', location: 'Sázava', minAge: 6, maxAge: 15, requireBirthNumber: false, showCapacity: true,
    termsEnabled: false,
  },
});
await call('PATCH', `/api/camps/${camp.campId}/registration`, { token: owner.token, body: { isOpen: true } });
out('CAMP_ID', camp.campId);
out('CAMP_NAME', campName);

const parentEmail = `e2e-upgrade-parent-${RUN}@example.com`;
await call('POST', '/api/auth/register', { body: { email: parentEmail, password: PASSWORD, role: 'Parent' }, expect: 202 });
const verifyMail = await mail(parentEmail, 'ověřte svůj e-mail');
const verifyCode = /code=(\d{6})/.exec(verifyMail.Text ?? '')?.[1] ?? /code=(\d{6})/.exec(verifyMail.HTML ?? '')?.[1];
if (!verifyCode) throw new Error('no code in the verification e-mail');
const parent = await call('POST', '/api/auth/verify-email', { body: { email: parentEmail, code: verifyCode, password: PASSWORD } });
out('PARENT_EMAIL', parentEmail);

const application = await call('POST', `/api/camps/${camp.campId}/applications`, { token: parent.token, expect: 201 });
const insurers = await call('GET', '/api/health-insurance-companies', { token: parent.token });
const childLastName = `Upgradová${RUN.replace(/[0-9]/g, '').slice(0, 4) || 'x'}`;
await call('PUT', `/api/applications/${application.applicationId}/child`, {
  token: parent.token,
  body: { firstName: 'Eliška', lastName: childLastName, dateOfBirth: '2015-06-15T00:00:00.000Z', gender: 'Female', nationality: 'CZ', healthInsuranceCompanyId: insurers[0].id },
});
await call('PUT', `/api/applications/${application.applicationId}/guardians`, {
  token: parent.token,
  body: { primaryGuardian: { firstName: 'Jana', lastName: 'Upgradová', relationship: 'Mother', email: parentEmail, phone: '777123456', address: 'Testovací 1, Praha' } },
});
const privacy = await call('GET', `/api/camps/${camp.campId}/privacy-policy`);
await call('PUT', `/api/applications/${application.applicationId}/consents`, {
  token: parent.token,
  body: {
    dataProcessingConsent: true, campTermsConsent: false, organizerPrivacyPolicyConsent: true, organizerPrivacyPolicyVersion: privacy.organizerPrivacyPolicyVersion,
    consentFingerprint: privacy.consentFingerprint,
    // The versions of the consent texts the parent saw; an older image sends none and ignores these.
    dataProcessingVersion: privacy.dataProcessingVersion ?? 0, privacyPolicyConsentTextVersion: privacy.privacyPolicyConsentTextVersion ?? 0,
  },
});
await call('POST', `/api/applications/${application.applicationId}/submit`, { token: parent.token });
out('APPLICATION_ID', application.applicationId);
out('CHILD_LAST_NAME', childLastName);
JS
SEED="$WORK/seed.env"
BASE="http://$(caddy_addr)" DOMAIN="$DOMAIN" MAILPIT="$MAILPIT" TOKEN="$TOKEN" PASSWORD="$PASSWORD" RUN="$RUN" SMTP_NAME="$SMTP_NAME" \
  node "$WORK/seed.mjs" > "$SEED" 2> "$WORK/seed.log" || { cat "$WORK/seed.log" >&2; fatal "založení dat přes API selhalo"; }
seed() { sed -n "s/^$1=//p" "$SEED" | tail -n 1; }
OWNER_EMAIL="$(seed OWNER_EMAIL)"; ORGANIZER_ID="$(seed ORGANIZER_ID)"; CAMP_ID="$(seed CAMP_ID)"; CAMP_NAME="$(seed CAMP_NAME)"
PARENT_EMAIL="$(seed PARENT_EMAIL)"; APPLICATION_ID="$(seed APPLICATION_ID)"; CHILD_LAST_NAME="$(seed CHILD_LAST_NAME)"
check "průvodce dokončen přes API (setup je uzavřený)" bash -c '[[ "$(curl -sS --max-time 20 -H "Host: $1" "$2/api/setup/status")" == *"\"available\":false"* ]]' _ "$DOMAIN" "http://$(caddy_addr)"
check "pořadatel z průvodce je v databázi" test "$(psql_val "SELECT count(*) FROM \"Organizers\" o JOIN \"Users\" u ON u.\"Id\" = o.\"UserId\" WHERE o.\"Id\" = '$ORGANIZER_ID' AND u.\"Email\" = '$OWNER_EMAIL'")" = 1
check "akce je v databázi" test "$(psql_val "SELECT \"Name\" FROM \"Camps\" WHERE \"Id\" = '$CAMP_ID'")" = "$CAMP_NAME"
check "přihláška je odeslaná" test "$(psql_val "SELECT count(*) FROM \"Applications\" WHERE \"Id\" = '$APPLICATION_ID' AND \"CampId\" = '$CAMP_ID' AND \"SubmittedAt\" IS NOT NULL")" = 1
LOGO_PATH="$(psql_val "SELECT \"LogoPath\" FROM \"Organizers\" WHERE \"Id\" = '$ORGANIZER_ID'")"
check "logo pořadatele je v /data/uploads ($LOGO_PATH)" bash -c 'docker compose -p "$1" --project-directory "$2" -f "$2/compose.yml" exec -T tabormat test -s "/data/uploads/$3" < /dev/null' _ "$PROJECT" "$INST" "$LOGO_PATH"
logo_status() { curl -sS -o "$1" -w '%{http_code}' --max-time 20 -H "Host: $DOMAIN" "http://$(caddy_addr)/api/organizers/$ORGANIZER_ID/logo"; }
check "API vrací logo" test "$(logo_status "$WORK/logo-before.png")" = 200 -a -s "$WORK/logo-before.png"
# The e-mails of the submission leave before the update, so nothing waits for the network of the old container.
for (( i = 0; i < 60; i++ )); do
  if [ "$(psql_val 'SELECT count(*) FROM "EmailOutboxMessages" WHERE "DeadAt" IS NULL')" = 0 ]; then break; fi
  sleep 2
done
check "fronta e-mailů je prázdná (vše odešlo přes testovací SMTP)" test "$(psql_val 'SELECT count(*) FROM "EmailOutboxMessages"')" = 0
MIG_BEFORE="$(psql_val 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1')"
COUNT_BEFORE="$(psql_val 'SELECT count(*) FROM "__EFMigrationsHistory"')"
psql_val 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY 1' > "$WORK/migrations-before.txt"
check "rc1 má aplikované migrace ($COUNT_BEFORE, poslední $MIG_BEFORE)" test -n "$MIG_BEFORE"

# --- 2. update --------------------------------------------------------------------------------------------------------
step "update.sh 1.0.0-rc.2 (--from -> --to)"
( cd "$INST" && bash "$INST/update.sh" 1.0.0-rc.2 > "$WORK/update.log" 2>&1 < /dev/null ) || { cat "$WORK/update.log" >&2; bad "update.sh 1.0.0-rc.2 selhal"; }
check "update.sh ohlásil úspěch" has "$WORK/update.log" "AKTUALIZACE OK: Tabormat 1.0.0-rc.2 běží"
check ".env: TABORMAT_VERSION=1.0.0-rc.2" test "$(env_value TABORMAT_VERSION)" = 1.0.0-rc.2
check "kontejner aplikace běží z --to" test "$(container_image)" = "$ID_TO"
check "/health přes Caddy po aktualizaci vrací 200" test "$(http_status /health)" = 200

# New migrations = the set after minus the set before (a merged migration may carry an older timestamp than the last one of --from).
psql_val 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY 1' > "$WORK/migrations-after.txt"
mapfile -t NEW_MIGS < <(comm -13 "$WORK/migrations-before.txt" "$WORK/migrations-after.txt")
check "--to aplikoval novou migraci (${NEW_MIGS[*]:-žádná})" test "${#NEW_MIGS[@]}" -ge 1
check "starší migrace zůstaly ($COUNT_BEFORE)" test -z "$(comm -23 "$WORK/migrations-before.txt" "$WORK/migrations-after.txt")"

check "pořadatel přežil aktualizaci" test "$(psql_val "SELECT count(*) FROM \"Organizers\" WHERE \"Id\" = '$ORGANIZER_ID'")" = 1
check "akce přežila aktualizaci" test "$(psql_val "SELECT \"Name\" FROM \"Camps\" WHERE \"Id\" = '$CAMP_ID'")" = "$CAMP_NAME"
check "odeslaná přihláška přežila aktualizaci" test "$(psql_val "SELECT count(*) FROM \"Applications\" WHERE \"Id\" = '$APPLICATION_ID' AND \"SubmittedAt\" IS NOT NULL")" = 1
login_status() {
  curl -sS -o "$WORK/login.json" -w '%{http_code}' --max-time 20 -H "Host: $DOMAIN" -H 'Content-Type: application/json' \
    --data "$(printf '{"email":"%s","password":"%s"}' "$1" "$PASSWORD")" "http://$(caddy_addr)/api/auth/login"
}
check "pořadatel se po aktualizaci přihlásí" test "$(login_status "$OWNER_EMAIL")" = 200
OWNER_TOKEN="$(node -e 'process.stdout.write(JSON.parse(require("fs").readFileSync(process.argv[1], "utf8")).token)' "$WORK/login.json")"
check "API po aktualizaci vrací akci pořadateli" bash -c '[[ "$(curl -sS --max-time 20 -H "Host: $1" -H "Authorization: Bearer $2" "$3/api/camps/$4")" == *"$5"* ]]' \
  _ "$DOMAIN" "$OWNER_TOKEN" "http://$(caddy_addr)" "$CAMP_ID" "$CAMP_NAME"
check "rodič se po aktualizaci přihlásí" test "$(login_status "$PARENT_EMAIL")" = 200
LOGO_AFTER="$(logo_status "$WORK/logo-after.png")"
check "logo přežilo aktualizaci (API vrací tytéž bajty)" bash -c '[ "$1" = 200 ] && cmp -s "$2" "$3"' _ "$LOGO_AFTER" "$WORK/logo-after.png" "$WORK/logo-before.png"

step "Zálohy: dump aplikace před migrací a záloha update.sh"
mapfile -t DUMPS < <(tdc exec -T tabormat sh -c 'ls /data/backups' < /dev/null | grep '^pre-migration-.*\.dump$' || true)
check "aplikace vytvořila jeden dump před migrací (${DUMPS[*]:-žádný})" test "${#DUMPS[@]}" = 1
DUMP="${DUMPS[0]:-}"
check "jméno dumpu nese poslední migraci před aktualizací" bash -c '[[ "$1" == pre-migration-*-"$2".dump ]]' _ "$DUMP" "$MIG_BEFORE"
if [ -n "$DUMP" ]; then tdc exec -T tabormat cat "/data/backups/$DUMP" < /dev/null > "$WORK/pre-migration.dump"; fi
check "dump aplikace není prázdný" test -s "$WORK/pre-migration.dump"
check "log aplikace hlásí dump před migrací" bash -c 'docker compose --project-directory "$1" -f "$1/compose.yml" logs --no-color tabormat 2>&1 | grep -q "Database dumped before the migrations"' _ "$INST"
BACKUP=""
for d in "$INST"/backups/*_1.0.0-rc.1/; do if [ -d "$d" ]; then d="${d%/}"; BACKUP="${d##*/}"; fi; done
check "update.sh zálohoval rc1 (backups/${BACKUP:-?})" test -n "$BACKUP"
for f in tabormat.dump data.tar env manifest.txt; do check "záloha update.sh obsahuje $f" test -s "$INST/backups/$BACKUP/$f"; done
check "manifest zálohy nese migraci před aktualizací" grep -qx "ef_migration=$MIG_BEFORE" "$INST/backups/$BACKUP/manifest.txt"
check "data.tar zálohy obsahuje logo (./uploads/$LOGO_PATH)" bash -c 'tar -tf "$1" | grep -qx "./uploads/$2"' _ "$INST/backups/$BACKUP/data.tar" "$LOGO_PATH"

# --- 3. restore of the dumps ------------------------------------------------------------------------------------------
step "Obnova obou dumpů do prázdného PostgreSQL 17"
docker run -d --name "$RESTORE_NAME" -e POSTGRES_USER=tabormat -e POSTGRES_PASSWORD=restore-test -e POSTGRES_DB=postgres postgres:17 >/dev/null
for (( i = 0; i < 60; i++ )); do
  if docker exec "$RESTORE_NAME" pg_isready -h 127.0.0.1 -U tabormat >/dev/null 2>&1; then break; fi
  sleep 1
done
restore_into() {
  docker exec "$RESTORE_NAME" createdb -U tabormat "$1" < /dev/null \
    && docker exec -i "$RESTORE_NAME" pg_restore -U tabormat -d "$1" --exit-on-error < "$2"
}
check_restored() {
  local db="$1" what="$2" m
  check "$what: akce" test "$(restored_val "$db" "SELECT \"Name\" FROM \"Camps\" WHERE \"Id\" = '$CAMP_ID'")" = "$CAMP_NAME"
  check "$what: odeslaná přihláška" test "$(restored_val "$db" "SELECT count(*) FROM \"Applications\" WHERE \"Id\" = '$APPLICATION_ID' AND \"SubmittedAt\" IS NOT NULL")" = 1
  check "$what: dítě z přihlášky" test "$(restored_val "$db" "SELECT count(*) FROM \"ChildInfos\" WHERE \"ApplicationId\" = '$APPLICATION_ID' AND \"LastName\" = '$CHILD_LAST_NAME'")" = 1
  check "$what: rodič a pořadatel" test "$(restored_val "$db" "SELECT count(*) FROM \"Users\" WHERE \"Email\" IN ('$OWNER_EMAIL', '$PARENT_EMAIL')")" = 2
  check "$what: poslední migrace je ta před aktualizací" test "$(restored_val "$db" 'SELECT max("MigrationId") FROM "__EFMigrationsHistory"')" = "$MIG_BEFORE"
  for m in "${NEW_MIGS[@]}"; do
    check "$what: bez nové migrace $m" test "$(restored_val "$db" "SELECT count(*) FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = '$m'")" = 0
  done
}
if restore_into app_dump "$WORK/pre-migration.dump" > "$WORK/restore-app.log" 2>&1; then
  ok "pg_restore dumpu aplikace ($DUMP) do prázdné databáze"
  check_restored app_dump "dump aplikace"
else
  cat "$WORK/restore-app.log" >&2; bad "pg_restore dumpu aplikace"
fi
if restore_into update_backup "$INST/backups/$BACKUP/tabormat.dump" > "$WORK/restore-backup.log" 2>&1; then
  ok "pg_restore zálohy update.sh do prázdné databáze"
  check_restored update_backup "záloha update.sh"
else
  cat "$WORK/restore-backup.log" >&2; bad "pg_restore zálohy update.sh"
fi

# --- 4. restore.sh over the backup of update.sh ---------------------------------------------------------------------
step "Obnova zálohy update.sh (rc1) skriptem restore.sh --force nad 1.0.0-rc.2"
psql_val "UPDATE \"Camps\" SET \"Name\" = 'e2e-po-zaloze' WHERE \"Id\" = '$CAMP_ID'" > /dev/null
tdc exec -T tabormat rm -f "/data/uploads/$LOGO_PATH" < /dev/null
check "logo před obnovou smazané" test "$(logo_status "$WORK/logo-gone.png")" != 200
( cd "$INST" && TABORMAT_HEALTH_TIMEOUT=300 bash "$INST/restore.sh" "$BACKUP" --force > "$WORK/restore-sh.log" 2>&1 < /dev/null ) \
  || { cat "$WORK/restore-sh.log" >&2; bad "restore.sh $BACKUP --force selhal"; }
check "restore.sh ohlásil obnovu" has "$WORK/restore-sh.log" "OBNOVA OK"
check "/health po obnově vrací 200" test "$(http_status /health)" = 200
check "akce je ve stavu zálohy" test "$(psql_val "SELECT \"Name\" FROM \"Camps\" WHERE \"Id\" = '$CAMP_ID'")" = "$CAMP_NAME"
check "odeslaná přihláška je ve stavu zálohy" test "$(psql_val "SELECT count(*) FROM \"Applications\" WHERE \"Id\" = '$APPLICATION_ID' AND \"SubmittedAt\" IS NOT NULL")" = 1
LOGO_RESTORED="$(logo_status "$WORK/logo-restored.png")"
check "logo je zpět z data.tar (tytéž bajty)" bash -c '[ "$1" = 200 ] && cmp -s "$2" "$3"' _ "$LOGO_RESTORED" "$WORK/logo-restored.png" "$WORK/logo-before.png"
for m in "${NEW_MIGS[@]}"; do
  check "rc2 po obnově zase aplikoval $m" test "$(psql_val "SELECT count(*) FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = '$m'")" = 1
done
check "pořadatel se po obnově přihlásí" test "$(login_status "$OWNER_EMAIL")" = 200

say ""
say "Výsledek: $PASSED v pořádku, $FAILURES chyb ($SECONDS s)."
(( FAILURES == 0 ))
