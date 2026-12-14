# Tabormat na vlastním serveru (Docker Compose)

Tato složka nasadí Tabormat na server s Dockerem: aplikaci (jeden image `ghcr.io/macek-systemart/tabormat`, který
servíruje i webové rozhraní), databázi PostgreSQL 17 a [Caddy](https://caddyserver.com), který vydá certifikát
a obsluhuje HTTPS. Instaluje `install.sh`, aktualizuje `update.sh`, oba skripty jdou pustit opakovaně.

| Soubor | K čemu je |
|---|---|
| `compose.yml` | služby `tabormat`, `postgres` a `caddy`, svazky a porty |
| `caddy/Caddyfile` | HTTPS pro doménu a předávání požadavků aplikaci |
| `env.example` | popis všech proměnných; `install.sh` z něj vytvoří `.env` |
| `install.sh` | kontrola Dockeru, `.env` s vygenerovanými klíči, start, adresa průvodce a setup token |
| `update.sh` | záloha, nová verze, kontrola zdraví, při selhání návrat na předchozí verzi |
| `restore.sh` | obnova zálohy z aplikace (ZIP) nebo z `update.sh` |
| `systemd/` | denní časovač `tabormat-prune` (retence záloh, zapíná ho `install.sh`) a volitelný časovač automatických opravných verzí |

## Požadavky

- **Server s Linuxem** a veřejnou IP adresou (VPS stačí). Image se vydává pro `linux/amd64` i `linux/arm64`.
- **Docker Engine s pluginem Docker Compose v2** (příkaz `docker compose`; samostatné `docker-compose` v1 nestačí)
  podle [návodu Dockeru](https://docs.docker.com/engine/install/). Dále `curl`, `flock` (balík util-linux) a `sha256sum`.
  Skripty jsou ověřené s Docker Engine 29.2 a Docker Compose 5.0; starší verze neověřené.
- **Doména** (např. `tabor.example.cz`), jejíž záznam A (případně AAAA) míří na server **ještě před instalací**. Záznam AAAA
  jen s IPv6 v síti kontejnerů (Docker 27 nebo novější a jádro s IPv6): install.sh zkusí vytvořit síť s IPv6 a jen když to
  jde, nastaví `TABORMAT_IPV6=true` (jinak `false`, instance pak běží jen na IPv4).
- **Porty 80 a 443 otevřené z internetu** (TCP, pro HTTP/3 i 443/UDP). Caddy potřebuje pro automatický certifikát
  doménu mířící na server, porty 80 a 443 zvenku a trvalý datový adresář, ten je ve svazku `caddy_data`
  ([dokumentace Caddy](https://caddyserver.com/docs/automatic-https)).
- **Odchozí SMTP k poštovnímu serveru organizace.** Tabormat posílá e-maily přes SMTP organizace, které se nastaví
  v průvodci prvním spuštěním (a ověří se zkušebním e-mailem). Doporučený je port **587 se STARTTLS**. Někteří
  poskytovatelé serverů odchozí SMTP blokují (ověřeno v dokumentaci poskytovatelů 11. 12. 2026):
  - **Hetzner Cloud** blokuje porty **25 a 465** na všech cloudových serverech. Odblokovat je jde žádostí („limit request“)
    v Hetzner Console nejdřív po měsíci a po zaplacení první faktury, Hetzner posuzuje každou žádost zvlášť. Port 587
    blokovaný není ([FAQ Hetzner Cloud](https://docs.hetzner.com/cloud/servers/faq/)). Pozor: **Seznam.cz** podle své
    nápovědy nabízí SMTP jen na portu 465, takže na novém serveru u Hetzneru nebude fungovat, dokud se port neodblokuje.
  - **DigitalOcean** blokuje na Dropletech porty **25, 465 i 587** a postup odblokování neuvádí
    ([DigitalOcean](https://docs.digitalocean.com/support/why-is-smtp-blocked/)). Pro Tabormat ho nedoporučujeme.
  - **Oracle Cloud** blokuje odchozí port **25** u tenancy založených po 23. 6. 2021, výjimku jde žádat přes „service limits
    request“ ([release note Oracle](https://docs.oracle.com/iaas/releasenotes/changes/f7e95770-9844-43db-916c-6ccbaf2cfe24)).
    Že porty 465 a 587 blokované nejsou: neověřeno. Jestli o výjimku smí žádat účet Always Free: neověřeno.
- **Paměť:** kontejnery mají horní meze 2 GB (aplikace), 1 GB (databáze) a 256 MB (Caddy), nastavitelné v `.env`;
  nic nerezervují. Naměřená spotřeba je níže („Kolik zabere“).

## Instalace

Instalace se dělá jako root (nebo uživatel ve skupině `docker`) do vlastní složky, doporučená je `/opt/tabormat`.
Číslo verze najdete na [stránce vydání](https://github.com/macek-systemart/tabormat/releases).

### Jedním příkazem

Stáhne `install.sh` a `SHA256SUMS` nejnovějšího vydání, skript ověří a nainstaluje nejnovější vydanou verzi:

```sh
mkdir -p /opt/tabormat && cd /opt/tabormat && curl -fsSLO https://github.com/macek-systemart/tabormat/releases/latest/download/install.sh && curl -fsSLO https://github.com/macek-systemart/tabormat/releases/latest/download/SHA256SUMS && sha256sum --check --ignore-missing SHA256SUMS && bash install.sh
```

### Stažením samotného skriptu (bezpečnější)

Skript konkrétní verze stáhnout, ověřit, prohlédnout a teprve pak spustit:

```sh
mkdir -p /opt/tabormat && cd /opt/tabormat
VERZE=x.y.z
curl -fsSLO "https://github.com/macek-systemart/tabormat/releases/download/v$VERZE/install.sh"
curl -fsSLO "https://github.com/macek-systemart/tabormat/releases/download/v$VERZE/SHA256SUMS"
sha256sum --check --ignore-missing SHA256SUMS     # install.sh: OK
less install.sh                                   # prohlédnout, co skript udělá
bash install.sh --version "$VERZE"
```

Skript se zeptá na doménu a e-mail pro certifikát (Let's Encrypt). Ostatní soubory (`compose.yml`, `caddy/Caddyfile`,
`env.example`, `update.sh`, `restore.sh`, `systemd/…`) si stáhne pro stejnou verzi a ověří je proti `SHA256SUMS` vydání.

### Z klonu repozitáře

```sh
git clone --branch "v$VERZE" https://github.com/macek-systemart/tabormat.git
cd tabormat/deploy/compose
./install.sh --version "$VERZE"                         # instalace přímo v této složce
./install.sh --version "$VERZE" --dir /opt/tabormat     # nebo zkopírovat soubory jinam a instalovat tam
```

Denní časovač retence záloh běží jako root, proto ho `install.sh` zapne jen ve složce, kterou smí měnit jen root (složka,
složky nad ní i `update.sh` patří rootovi a skupina ani ostatní do nich nezapisují). Klon v domovské složce uživatele
to nesplní: instalujte s `--dir /opt/tabormat` jako root, jinak skript časovač nezapne a vypíše řádek pro crontab
vlastníka složky.

### Bez dotazů

Všechno jde zadat volbami nebo proměnnými prostředí, bez terminálu musí být zadaná doména i e-mail:

```sh
bash install.sh --domain tabor.example.cz --email spravce@example.cz --version "$VERZE"
TABORMAT_DOMAIN=tabor.example.cz TABORMAT_ACME_EMAIL=spravce@example.cz TABORMAT_VERSION="$VERZE" bash install.sh
```

Bez `--version` se nainstaluje nejnovější vydaná verze (podle značek image v registru). `--project` mění jméno projektu
Docker Compose (výchozí `tabormat`), `--http-only` vypne HTTPS (níže), `--no-prune-timer` nezapne denní časovač
retence záloh (pak je potřeba řádek pro cron, který skript vypíše).

### Za vlastní TLS proxy (HTTP-only)

S `--http-only` (`TABORMAT_HTTP_ONLY=1`) Caddy obsluhuje jen HTTP a HTTPS nechává proxy před ním. Porty 80 a 443 drží
proxy, proto Caddy publikuje HTTP na `127.0.0.1:8080` (`TABORMAT_HTTP_BIND`, `TABORMAT_HTTP_PORT`) a nepoužívaný port
HTTPS na volném portu loopbacku (`TABORMAT_HTTPS_PORT=127.0.0.1:`); jiné porty zadáte proměnnými při instalaci. Caddy věří
`X-Forwarded-For` jen z brány sítě projektu (`TABORMAT_TRUSTED_PROXIES=gateway`): odtud Docker předává spojení na port na
loopbacku, tedy od proxy na tomto serveru. Proxy pošle požadavky na `http://127.0.0.1:8080` s hlavičkou `Host` domény
a adresou návštěvníka v `X-Forwarded-For`.

Proxy na jiném stroji potřebuje port na adrese, na kterou dosáhne, a její adresu jako jedinou důvěryhodnou, jinak by
adresu návštěvníka (limity přihlášení, audit) mohl podvrhnout kdokoli, kdo se na port dostane:

```sh
TABORMAT_HTTP_ONLY=1 TABORMAT_HTTP_BIND=10.0.0.2 TABORMAT_TRUSTED_PROXIES=10.0.0.5/32 bash install.sh
```

Port mimo loopback bez `TABORMAT_TRUSTED_PROXIES` (nebo s `gateway`, `private_ranges` či rozsahem `/0`, které bránu obsahují)
install.sh odmítne. Každý jiný rozsah, který bránu sítě projektu obsahuje (např. `172.16.0.0/12` nebo `fd00::/8`), odmítne
Caddy při startu (jeho entrypoint bránu zná) a `install.sh` pak skončí s jeho logem (`update.sh` také, když kontejnery
vytváří znovu nebo převádí `.env`; samotná výměna verze Caddy nemění); mimo HTTP-only s portem na loopbacku to platí i pro HTTPS. Skript zapíše do `.env` i hodnoty,
které čte `compose.yml` (`TABORMAT_SITE_SCHEME=http://`, `TABORMAT_HTTP_BIND`, `TABORMAT_TRUSTED_PROXIES`): Compose bere
každou neprázdnou hodnotu doslova, takže `TABORMAT_HTTP_ONLY` sám nic nezapíná. Při ruční změně režimu v `.env` vypíše
install.sh řádky, které upravit; `update.sh` starší `.env` převede sám.

### Co install.sh udělá

1. Zkontroluje Docker a plugin Compose (verze 2 a novější) a vypíše jejich verze.
2. Když `.env` neexistuje, vytvoří ho z `env.example` s právy 600: doména, e-mail, verze a vygenerované heslo databáze,
   `JWT_SECRET` a `MAIL_SECRETS_KEY` (`openssl rand`, bez openssl z `/dev/urandom`). **Existující `.env` nikdy nepřepíše.**
3. Zapne denní časovač systemd `tabormat-prune` (u jiného projektu než `tabormat` `tabormat-prune-<projekt>`; níže,
   Aktualizace), jen když složku instalace smí měnit jen root. Bez systemd, s `--no-prune-timer` nebo když jednotka toho
   jména už existuje a liší se (jiná instalace) vypíše řádek pro cron.
4. Stáhne image, spustí `docker compose up -d` a počká, až aplikace odpoví na `/health` (dotaz uvnitř kontejneru,
   nezávisle na DNS a certifikátu) a Caddy zůstane běžet. Když se změnila síť projektu (`TABORMAT_IPV6`, úprava sítě
   v `compose.yml`), vytvoří všechny kontejnery znovu (`docker compose down`, pak `up -d`; data zůstávají ve svazcích).
5. Vyzkouší `https://DOMÉNA/health`. Když ještě neodpovídá (DNS, porty, certifikát), jen varuje: Caddy certifikát vydá
   sám, jakmile doménu uvidí (`docker compose logs caddy`).
6. Vypíše adresu průvodce `https://DOMÉNA/setup` a **setup token** (ze souboru `/data/setup-token` v kontejneru, případně
   z logu nebo z `SETUP_TOKEN` v `.env`). Když je instance už nastavená, řekne to.

Pak otevřete `https://DOMÉNA/setup`, zadejte token a v průvodci založte organizaci, účet a SMTP organizace.

Instalace do složky bez `.env` odmítne projekt Compose, který už na serveru má kontejnery nebo svazky (třeba po smazání
instalační složky bez `docker compose down -v`): nové heslo databáze by k jejím datům nepasovalo. Obnovte `.env` ze zálohy,
zvolte jiné `--project`, nebo data vědomě smažte `docker compose -p tabormat down -v`.

Druhé spuštění `install.sh` nic nepřepíše: spustí, co neběží, a znovu vypíše stav nastavení. Token zjistíte i ručně:
`docker compose exec tabormat cat /data/setup-token` (po dokončení průvodce soubor zmizí).

### Kontrolní součty (SHA256SUMS)

Vydání zveřejňuje soubor `SHA256SUMS` ve formátu programu `sha256sum` (řádek `<sha256>  <cesta>`) s cestami vůči
`deploy/compose/`: `compose.yml`, `caddy/Caddyfile`, `env.example`, `install.sh`, `update.sh`, `restore.sh`,
`systemd/tabormat-update.service`, `systemd/tabormat-update.timer`, `systemd/tabormat-prune.service`,
`systemd/tabormat-prune.timer`. `install.sh` je u vydání i samostatně, aby ho šlo stáhnout a ověřit (výše); stažené
soubory s `SHA256SUMS` porovná a při neshodě nic neinstaluje. Vydání bez `SHA256SUMS` skript nainstaluje s varováním. Kontrolní součet chrání před poškozeným
nebo podvrženým souborem cestou, ne před napadením samotného repozitáře, ze kterého pochází i `SHA256SUMS`.

## Aktualizace

### Ručně

```sh
cd /opt/tabormat
./update.sh            # nejnovější verze v rámci běžící hlavní verze (x.*.*)
./update.sh patch      # jen opravná verze (x.y.*)
./update.sh latest     # nejnovější vydaná verze včetně nové hlavní verze (přečtěte si poznámky k vydání)
./update.sh 1.4.2      # přesně tato verze (i předběžná, např. 1.5.0-rc.1)
```

`update.sh`:
1. zjistí cílovou verzi (kanály berou jen vydané verze `x.y.z`, nikdy `-rc.N`); když není nic novějšího, skončí bez zálohy
   a bez restartu,
2. stáhne image nové verze (dřív, než cokoli zastaví),
3. zastaví aplikaci a zálohuje databázi (`pg_dump`, ověřený `pg_restore -l`), soubory z `/data` a `.env` do
   `backups/<čas UTC>_<verze>/`,
4. zapíše novou verzi do `.env`, spustí ji a čeká na `/health` (`TABORMAT_HEALTH_TIMEOUT`, výchozí 300 s; první start nové
   verze provádí migrace databáze),
5. **když nová verze nenaběhne**, vrátí předchozí verzi a vypíše, jestli nová verze stihla změnit databázi. Pokud ano,
   vypíše i příkazy obnovy zálohy (níže). Verzi, která selhala, si zapíše (`TABORMAT_FAILED_VERSION`) a kanály ji
   příště přeskočí; ruční `./update.sh x.y.z` ji zkusí znovu,
6. nechá posledních `TABORMAT_BACKUP_KEEP` záloh (výchozí 10) a smaže starší image aplikace (kromě běžící a předchozí verze).

Zálohy starší než 90 dní (podle času v názvu složky) `update.sh` smaže při každém spuštění, i když žádnou novou verzi
nenajde a i když jich je méně než `TABORMAT_BACKUP_KEEP`: výchozí zásady ochrany osobních údajů slibují, že kopie
databáze před aktualizací se drží nejvýše 90 dní. Denně to hlídá časovač systemd `tabormat-prune`, který zapíná
`install.sh`: spouští `./update.sh prune`, tedy jen tuto retenci (bez registru, zálohy, restartu, změny `.env` a bez
Dockeru; neplatné nastavení aktualizace ji nezastaví). U jiného projektu než `tabormat` se časovač jmenuje
`tabormat-prune-<projekt>`, takže druhá instalace na serveru má vlastní. `systemctl list-timers tabormat-prune.timer`
ukáže příští běh, `journalctl -u tabormat-prune.service` výstup. Bez systemd (nebo s `--no-prune-timer`) install.sh vypíše
řádek pro `crontab -e` uživatele root, např. `17 4 * * * /bin/bash /opt/tabormat/update.sh prune`; ve složce, kterou smí
měnit i jiný uživatel než root, časovač nezapne a řádek je pro crontab vlastníka složky. Zálohu, kterou chcete držet déle, přesuňte mimo složku `backups/`
(na šifrované úložiště).

Před aktualizací `update.sh` převede `.env` staršího vydání na hodnoty, které čte `compose.yml` (`TABORMAT_HTTP_ONLY` 0,
false a no znamenají vypnuto; chybějící `TABORMAT_IPV6` zapíše jako `true`, když Docker vytvoří síť s IPv6 stejně jako při
instalaci, jinak `false`; zapsanou hodnotu nemění), a když se změnila síť projektu, vytvoří všechny kontejnery znovu
(`docker compose down`, pak `up -d`) a počká, až běžící verze odpoví.

Na starší verzi `update.sh` nepřejde: návrat po migraci databáze znamená obnovit zálohu.

`update.sh` mění jen verzi image. Když poznámky k vydání uvádějí změnu `compose.yml` nebo `caddy/Caddyfile`, stáhněte všechny
soubory dané verze (nový `compose.yml` čte hodnoty, které zapisují až skripty téže verze) do dočasné složky, ověřte je proti
`SHA256SUMS` vydání a teprve pak je nakopírujte do instalace. Pak aktualizujte na tuto verzi (když už běží, `update.sh` jen
převede `.env`) a spusťte `install.sh`, který služby spustí s novými soubory, při změně sítě je vytvoří znovu a vypíše
stav. Po změně `Caddyfile` ještě `docker compose restart caddy`:

```sh
cd /opt/tabormat
B="https://raw.githubusercontent.com/macek-systemart/tabormat/v$VERZE/deploy/compose"
N="$(mktemp -d)"
( set -e
  for f in compose.yml caddy/Caddyfile env.example install.sh update.sh restore.sh \
           systemd/tabormat-update.service systemd/tabormat-update.timer systemd/tabormat-prune.service systemd/tabormat-prune.timer; do
    curl -fsSL --create-dirs -o "$N/$f" "$B/$f"
  done
  curl -fsSLo "$N/SHA256SUMS" "https://github.com/macek-systemart/tabormat/releases/download/v$VERZE/SHA256SUMS"
  cd "$N" && sha256sum --check --ignore-missing SHA256SUMS && rm SHA256SUMS
) && cp -R "$N"/. . && chmod 755 install.sh update.sh restore.sh && rm -rf "$N" \
  && ./update.sh "$VERZE" && ./install.sh
```

Když kontrola selže, nic se nepřepsalo; stažené soubory zůstanou v dočasné složce (`$N`).

PostgreSQL (`postgres:17`) a Caddy (`caddy:2`) aktualizuje v rámci jejich hlavní verze
`docker compose pull postgres caddy && docker compose up -d`. Přechod na novou hlavní verzi PostgreSQL se sám nedělá.

### Automaticky (opravné verze)

Časovač systemd jednou denně (kolem 3:30 s náhodným posunem do hodiny) spustí `update.sh patch`, tedy jen opravné
verze `x.y.*` běžící verze. Nové vedlejší a hlavní verze zůstávají ruční.

```sh
cd /opt/tabormat
cp systemd/tabormat-update.service systemd/tabormat-update.timer /etc/systemd/system/
# Instalace jinde než v /opt/tabormat: nahradit cestu v jednotce
# sed -i "s#/opt/tabormat#$PWD#g" /etc/systemd/system/tabormat-update.service
systemctl daemon-reload
systemctl enable --now tabormat-update.timer
systemctl list-timers tabormat-update.timer       # kdy poběží příště
journalctl -u tabormat-update.service             # výstup posledních běhů
```

Vypnutí: `systemctl disable --now tabormat-update.timer`. Retenci záloh hlídá samostatný časovač `tabormat-prune`, vypnutí
automatických aktualizací ji nevypne.

## Kde jsou data a zálohy

| Co | Kde |
|---|---|
| konfigurace, heslo databáze a klíče | `.env` v instalační složce (práva 600) |
| databáze | svazek Dockeru `<projekt>_postgres` (výchozí `tabormat_postgres`) |
| nahrané soubory (dokumenty, faktury), setup token, případně vygenerované klíče `secrets.json` | svazek `tabormat_data` (v kontejneru `/data`) |
| certifikáty a účet ACME | svazek `tabormat_caddy_data` (nemazat, jinak se certifikáty vydávají znovu) |
| zálohy z `update.sh` (posledních `TABORMAT_BACKUP_KEEP`, žádná starší než 90 dní) | `backups/<čas UTC>_<verze>/` v instalační složce |
| dump databáze, který aplikace uloží před aktualizací měnící databázi, a dump před obnovou s `--force` | `/data/backups` ve svazku `tabormat_data` |

Záloha obsahuje `tabormat.dump` (databáze, `pg_dump -Fc`), `data.tar` (obsah `/data`), `env` (kopie `.env`)
a `manifest.txt` (verze, image, poslední migrace, SHA-256 souborů). **Zálohy i `.env` obsahují osobní údaje dětí
a klíče**: složka `backups/` je jen pro vlastníka a kopie mimo server patří na šifrované úložiště. Bez
`MAIL_SECRETS_KEY` z `.env` (nebo `secrets.json`) nejdou přečíst uložená hesla k poště.

Zálohu s databází, nahranými soubory a klíči instance stáhne vlastník organizace v aplikaci na stránce Zálohy (ZIP;
stažení vypne `Backups__DownloadEnabled=false` v `.env`). Záloha bez aktualizace z příkazové řádky (stejné příkazy jako
`update.sh`, aplikace může běžet):

```sh
cd /opt/tabormat
docker compose exec -T postgres pg_dump -U tabormat -Fc tabormat > "tabormat-$(date -u +%Y%m%dT%H%M%SZ).dump"
docker compose run --rm --no-deps -T --entrypoint tar tabormat -C /data --exclude=./backups -cf - . > "data-$(date -u +%Y%m%dT%H%M%SZ).tar"
```

### Obnova zálohy

Obnovu dělá `restore.sh` v instalační složce, a to ze ZIPu staženého v aplikaci i ze zálohy `update.sh`:

```sh
cd /opt/tabormat
./restore.sh /cesta/k/zaloze.zip                   # ZIP z aplikace do čerstvé instalace
./restore.sh backups/20261211T120000Z_1.4.1 --force   # záloha update.sh přes instanci, která už má data
```

Skript zastaví aplikaci, obnoví databázi i soubory příkazem `restore` v image a aplikaci znovu spustí. Zálohu novější
verze, jiný `MAIL_SECRETS_KEY` v `.env`, než nese záloha, a bez `--force` instanci s účty nebo soubory odmítne a nic
nezmění (kód 2). S `--force` nejdřív uloží současnou databázi do `/data/backups/pre-restore-*.dump`. `.env` nepřepisuje.
Účty smazané po pořízení zálohy (výmaz rodiče na žádost, smazání účtu) se obnovou vrátí i s e-mailem, heslem a koncepty;
obnova na to upozorní a výmaz je potřeba zopakovat.

Totéž bez skriptu, jen pro zálohu `update.sh` (`ZALOHA` = jméno složky v `backups/`; tyto příkazy vypíše `update.sh`, když
aktualizace selže po změně databáze). Běžící verze aplikace musí být stejná jako verze v názvu zálohy, nebo novější (ta
databázi při startu sama zmigruje):

```sh
cd /opt/tabormat
ZALOHA=20261211T120000Z_1.4.1
docker compose stop tabormat
docker compose exec -T postgres dropdb -U tabormat --force tabormat
docker compose exec -T postgres createdb -U tabormat tabormat
docker compose exec -T postgres pg_restore -U tabormat -d tabormat < "backups/$ZALOHA/tabormat.dump"
docker compose run --rm --no-deps -T --entrypoint bash tabormat -c 'find /data -mindepth 1 -maxdepth 1 ! -name backups -exec rm -rf {} + && tar -C /data -xf -' < "backups/$ZALOHA/data.tar"
docker compose up -d
```

Při návratu na starší verzi aplikace nejdřív v `.env` nastavte `TABORMAT_VERSION` na verzi ze jména zálohy, pak obnovte.
Na novém serveru nejdřív zkopírujte `env` ze zálohy jako `.env` (stejné klíče), spusťte `install.sh` a pak obnovte.

## Kolik zabere

Naměřeno zkušebním během (`tools/test-install.sh`, linux/amd64) na instanci bez dat a bez návštěvníků: nejvyšší hodnota
od posledního startu kontejneru (aplikace po restartu nad hotovou databází, PostgreSQL od instalace včetně migrací
a obnovy zálohy):

| Kontejner | Paměť |
|---|---|
| aplikace | 132 MiB |
| PostgreSQL | 114 MiB |
| Caddy | 16 MiB |

Spotřeba aplikace při prvním startu (migrace) a při provozu (přihlášení uživatelé, generování PDF, větší databáze):
neověřeno, bude vyšší. Místo na disku
zabere image aplikace asi 400 MB, k tomu `postgres:17`, `caddy:2`, data a zálohy (každá záloha = dump databáze + obsah
`/data`).

## Odinstalace

```sh
cd /opt/tabormat
systemctl disable --now tabormat-update.timer tabormat-prune.timer 2>/dev/null   # jiný projekt: tabormat-prune-<projekt>.timer
rm -f /etc/systemd/system/tabormat-update.* /etc/systemd/system/tabormat-prune.* && systemctl daemon-reload
docker compose down            # zastaví a smaže kontejnery; data zůstanou ve svazcích
docker compose down -v         # smaže i svazky: databázi, nahrané soubory a certifikáty (nevratné)
docker image rm $(docker image ls ghcr.io/macek-systemart/tabormat -q)
cd / && rm -rf /opt/tabormat   # .env a zálohy (nevratné; zálohy si předtím zkopírujte)
```

## Řešení potíží

- **Certifikát se nevydá:** `docker compose logs caddy`. Nejčastěji DNS ještě nemíří na server, nebo porty 80 a 443
  blokuje firewall serveru či poskytovatele.
- **Aplikace nenaběhne:** `docker compose ps` a `docker compose logs tabormat`. Neplatná hodnota v `.env` zastaví start
  aplikace, důvod je v logu.
- **Caddy nenaběhne** (`install.sh` nebo `update.sh` skončí „Caddy nenaběhl“): `docker compose logs caddy`. Nejčastěji
  `TABORMAT_TRUSTED_PROXIES` obsahuje bránu sítě projektu (výše, Za vlastní TLS proxy), nebo port drží jiný proces.
- **Průvodce neodešle zkušební e-mail:** odchozí SMTP blokuje poskytovatel serveru (výše) nebo poštovní server; zkuste
  port 587 se STARTTLS.
- **Změna `.env`:** `./install.sh` nebo `docker compose up -d` (kontejnery se znovu vytvoří; `docker compose restart` nové
  hodnoty nenačte).
- **Změna sítě projektu** (`TABORMAT_IPV6`, úprava sítě v `compose.yml`): holé `docker compose up -d` síť založí znovu
  a kontejner, který přitom nevytváří, do ní vrátí bez jména služby (aplikace pak nenajde databázi). Spusťte `./install.sh`,
  nebo `docker compose down && docker compose up -d` (data zůstávají ve svazcích); `update.sh` a `restore.sh` to poznají
  a udělají samy.

## Pro vývojáře: test instalace

`bash tools/test-install.sh --image tabormat:local` nad lokálně postaveným image (`docker build -t tabormat:local .`)
vyzkouší `install.sh` stažením přes `file://` s `SHA256SUMS`, průvodce s tokenem, druhé spuštění, časovač `tabormat-prune`
(ve složce testu, ne v systemd stroje), HTTP-only za proxy (port jen na loopbacku, podvržené `X-Forwarded-For` z jiného
stroje se nebere, rozsah s bránou Caddy odmítne, výchozí porty vedle obsazených 80 a 443), změnu `TABORMAT_IPV6` opravenou `update.sh` i `install.sh`, aktualizace přes dočasný registr
(předběžná verze, kanál `patch`, rozbitý image s návratem), retenci záloh a obnovu. Běží jako samostatný projekt Docker
Compose jen na HTTP na náhodných portech loopbacku a po sobě všechno uklidí.

`bash tools/test-upgrade.sh --from <předchozí verze> --to tabormat:local` vyzkouší aktualizaci s daty: nainstaluje `--from`,
projde průvodce přes API (zkušební SMTP server se STARTTLS), založí akci a odeslanou přihlášku, aktualizuje `update.sh`
na `--to` a ověří, že data přežila, nová migrace se aplikovala a dump aplikace před migrací i záloha `update.sh` jdou
obnovit do prázdné databáze. `--to` musí přinést novou migraci (bez ní pomůže zkušební image podle `--help`).
