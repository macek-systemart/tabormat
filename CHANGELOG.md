# Changelog

Všechny podstatné změny Tabormatu. Formát vychází z [Keep a Changelog 1.1.0](https://keepachangelog.com/en/1.1.0/)
a verze se číslují podle [Semantic Versioning 2.0.0](https://semver.org/spec/v2.0.0.html). Poznámky k vydání na GitHubu
vznikají z této sekce verze (`## [x.y.z]`); předběžné vydání `x.y.z-rc.N` bez vlastní sekce bere sekci Unreleased.

## [Unreleased]

Připravuje se první vydání 1.0.0; co obsahuje, popisuje sekce 1.0.0 v `CHANGELOG.md`. Datum vydání se doplní
s tagem `v1.0.0`.

### Připravuje se pro 1.0.0

- Značka organizace v aplikaci: název, logo a hlavní barva.
- Vypínač AI asistenta pro celou instanci a pro jednotlivé nástroje.
- Demo režim pro ukázkové instance.
- Zálohy v aplikaci: stažení databáze a souborů a automatická záloha před aktualizací databáze.
- Zobrazení verze a upozornění na novou verzi (jde vypnout, bez telemetrie).
- Patička „Tabormat {verze} · MIT · Podpořit projekt“ s vypínatelným odkazem na podporu.
- Žádné výchozí právní znění: zásady ochrany osobních údajů a texty souhlasů v přihlášce (zpracování osobních údajů,
  potvrzení zásad, samostatný odjezd dítěte) vkládá organizace sama a bez nich nejde otevřít registrace. Instalace
  z doby před vydáním: aktualizace smaže tabulku `LegalTextDetails` (názvy poskytovatelů ze zrušené šablony zásad),
  proto před ní zálohujte databázi. Zásady uložené ze šablony zůstanou, ale dokud organizace nevyplní texty souhlasů,
  nejde otevřít registrace a ani v už otevřené registraci rodič nepotvrdí souhlasy ani neodešle přihlášku; rozepsané
  přihlášky potvrdí souhlasy znovu v novém znění. Souhlas se samostatným odjezdem udělený dřív zůstává platný.

## [1.0.0] - připravuje se

První vydání Tabormatu jako samostatně hostované aplikace: jedna instalace patří jedné organizaci, která pořádá dětské
tábory, soustředění a další akce.

### Přidáno

- Instalace z jednoho image `ghcr.io/macek-systemart/tabormat` (`linux/amd64` a `linux/arm64`) s PostgreSQL 17: Docker
  Compose s Caddy a automatickým HTTPS (`deploy/compose`, skripty `install.sh` a `update.sh`), Blueprint pro Render
  a návod pro Railway.
- Průvodce prvním spuštěním `/setup` se setup tokenem: založí organizaci, účet vlastníka a odesílání e-mailů přes
  SMTP organizace ověřené kódem z e-mailu; klíče si instance vygeneruje při prvním startu.
- Akce (tábor, soustředění, jiná akce) s termíny, kapacitou, cenou, plánovaným otevřením registrace, čekací listinou,
  požadovanými dokumenty s platností, vlastními otázkami, e-mailovými šablonami a informacemi pro rodiče.
- Online přihláška pro rodiče s účtem rodiče, přehledem toho, co chybí, doplněním na žádost pořadatele, změnami po
  odeslání do uzávěrky, žádostí o opravu údajů dítěte a dopravou a předáním dítěte.
- Správa přihlášek pořadatelem: schvalování, kontrola dokumentů, připravenost akce, nástupní kontrola originálů,
  historie změn, hromadné změny stavu a e-maily, exporty CSV, Excel a PDF.
- Faktury rodičům jménem organizace s číslováním, variabilním symbolem, DPH u plátce a QR platbou, nahrání vlastních
  PDF faktur, platby po částech, vrácení, storno a upomínky.
- E-maily přes SMTP organizace s frontou a opakováním, stahování odpovědí z vlastní schránky (IMAP, POP3), schránka
  v aplikaci s přiřazením zpráv k přihláškám, rychlé odpovědi a podpis.
- Zásady zpracování osobních údajů a texty souhlasů, které organizace vloží sama (Tabormat žádné právní znění
  nedodává), souhlasy uložené s verzí a zněním textu, smazání účtu rodiče a automatické mazání starých dat.
- AI asistent přes MCP a OAuth 2.1 pro pořadatele i rodiče: čte, se svolením zapisuje a co nesmí udělat sám, nechá
  jako návrh ke schválení člověkem; citlivé údaje dětí nevydává.
