---
name: tabormat-install
description: Instalace Tabormatu (svobodná aplikace pro pořadatele dětských táborů) na vlastní server přes Docker Compose, na Railway nebo na Render, s kontrolami před instalací (DNS, porty, Docker, odchozí SMTP) i po ní (zdraví, certifikát, setup token). Použij, když uživatel chce Tabormat nainstalovat, nasadit nebo zprovoznit („install/deploy Tabormat“).
---

# Instalace Tabormatu

Tabormat je jeden image Dockeru `ghcr.io/macek-systemart/tabormat` (linux/amd64 a linux/arm64, port 8080, kontrola zdraví
`/health`) s databází PostgreSQL 17 a trvalou složkou `/data`. Po instalaci se v prohlížeči projde průvodce `/setup`,
který založí organizaci, účet vlastníka a ověří poštu. Dokumentace: https://tabormat.cz/instalace/ (pro modely
https://tabormat.cz/llms-full.txt).

## Pravidla

- S uživatelem mluv česky, pokud nezačne jinak.
- **Před každým krokem, který mění server, se zeptej:** instalace balíčků, změna firewallu, spuštění `install.sh`,
  zapnutí časovače. Čtecí kontroly pouštěj bez ptaní.
- **Nic nemaž.** Žádné `docker compose down -v`, `docker volume rm`, `dropdb`, mazání `/opt/tabormat` ani `.env`
  bez výslovného pokynu uživatele pro ten konkrétní příkaz.
- **Hesla a klíče nevypisuj.** Hodnoty `POSTGRES_PASSWORD`, `JWT_SECRET` a `MAIL_SECRETS_KEY` z `.env` nečti do
  konverzace a nikam je nekopíruj; `.env` nikdy necommituj. Výjimkou je setup token: uživatel ho potřebuje do průvodce,
  proto mu ho ukaž, ale neukládej ho do souborů ani do poznámek. Po dokončení průvodce už neplatí.
- Neodhaduj fakta o poskytovatelích. Když něco nevíš (blokované porty, ceny), odkaž na
  https://tabormat.cz/instalace/limity-hostingu/ nebo to ověř přímo na serveru.

## 1. Vyber cíl

Zeptej se, kde má Tabormat běžet, a shrň rozdíly:

| Cíl | Kdy | Pozor |
|---|---|---|
| Vlastní server (VPS) s Dockerem | nejlevnější provoz, plná kontrola | doména s DNS na server, porty 80 a 443, poskytovatel nesmí blokovat odchozí SMTP |
| Railway | bez správy serveru | jen plán Pro (nižší plány mají SMTP vypnuté) |
| Render | bez správy serveru | jen placené plány (Free usíná, nemá disk a blokuje porty 465 a 587), zhruba 15,50 USD měsíčně |

Zjisti také, přes jakou poštu bude organizace posílat (SMTP server a port). Microsoft 365 a Outlook.com nefungují
(přihlášení heslem), Gmail jen s heslem aplikace, Seznam podle své nápovědy nabízí SMTP jen na portu 465. Podrobně: https://tabormat.cz/dokumentace/posta/

## 2. Vlastní server: kontroly před instalací

Na serveru (jako root nebo uživatel ve skupině `docker`):

```sh
uname -sm                                    # Linux x86_64 nebo aarch64
docker version --format '{{.Server.Version}}' # Docker Engine
docker compose version                       # plugin Compose v2 (samostatné docker-compose v1 nestačí)
command -v curl flock sha256sum              # všechny tři musí existovat
free -m; df -h /                             # paměť a místo (image asi 400 MB, k tomu databáze a zálohy)
ss -ltn '( sport = :80 or sport = :443 )'    # porty 80 a 443 nesmí držet jiný webový server
```

- **Docker chybí:** nabídni instalaci podle https://docs.docker.com/engine/install/ a před spuštěním se zeptej.
- **DNS:** doména musí mířit na server ještě před instalací (Caddy jinak nezíská certifikát). Porovnej
  `getent ahostsv4 DOMÉNA` s veřejnou IP serveru; když ji neznáš jistě, zeptej se uživatele.
- **Firewall:** zvenku musí být otevřené 80/tcp, 443/tcp a 443/udp. Zkontroluj `ufw status` nebo `nft list ruleset`,
  pokud existují, a připomeň firewall u poskytovatele serveru (ten ze serveru nevidíš).
- **Odchozí SMTP:** vyzkoušej spojení na server a port pošty organizace, např.
  `timeout 5 bash -c '</dev/tcp/smtp.seznam.cz/465' && echo otevřeno || echo zavřeno`. Zavřený port znamená blokaci
  u poskytovatele (Hetzner Cloud blokuje 25 a 465, DigitalOcean i 587). Doporuč port 587 se STARTTLS nebo jiný hosting.

Když něco nesplňuje požadavky, řekni co a jak to opravit, a pokračuj až po souhlasu.

## 3. Vlastní server: instalace

Bezpečná cesta „stáhnout, prohlédnout, spustit“ s ověřením kontrolních součtů vydání:

