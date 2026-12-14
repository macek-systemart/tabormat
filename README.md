# Tabormat

Tabormat je webová aplikace pro pořadatele dětských táborů, soustředění a dalších akcí pro děti. Pořadatel v ní vypíše
akci, rodiče podají online přihlášku a pořadatel přihlášky schvaluje, vystavuje rodičům faktury a komunikuje s nimi
e-mailem. Tabormat je zdarma a s otevřeným kódem (MIT). Každá organizace si ho provozuje sama na svém serveru nebo
hostingu, takže data dětí a rodičů zůstávají u ní.

- **Pro koho:** spolky, oddíly, střediska volného času, malé firmy a jednotlivci, kteří pořádají tábory, příměstské
  tábory, soustředění a jednodenní akce. Jedna instalace patří jedné organizaci; rodiče se do ní registrují sami.
- **Jazyk:** aplikace i dokumentace jsou česky, částky v Kč, čas v českém časovém pásmu.
- **Vyzkoušet:** ukázková instance [demo.tabormat.cz](https://demo.tabormat.cz) se smyšlenými daty.
- **Dokumentace:** [tabormat.cz](https://tabormat.cz).

## Co umí

- **Akce:** tábory, soustředění a jiné akce s termíny (i jednodenní), kapacitou, cenou (i zdarma), fotkou a podmínkami;
  plánované otevření a zavření registrace, odkaz na přihlášku a plakát v PDF.
- **Přihlášky:** průvodce pro rodiče (dítě, zákonní zástupci, vlastní otázky osmi typů, souhlasy, dokumenty, doprava),
  „Moje přihlášky“ s přehledem, co ještě chybí, doplnění na žádost pořadatele, změny po odeslání do uzávěrky
  a žádost o opravu údajů dítěte; pořadatel přihlášky schvaluje, zamítá, filtruje, exportuje (CSV, Excel, PDF)
  a vidí historii změn.
- **Čekací listina:** zaplněná akce přijme náhradníky a pořadatel nabídne uvolněné místo s lhůtou k přijetí.
- **Dokumenty:** požadované dokumenty s platností (např. posudek o zdravotní způsobilosti), kontrola pořadatelem,
  znovupoužití z dřívější přihlášky, urgence chybějících dokumentů a nástupní kontrola originálů.
- **Doprava a předání:** možnosti dopravy tam a zpět, osoby k vyzvednutí, souhlas se samostatným odjezdem, žádost
  o dřívější vyzvednutí a přehled „Kdo jak přijede“ v PDF.
- **Faktury a platby:** faktury rodičům jménem organizace s číslováním, variabilním symbolem, DPH u plátce a QR platbou,
  nahrání vlastních PDF faktur, platby po částech, vrácení, storno a upomínky. Peníze jdou převodem přímo pořadateli,
  aplikace platby jen eviduje.
- **E-maily:** odesílání přes SMTP server organizace (fronta s opakováním, nic se neztratí), e-mailové šablony každé
  akce, hromadné e-maily s náhledem, rychlé odpovědi a podpis. Odpovědi rodičů Tabormat stahuje z vlastní schránky
  organizace (IMAP nebo POP3 s heslem; Microsoft 365 a Google Workspace přes OAuth zatím ne) a přiřadí je
  k přihláškám.
- **Ochrana osobních údajů:** zásady zpracování osobních údajů a texty souhlasů, které organizace vloží sama (Tabormat
  žádné právní znění nedodává), souhlasy uložené s verzí a zněním textu, smazání účtu rodiče a automatické mazání
  starých dat.
- **AI asistent (MCP):** pořadatel i rodič si můžou připojit svou AI aplikaci (např. Claude nebo ChatGPT) přes
  OAuth 2.1. AI čte a se svolením zapisuje; rodná čísla, zdravotní údaje a dokumenty dětí nikdy nedostane a změny,
  které nesmí udělat sama, nechá jako návrh ke schválení člověkem. Pořadatel AI asistenta vypne pro celou instanci
  nebo jen jednotlivé nástroje.
- **Značka organizace:** název, zkratka, logo a hlavní barva organizace v záhlaví a menu, v titulcích stránek, v názvu
  aplikace na ploše telefonu a v e-mailech rodičům; z barvy se odvodí odstíny pro světlý i tmavý vzhled. Ikona
  v prohlížeči a na ploše telefonu zůstává ikonou Tabormatu.
- **Zálohy:** pořadatel stáhne celou instanci (databáze, soubory, klíče) jako ZIP po zadání hesla; před každou
  aktualizací databáze se databáze sama zálohuje. Obnova příkazem image nebo skriptem `restore.sh`.
- **Verze a aktualizace:** patička „Tabormat {verze} · MIT · Podpořit projekt“ (odkaz na podporu jde vypnout) a stránka
  O aplikaci s verzí a licencí. Server dvakrát denně zjistí, jestli vyšla nová verze (bez telemetrie, jde vypnout),
  a pořadateli ukáže upozornění s návodem k aktualizaci podle platformy; rozpoznání Railway a Render na těchto
  platformách zatím ověřené není.
- **Demo režim:** ukázková instance se smyšlenými daty, která jde příkazem image `demo-reset` kdykoli založit znovu (veřejné demo to dělá každou noc); e-maily neodcházejí, ale
  zachytí se na stránce „Odeslaná pošta (ukázka)“, a účty ani nastavení pošty nejdou měnit.
- **Provoz:** jeden image pro `linux/amd64` i `linux/arm64` a PostgreSQL 17, průvodce prvním spuštěním `/setup`,
  klíče vygenerované při prvním startu, světlý i tmavý vzhled.

Co přijde po 1.0, popisuje [plán vývoje](docs/ROADMAP.md). Podrobný stav funkcí je v [docs/FEATURES.md](docs/FEATURES.md).

## Instalace

Tabormat potřebuje kontejner z image `ghcr.io/macek-systemart/tabormat`, databázi PostgreSQL 17, trvalé úložiště pro
složku `/data` a odchozí SMTP k poštovnímu serveru organizace. Limity hostingů a poskytovatelů pošty shrnuje
[docs/HOSTING.md](docs/HOSTING.md).

### Vlastní server (VPS) s Dockerem

Potřebujete server s Linuxem, Docker Engine s pluginem Docker Compose v2, doménu, jejíž záznam A míří na server, a
porty 80 a 443 otevřené z internetu. Certifikát HTTPS vydá Caddy sám. Celý postup, aktualizace, zálohy a obnova jsou
v [deploy/compose/README.md](deploy/compose/README.md).

Jedním příkazem (jako root; stáhne instalační skript a kontrolní součty nejnovějšího vydání, skript ověří a nainstaluje
nejnovější vydanou verzi):

```sh
mkdir -p /opt/tabormat && cd /opt/tabormat && curl -fsSLO https://github.com/macek-systemart/tabormat/releases/latest/download/install.sh && curl -fsSLO https://github.com/macek-systemart/tabormat/releases/latest/download/SHA256SUMS && sha256sum --check --ignore-missing SHA256SUMS && bash install.sh
```

Bezpečnější varianta: stáhnout skript konkrétní verze, ověřit ho kontrolním součtem vydání, prohlédnout a teprve pak
spustit (číslo verze najdete na [stránce vydání](https://github.com/macek-systemart/tabormat/releases)):

```sh
mkdir -p /opt/tabormat && cd /opt/tabormat
VERZE=x.y.z
curl -fsSLO "https://github.com/macek-systemart/tabormat/releases/download/v$VERZE/install.sh"
curl -fsSLO "https://github.com/macek-systemart/tabormat/releases/download/v$VERZE/SHA256SUMS"
sha256sum --check --ignore-missing SHA256SUMS     # install.sh: OK
less install.sh                                   # prohlédnout, co skript udělá
bash install.sh --version "$VERZE"
```

Skript se zeptá na doménu a e-mail pro certifikát, vytvoří `.env` s vygenerovanými klíči, spustí aplikaci, databázi
a Caddy a vypíše adresu průvodce `https://vaše-doména/setup` se setup tokenem. Ostatní soubory si stáhne pro stejnou
verzi a ověří je proti `SHA256SUMS` vydání.

### Render a Railway

<!-- deploy:start -->
<!-- Vygenerováno nástrojem tools/gen-support.mjs z web/src/data/support.json, ručně neupravovat. -->
[![Deploy to Render](https://render.com/images/deploy-to-render-button.svg)](https://render.com/deploy?repo=https://github.com/macek-systemart/tabormat)
<!-- deploy:end -->

Na Renderu blueprint [render.yaml](render.yaml) založí službu z hotového image, databázi Render Postgres a disk pro `/data`.
Potřebuje placené plány: plán Free nemá disk, bez provozu usne a blokuje odchozí porty 465 a 587. Podle ceníku
Renderu (ověřeno 11. 12. 2026) vyjde nejmenší použitelná sestava zhruba na 15,50 USD měsíčně.

Šablonu pro Railway doplníme, až bude zveřejněná; tlačítko „Deploy on Railway“ přibude nad tlačítko Renderu. Do té doby jde Tabormat
na Railway nasadit ručně podle [deploy/railway/README.md](deploy/railway/README.md). Railway má odchozí SMTP jen od
plánu Pro (20 USD měsíčně podle ceníku ověřeného 11. 12. 2026), na nižších plánech Tabormat e-maily neodešle.

### Po instalaci

Otevřete `/setup`, zadejte setup token a průvodce založí organizaci, účet vlastníka a odesílání e-mailů (ověří ho
kódem z e-mailu). Pak v aplikaci vyplňte fakturační údaje, zásady zpracování osobních údajů a vypište první akci.

## Vývoj a příspěvky

Jak rozjet vývojové prostředí, testy a pravidla příspěvků popisuje [CONTRIBUTING.md](CONTRIBUTING.md), pravidla pro AI
agenty [AGENTS.md](AGENTS.md). Komunitu řídí [pravidla chování](CODE_OF_CONDUCT.md). Zranitelnost hlaste soukromě
podle [SECURITY.md](SECURITY.md), nikdy ve veřejném issue. Změny verzí jsou v [CHANGELOG.md](CHANGELOG.md).

## Podpora projektu

<!-- support:start -->
<!-- Vygenerováno nástrojem tools/gen-support.mjs z web/src/data/support.json, ručně neupravovat. -->
Tabormat je zdarma a bez placených funkcí. Vývoj můžete podpořit dobrovolným darem bez protiplnění:

- [GitHub Sponsors](https://github.com/sponsors/macek-systemart)

Všechny možnosti podpory: [tabormat.cz/podporit](https://tabormat.cz/podporit/) · kde Tabormat provozovat: [tabormat.cz/hosting](https://tabormat.cz/hosting/)
<!-- support:end -->

## Licence

Tabormat je pod licencí MIT, Copyright (c) 2026 Kryštof Macek, viz [LICENSE](LICENSE).

**QuestPDF není pod licencí MIT.** PDF (faktury, přihlášky, plakáty, přehledy) vytváří knihovna
[QuestPDF](https://www.questpdf.com) pod vlastní komunitní licencí (QuestPDF Community License, verze 3.0 z 6. 7. 2026,
text na [questpdf.com](https://www.questpdf.com/license/community.html) ověřený 11. 12. 2026). Její shrnutí říká:

> In plain language: QuestPDF is free for individuals and businesses with annual gross revenue under USD 1,000,000, and
> for charitable organisations, academic institutions, and open-source projects. Public-sector entities and publicly
> traded companies are not eligible, regardless of revenue. All eligible users may use QuestPDF for commercial purposes.
> If you stop qualifying, you have a 90-day transition period to purchase a paid license.

Organizace veřejného sektoru a firmy kótované na burze proto komunitní licenci nemají. Podrobnosti, další citace
a licence ostatních komponent jsou v [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md); závazný je text licence na
questpdf.com. Toto upozornění není právní rada.

## In English

Tabormat is a free, self-hosted web application for organizers of children's camps and other events for children:
online applications from parents, documents, waiting lists, invoices with Czech QR payments, e-mail through the
organization's own SMTP server and mailbox, and an optional AI assistant over MCP. The user interface and the
documentation are in Czech only. One installation serves one organization; install it with Docker Compose
(`deploy/compose`), on Render (`render.yaml`) or on Railway (`deploy/railway`). Tabormat is released under the MIT
License; the PDF library QuestPDF is not MIT-licensed and comes under its own community license, which public-sector
entities and publicly traded companies are not eligible for (see `THIRD-PARTY-NOTICES.md`). Please report security
issues privately as described in `SECURITY.md`.
