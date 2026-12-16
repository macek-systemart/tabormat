# Tabormat — pokyny pro vývoj

Tabormat je samostatně hostovaná aplikace pro pořadatele dětských akcí a rodiče. Pracuj jen v tomto repozitáři.
Nevnášej soubory, provozní údaje ani historii z privátních checkoutů. Pro práci s reálnou instancí potřebuješ souhlas
jejího provozovatele; vývoj ověřuj lokálně se smyšlenými daty.

## Příkazy

```sh
dotnet run --project src/Tabormat.AppHost          # lokální vývoj
bash tools/gate.sh step                            # build bez varování, unit a bUnit
bash tools/gate.sh changed [--it "<filtr>"] [--e2e "<argumenty>"]
bash tools/gate.sh full                            # před vydáním: všechny testy, drifty, závislosti
bash tools/e2e-stack.sh up                          # lokální stack se smyšlenými daty
bash tools/e2e-stack.sh test [<spec>] [--project=desktop-light]
bash tools/e2e-stack.sh down                        # vlastní dočasný stack po práci sundej
bash tools/gen-api-client.sh --client               # OpenAPI a klient NSwag
cd web && npm ci && npm run build                   # web tabormat.cz (Starlight, výstup web/dist)
node tools/gen-support.mjs [--check]                # FUNDING.yml a bloky README z web/src/data/support.json
bash tools/manual-screenshots.sh [-g "<scénář>"]    # screenshoty návodu z e2e stacku
node tools/manual.mjs --check                       # každá obrazovka má kapitolu návodu se screenshotem
```

Předpoklady, testovací vrstvy, zámek CPU a UX review: [TESTING](docs/TESTING.md). Během práce spusť dotčenou třídu
nebo spec; před commitem kódu `step`, před předáním `changed`. Celé sady a prohlížeč spouštěj přes nástroje se zámkem
CPU. Po testech zavři vlastní prohlížeče a ukliď jen Docker objekty, které jsi vytvořil. Neoslabuj testy ani kontroly
chyb konzole. Nová logika má test, oprava začíná regresním testem.

## Konvence a ochrana dat

- UI, chybové hlášky a dokumentace česky; kód, identifikátory a Conventional Commits anglicky. V commitech žádné odkazy
  na soukromá sezení. Kultura `cs-CZ`, částky `decimal` v Kč, v databázi UTC, zobrazení `Europe/Prague`.
- Autorizace vždy na serveru: policy a kontrola vlastnictví ve službě. Nový endpoint pokryj v `AuthzMatrix.Rows`,
  novou stránku v `tests/e2e/routes.ts` a e2e. Změny UI ověř s agentem `ux-review`.
- Bez CDN za běhu; fonty a ikony ukládej lokálně. Do repozitáře nepatří klíče, hesla, `.env`, soukromá konfigurace ani
  skutečné osobní údaje. Rodná čísla, zdravotní údaje a soubory dětí nesmí do logu, auditu, URL, screenshotů ani
  dokumentace. AI nástroje (MCP) je vracejí jen se zapnutým „Povolit AI přístup ke všem údajům“ (výchozí vypnuto,
  atribut `McpSensitive`). Bezpečnostní nálezy hlásit soukromě podle `SECURITY.md`.
- Pravidla pro MCP a osobní údaje jsou v [DECISIONS](docs/DECISIONS.md). Frontendové kontroly nejsou bezpečnostní brána.
- Po vydání měň schéma dopřednými migracemi. Rušící migrace jen v hlavní verzi, se zálohou, ověřením zachovaných dat a
  testem na PostgreSQL.
- Před pushem musí projít `tools/leak-check.sh`; soukromý seznam zakázaných řetězců se necommituje. Chybějící seznam
  není důvod bezpečnostní kontrolu obejít. Výjimka jen pro přesnou smyšlenou hodnotu v `.gitleaks.toml` nebo
  `.trufflehog-allowlist` s komentářem, proč není tajná; skutečný nález se odstraní ze zdroje.

## Dokumenty ukazují současný stav

**Návod pro uživatele** (`web/src/content/docs/dokumentace`) se mění s aplikací, ve stejném pull requestu: nová obrazovka
dostane kapitolu se screenshotem, změněná nový text a nové screenshoty. Brána i CI to hlídají (`tools/manual.mjs`);
pravidla a výjimka jsou v [TESTING §5.1](docs/TESTING.md#51-návod-a-jeho-screenshoty).

Úpravu funkce zapiš ve stejném commitu do [FEATURES](docs/FEATURES.md), změnu architektury do
[ARCHITECTURE](docs/ARCHITECTURE.md), trvalé pravidlo do [DECISIONS](docs/DECISIONS.md). Otevřený dluh má jeden řádek
v [BACKLOG](docs/BACKLOG.md); hotové položky se mažou. Zápisy z review a běhů testů patří do komentáře k PR, ne do repa.