```sh
VERZE=$(curl -fsSL https://api.github.com/repos/macek-systemart/tabormat/releases/latest | sed -n 's/.*"tag_name": *"v\([^"]*\)".*/\1/p')
echo "$VERZE"                                # např. 1.0.0; prázdné = zatím žádné vydání, zastav se
mkdir -p /opt/tabormat && cd /opt/tabormat
curl -fsSLO "https://raw.githubusercontent.com/macek-systemart/tabormat/v$VERZE/deploy/compose/install.sh"
curl -fsSLO "https://github.com/macek-systemart/tabormat/releases/download/v$VERZE/SHA256SUMS"
sha256sum --check --ignore-missing SHA256SUMS  # musí vypsat: install.sh: OK
```

Přečti `install.sh` a uživateli krátce shrň, co udělá (vytvoří `.env` s vygenerovanými klíči, stáhne a spustí
kontejnery `tabormat`, `postgres` a `caddy`, vypíše adresu průvodce a token). Po souhlasu spusť bez dotazů, protože
nemáš terminál pro interaktivní vstup:

```sh
bash install.sh --domain DOMÉNA --email E-MAIL_PRO_CERTIFIKÁT --version "$VERZE"
```

Skript jde pustit opakovaně: existující `.env` nikdy nepřepíše. Když už instalace existuje, nic nepřeinstalovávej
a jen proveď kontroly z kroku 4.

## 4. Vlastní server: kontroly po instalaci

```sh
cd /opt/tabormat
docker compose ps                            # tabormat, postgres a caddy běží (postgres healthy)
curl -fsS https://DOMÉNA/health              # odpověď znamená aplikaci, DNS i certifikát v pořádku
docker compose logs --tail 50 caddy          # když /health přes HTTPS neodpovídá: DNS, porty, certifikát
docker compose logs --tail 100 tabormat      # když aplikace nenaběhne: neplatná hodnota v .env je popsaná v logu
docker compose exec -T tabormat cat /data/setup-token   # token pro průvodce (po dokončení průvodce soubor zmizí)
```

`install.sh` token vypíše sám. Soubor `/data/setup-token` vzniká jen tehdy, když je `SETUP_TOKEN` v `.env` prázdný;
vyplnil-li ho uživatel, platí ta hodnota (`grep '^SETUP_TOKEN=' .env`). Poslední možnost je log:
`docker compose logs tabormat | grep 'setup token'`. Když token nenajdeš nikde a `/setup` oznamuje, že je Tabormat
nastavený, instance už nastavená je: nic nepřeinstalovávej.

Pak uživateli řekni:

1. Otevři `https://DOMÉNA/setup`, zadej setup token a projdi průvodce (organizace, účet vlastníka, SMTP s ověřovacím
   kódem, volitelně schránka a značka).
2. Volitelně zapni automatické opravné verze (zeptej se před provedením):
   ```sh
   cp systemd/tabormat-update.service systemd/tabormat-update.timer /etc/systemd/system/
   systemctl daemon-reload && systemctl enable --now tabormat-update.timer
   ```
3. Zálohy: `update.sh` zálohuje před každou aktualizací do `backups/`, aplikace má stránku Zálohy. Kopie mimo server
   patří na šifrované úložiště, protože obsahují údaje dětí a klíče. Návod: https://tabormat.cz/dokumentace/zalohy/

## 5. Railway

Ze serveru nic neinstaluješ, uživatele provedeš dashboardem.

1. Ověř, že má plán **Pro**. Na Free, Trial a Hobby je SMTP vypnuté a průvodce neověří poštu.
2. Nasazení: tlačítko „Nasadit na Railway“ na https://tabormat.cz/instalace/railway/ (je tam, jen když je šablona
   zveřejněná), jinak ruční postup v
   https://github.com/macek-systemart/tabormat/blob/main/deploy/railway/README.md (služba z image, PostgreSQL
   `ghcr.io/railwayapp-templates/postgres-ssl:17`, svazek `/data`, proměnné podle tabulky v návodu).
3. Po nasazení zkontroluj `curl -fsS https://VEŘEJNÁ_ADRESA/health`. Token je v proměnné `Setup__Token` služby
   `Tabormat` (Variables), průvodce na `https://VEŘEJNÁ_ADRESA/setup`.
4. Připomeň: zapnout Backups u databáze, uložit `MailSecrets__Key` mimo Railway, Auto Updates „minor + patch“.
   U vlastní domény nastavit `Frontend__BaseUrl` a `PublicUrls__Api` na `https://doména`.

## 6. Render

1. Ověř, že počítá s placenými plány (služba `0.5c-512mb`, disk, databáze `0.1c-256mb`, zhruba 15,50 USD měsíčně).
2. Nasazení z Blueprintu: https://render.com/deploy?repo=https://github.com/macek-systemart/tabormat (soubor `render.yaml`
   v kořeni repozitáře).
3. Po nasazení zkontroluj `curl -fsS https://JMÉNO.onrender.com/health`. Token je v proměnné `Setup__Token` služby
   `tabormat` (Environment), průvodce na `/setup`.
4. Připomeň: klíč k heslům pošty je v `/data/secrets.json` na disku služby a patří do záloh; novou verzi nasazuje
   „Manual Deploy“ nebo deploy hook (https://tabormat.cz/dokumentace/aktualizace/#render). U vlastní domény nastavit
   `Frontend__BaseUrl` a `PublicUrls__Api`.

## Hotovo, když

- `/health` přes HTTPS odpovídá,
- uživatel má setup token a adresu průvodce,
- ví, kde jsou zálohy a jak aktualizovat,
- na serveru nezůstalo nic, co jsi spustil a co nepatří k instalaci (dočasné soubory, testovací kontejnery).
