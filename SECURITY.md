# Bezpečnost

Tabormat zpracovává osobní údaje dětí a rodičů, proto bereme každé hlášení zranitelnosti vážně.

## Jak nahlásit zranitelnost

**Nikdy ji nehlaste ve veřejném issue, diskusi ani pull requestu.** Použijte soukromé hlášení zranitelností GitHubu
(Private Vulnerability Reporting):

1. Otevřete repozitář [macek-systemart/tabormat](https://github.com/macek-systemart/tabormat).
2. Klikněte na záložku **Security and quality** (když ji nevidíte, je v rozbalovacím menu ⋯).
3. Klikněte na **Report a vulnerability**, vyplňte formulář a odešlete ho tlačítkem **Submit report**.

Hlášení uvidí jen správci repozitáře. Když formulář nejde použít, napište na
[kontakt@tabormat.cz](mailto:kontakt@tabormat.cz) jen to, že máte bezpečnostní hlášení, bez podrobností; domluvíme
bezpečný způsob předání.

Do hlášení prosím uveďte:

- verzi Tabormatu (značku image nebo commit) a způsob nasazení (Docker Compose, Render, Railway, lokální vývoj),
- kroky, jak zranitelnost vyvolat, a co útočník získá nebo změní,
- případně návrh opravy.

Zkoušejte jen na vlastní instanci (`deploy/compose`) nebo v lokálním vývoji se smyšlenými daty. Netestujte cizí
instance ani veřejné demo a do hlášení nikdy nevkládejte skutečné osobní údaje dětí nebo rodičů, hesla ani tokeny.

## Co je v rozsahu

- kód v tomto repozitáři: API, webové rozhraní, AI asistent (MCP a OAuth), REST API s klíčem, odesílání a stahování pošty, PDF a exporty,
- image `ghcr.io/macek-systemart/tabormat`,
- instalační a aktualizační skripty a šablony nasazení (`deploy/compose`, `render.yaml`, `deploy/railway`),
- hlavně: přístup k údajům cizí rodiny nebo cizí akce, obejití autorizace pořadatele a rodiče, únik rodného čísla,
  zdravotních údajů nebo dokumentů dětí (i přes AI asistenta nebo klíč API, když k nim pořadatel přístup nepovolil,
  a vždy k údajům cizí rodiny nebo cizí akce), obejití průvodce prvním spuštěním, únik klíčů a hesel k poště.

## Co v rozsahu není

- zranitelnosti knihoven a služeb třetích stran (hlaste je jejich autorům; když se týkají Tabormatu, dejte nám vědět
  soukromě, jak je popsáno výše),
- nastavení konkrétní instance, za které odpovídá její provozovatel (slabá hesla, zastaralá verze, otevřené porty
  serveru),
- infrastruktura hostingů (Render, Railway, poskytovatelé serverů) a poštovních serverů organizací,
- zahlcení služby objemem provozu, spam, sociální inženýrství a fyzický přístup,
- výstupy automatických skenerů bez ukázky skutečného dopadu,
- klíč REST API, který platí i po změně nebo obnově hesla: je to záměr, aby program nepřestal fungovat. Aplikace po změně
  hesla řekne, kolik klíčů dál platí, a klíč přestane platit hned po odvolání na stránce REST API.

## Opravy a podporované verze

Bezpečnostní opravy vycházejí jako opravné vydání nejnovější vedlejší verze. Provozovatelům instancí doporučujeme
automatické opravné aktualizace (časovač `update.sh patch` v [deploy/compose](deploy/compose/README.md), Auto Updates
na Railway) nebo pravidelnou ruční aktualizaci.

Po hlášení se s vámi správce projektu domluví na dalším postupu. Projekt nemá placený tým, odpověď proto může chvíli
trvat. Podrobnosti prosím nezveřejňujte, dokud oprava nevyjde. Opravu doprovodí bezpečnostní oznámení (GitHub Security
Advisory) a se souhlasem v něm uvedeme vaše jméno.
