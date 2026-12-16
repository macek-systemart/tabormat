# Jak přispět do Tabormatu

Děkujeme za zájem. Tabormat je česká aplikace: uživatelské rozhraní, chybové hlášky, dokumentace a issues jsou česky,
kód, identifikátory a commity anglicky. Příspěvky přijímáme pod licencí projektu (MIT, soubor `LICENSE`).

## Než začnete

- Chybu nebo nápad popište v issue (šablony „Chyba“ a „Nápad“); větší změnu nejdřív proberte, ať práce nepřijde
  vniveč. Bezpečnostní problém nikdy veřejně, postup je v [SECURITY.md](SECURITY.md).
- Plánované balíky funkcí jsou v [docs/ROADMAP.md](docs/ROADMAP.md), menší funkce, chyby a technický dluh
  v [docs/BACKLOG.md](docs/BACKLOG.md). Co aplikace dnes umí, popisuje [docs/FEATURES.md](docs/FEATURES.md).
- V komunitě platí [pravidla chování](CODE_OF_CONDUCT.md).
- AI agenti se řídí [AGENTS.md](AGENTS.md); pravidla níže platí stejně pro lidi i agenty.

## Předpoklady

- **.NET SDK** podle `global.json`; nástroje `dotnet-ef` a `nswag` z `dotnet-tools.json` obnoví brána sama
  (`dotnet tool restore`).
- **Node.js 22 LTS** pro Tailwind a Playwright; web ve složce `web/` chce Node.js 22.23.4 nebo novější.
- **Docker** (Docker Engine nebo Docker Desktop) pro integrační testy a e2e. Skripty `tools/*.sh` běží v bashi
  (na Windows v Git Bash).
- **Tailwind před prvním buildem:** `cd src/Tabormat.Frontend && npm ci`. Bez toho build spadne.
- **Playwright** běží v kontejneru (obraz kolem 2,5 GB se stáhne při prvním běhu). Prohlížeč na vlastním počítači
  je potřeba jen pro ruční ladění: `cd tests/e2e && npm ci && npx playwright install chromium`.

## První spuštění

```sh
dotnet run --project src/Tabormat.AppHost
```

Aplikace (webové rozhraní i API na jednom originu) běží na `http://localhost:5269`, zachycené e-maily ukazuje Mailpit
na `http://localhost:8025`. Nová databáze nemá organizaci: otevřete `http://localhost:5269/setup`. Setup token je ve
výpisu API a v souboru `src/Tabormat.Api/data/setup-token` (ten Git ignoruje). V kroku SMTP zadejte server
`localhost`, port `1025`, zabezpečení STARTTLS a žádné přihlášení; kód z e-mailu najdete v Mailpitu.

## Testy a brány

Každá nová logika má test a oprava chyby začíná testem, který chybu reprodukuje. Když test nesedí, opravuje se kód.
Testy se neoslabují: žádné `[Ignore]`, `[Explicit]`, `test.skip`, `test.fixme` ani rozšiřování seznamu povolených chyb
konzole.

| Kdy | Co spustit |
|---|---|
| během práce | jen nový nebo změněný test: `dotnet test <projekt> --filter "FullyQualifiedName~<Třída>"`, jeden spec `bash tools/e2e-stack.sh test <spec> --project=desktop-light` |
| před commitem kódu | `bash tools/gate.sh step` (build bez varování, unit a bUnit testy) |
| před pull requestem | `bash tools/gate.sh changed` (k tomu integrační testy, e2e a kontroly vybrané podle změn; co výběr nepozná, doplňte `--it "<filtr>"` nebo `--e2e "<argumenty>"`) |
| před vydáním | `bash tools/gate.sh full` (všechny testy, drifty a zranitelné závislosti) |

- Celé sady testů a Playwright spouštějte jen přes `tools/gate.sh`, `tools/e2e-stack.sh test`,
  `node tools/it-shards.mjs run` nebo `bash tools/cpu-lock.sh shared|exclusive <štítek> -- <příkaz>`, které hlídají
  zátěž procesoru. Jednu testovou třídu smíte pustit napřímo.
- Po práci sundejte e2e stack (`bash tools/e2e-stack.sh down`), zavřete prohlížeče, které jste spustili, a smažte jen
  Docker objekty, které jste sami vytvořili.
- Nový endpoint potřebuje řádek v `AuthzMatrix.Rows` (integrační test autorizace), nová stránka záznam
  v `tests/e2e/routes.ts` a e2e test. Změnu uživatelského rozhraní ověřte i na mobilu a v tmavém režimu.
- Vrstvy testů, e2e a review checklist podrobně popisuje [docs/TESTING.md](docs/TESTING.md).

## Konvence

- Commity podle [Conventional Commits](https://www.conventionalcommits.org) anglicky (`feat:`, `fix:`, `docs:`,
  `test:`, `refactor:`, `chore:`). Do commitů nepatří odkazy na soukromé konverzace s AI nástroji.
- Kultura `cs-CZ`, částky `decimal` v Kč, v databázi čas v UTC, zobrazení v `Europe/Prague`.
- Autorizace je vždy na serveru (policy a kontrola vlastnictví ve službě); kontroly ve frontendu jsou jen pohodlí
  uživatele, ne bezpečnostní brána.
- Chyby API: služby vracejí `(výsledek, chyba, statusCode)`, controllery `{ "error": "…" }` česky, validace modelu
  jako ProblemDetails ([docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)).
- Žádné CDN za běhu: písma a ikony jsou uložené v aplikaci. Do repozitáře nepatří klíče, hesla, soubory `.env` ani
  soukromá konfigurace.
- Po vydání se schéma databáze mění jen dopřednými migracemi. Rušící migrace (smazání sloupce, přejmenování) jen
  v hlavní verzi, se zálohou, ověřením zachovaných dat a testem nad PostgreSQL.

## Dokumenty ukazují současný stav

Dokumenty popisují, jak věci jsou, ne jak se k nim došlo:

- změna funkce upraví její řádek v [docs/FEATURES.md](docs/FEATURES.md) ve stejném commitu,
- změna obrazovky upraví i její kapitolu v návodu na webu (`web/src/content/docs/dokumentace`) a screenshoty
  (`bash tools/manual-screenshots.sh`), nová obrazovka dostane kapitolu; kontroluje to brána i CI, postup je
  v [docs/TESTING.md](docs/TESTING.md#51-návod-a-jeho-screenshoty),
- změna architektury patří do [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), nové trvalé pravidlo je krátký řádek
  v [docs/DECISIONS.md](docs/DECISIONS.md),
- odložená věc nebo otevřená otázka je jeden řádek `B-nnn` s defaultem v [docs/BACKLOG.md](docs/BACKLOG.md) a hotová
  položka se z něj smaže,
- zápisy z review a výsledky testů patří do pull requestu, ne do repozitáře.

## Ochrana údajů dětí

- Rodná čísla, zdravotní údaje, pojišťovna a soubory dětí nikdy nesmějí do logu, adresy URL, screenshotů, dokumentace,
  testovacích dat v repozitáři, issues ani do nástrojů AI asistenta.
- Vyvíjejte a testujte jen se smyšlenými daty (domény `example.cz`, `tabormat.test`). S daty skutečné instance
  pracujte jen se souhlasem jejího provozovatele.
- Pravidla AI asistenta a osobních údajů jsou v [docs/DECISIONS.md](docs/DECISIONS.md).

## Pull request

- Jedno téma na pull request, popis podle šablony a odkaz na issue.
- Před odesláním zelené `bash tools/gate.sh changed`. CI spustí stejné testy a kontrolu, že do repozitáře neunikla
  tajná data (`tools/leak-check.sh`).
- Změna uživatelského rozhraní: snímek obrazovky v pull requestu jen se smyšlenými daty.
