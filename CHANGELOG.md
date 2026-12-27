# Changelog

Všechny podstatné změny Tabormatu. Formát vychází z [Keep a Changelog 1.1.0](https://keepachangelog.com/en/1.1.0/)
a verze se číslují podle [Semantic Versioning 2.0.0](https://semver.org/spec/v2.0.0.html). Poznámky k vydání na GitHubu
vznikají z této sekce verze (`## [x.y.z]`); předběžné vydání `x.y.z-rc.N` bez vlastní sekce bere sekci Unreleased.

## [Unreleased]

## [1.4.0] - 2026-12-27

### Přidáno

- Rodič a pořadatel si mohou psát soukromé zprávy s přílohami u odeslané přihlášky. Pořadatel má přehled na `/organizer/messages`; e-mailová schránka zůstává samostatná. AI může připravit jen soukromý návrh odpovědi, který musí potvrdit majitel.
- Pořadatel nastaví souhlasy akce jako skryté, nepovinné nebo povinné a vlastní souhlasy vybírá z knihovny verzovaných znění. Přihláška uchovává historii odpovědí a jejich znění.
- Pořadatel může nastavit text potvrzení seznámení se zásadami pro nové rodiče při registraci e-mailem i přes Google. Ukládá se potvrzené znění a verze.
- Tisk přihlášky i export PDF přihlášek přidají za každý nepovinný souhlas, který rodič při posledním odeslání nedal, stránku k podpisu se zněním, jménem dítěte a datem.

### Změněno

- Průvodce přihláškou, souhrn přihlášky a její PDF označují jen povinné souhlasy.

## [1.3.0] - 2026-12-20

### Přidáno

- Majitel organizace může pozvat další lidi do týmu. Vedoucí spravuje akce a odeslané přihlášky, náhled vidí seznam akcí s počty. Finance, schránka, exporty, přístupy a nastavení zůstávají majiteli.
- Rodič může uložit profil dítěte a údaje prvního zástupce. V nové přihlášce vybere dítě, zkontroluje převzaté odpovědi a znovu udělí souhlasy. Staré přihlášky se nemění.
- Běžné zprávy od pořadatele může rodič dostávat na jinou ověřenou adresu s volitelnou kopií na účet. Výzvy, nabídky míst, faktury a zabezpečení dál chodí na přihlašovací adresu.
- Rodičovský katalog má filtry Rezervované a Přihlášené. V detailu přihlášky jsou aktuální vyplněné údaje, PDF ke stažení a samostatné pokyny s přílohami. Dokumenty lze také vyfotit telefonem.
- Akce má veřejnou galerii až deseti fotek s volbou titulní fotky a volitelný vlastní plakát. Dosavadní fotografie zůstane titulní, generování plakátu se nemění.

### Změněno

- Průvodce ukazuje věk k prvnímu dni akce i bez věkových limitů. Výpočet pro děti narozené 29. února je stejný v přihlášce a u pořadatele. U pojišťovny mimo seznam lze zadat vlastní název.

## [1.2.1] - 2026-12-20

### Změněno

- V režimu jedné akce úvodní stránka drží nejbližší akci až do jejího konce, i s uzavřenou registrací a ještě před první
  přihláškou. Verze 1.2.0 ji ukázala, jen když měla registraci otevřenou nebo naplánovanou, nebo už na ni přišla přihláška.

## [1.2.0] - 2026-12-20

### Upozornění

- Přihlášení rodičů přes Google nastavuje pořadatel v aplikaci na stránce „Přihlášení rodičů“, ne v `.env`: potřebuje
  vlastní projekt v Google Cloud Console a vloží z něj Client ID a Client secret. Postup je v návodu na webu. Dokud to
  neudělá, aplikace se chová jako dřív.
- Client secret se ukládá zašifrovaný klíčem instance (`MailSecrets__Key`, tentýž jako u hesel pošty), a je proto i v zálohách
  databáze. Obnovíte-li zálohu bez klíče, přihlášení přes Google se vypne a pořadatel ho nastaví znovu.
- Aktualizace přidá do databáze nové tabulky a sloupce (nastavení Googlu, propojení účtů, přístupové klíče, úvodní stránku
  pořadatele). Data se nemění a stávající účty si ponechají svá hesla.

### Přidáno

- Režim jedné akce: na záložce „Úvodní stránka“ v profilu pořadatel zapne, aby úvodní stránka a katalog rodiče ukázaly místo
  hledání a filtrů kartu jedné akce, nebo jeho text a odkaz na web, dokud žádná akce není. Akci vybere aplikace: nejbližší
  vypsanou, která neskončila (otevřená nebo naplánovaná registrace, nebo už s přihláškou). Seznam akcí pro REST API a AI
  asistenta se nemění. Ve výchozím stavu je režim vypnutý.
- Detail akce s naplánovaným otevřením registrace říká, kdy se přihlášky otevřou, místo „Registrace uzavřena“.
- Rodič se přihlásí a zaregistruje svým účtem Google („Pokračovat přes Google“ na přihlášení, registraci a v přihlášce dítěte).
  Účet založený přes Google nemá heslo: první heslo si nastaví v „Heslo a účet“, kde karta „Přihlašovací metody“ i propojuje
  a odpojuje Google. Propojení Googlu a přidání přístupového klíče chtějí přihlášení z posledních 15 minut, jinak nabídne
  aplikace „Přihlásit se znovu“. Stejně se potvrzuje u účtu bez hesla první heslo, smazání účtu a souhlas s AI aplikací
  (účet s heslem je potvrzuje heslem). Obnova hesla e-mailem Google odpojí. Účty pořadatelů se přes Google nepřihlašují.
- Rodič se přihlásí přístupovým klíčem (otisk prstu, obličej nebo zámek obrazovky) bez e-mailu a hesla. Klíč přidá a smaže
  v „Heslo a účet“, tlačítko „Přihlásit se přístupovým klíčem“ je na přihlášení i v přihlášce dítěte. Obnova hesla klíče smaže,
  změna hesla je nechá. Google ani přístupové klíče ukázka nenabízí.
- Návod na webu popisuje nové přihlašování, režim jedné akce a nastavení Googlu krok za krokem a všechny jeho obrázky jsou
  znovu pořízené z aplikace.

### Změněno

- Aplikace v obrazovkách, hláškách a e-mailech pořadateli nemluví o sobě názvem produktu, ale „aplikace“; název
  a verze zůstávají v patičce a na stránce O aplikaci. Systémové e-maily (ověření adresy, obnova hesla, upozornění
  pořadateli) mají předmět bez předpony s názvem produktu a podpis pořadatele; aktualizace je v databázi přepíše
  dopřednou migrací. Šablony e-mailů, které si pořadatel upravil u akce, se nemění.
- Poznámka k ChatGPT v návodu k připojení AI asistenta už nevyjmenovává tarify, jen odkazuje na nápovědu ChatGPT.

## [1.1.1] - 2026-12-17

### Opraveno

- Po aktualizaci z 1.0.0 mohl prohlížeč dál používat uložený skript a styly staré verze: otevření zprávy v Poště pak
  skončilo hláškou „Něco se pokazilo“. Prohlížeč teď soubory aplikace při načtení stránky ověřuje a staré kopie zahodí.
- Přihlášení k účtu, který v databázi už není (v ukázce krátce po obnovení dat, u instance po obnově starší zálohy),
  aplikace při načtení ukončí; dřív zůstalo a stránky hlásily jen chyby.

## [1.1.0] - 2026-12-17

### Upozornění

- Aktualizace přidá do databáze nastavení polí přihlášky a adresu druhého zástupce a povolí přihlášku bez data narození
  a bez vztahu zástupce. Data se nemění a akce z dřívějška se chovají stejně. Kdo čte API přímo, najde v odpovědích
  přihlášky nově prázdné hodnoty tam, kde dřív byly vždy (`dateOfBirth`, `primaryGuardian`, `relationship`, věk dítěte).
- Pohlaví dítěte, vztah a telefon zákonného zástupce a telefon a e-mail druhého zástupce (když ho rodič přidá) vyžaduje
  nově i server, ne jen průvodce přihláškou, pokud je pořadatel u akce nevypne. Kdo posílá přihlášky přímo přes API bez
  nich, dostane chybu 400; odeslaných přihlášek se to netýká.

### Přidáno

- Pole přihlášky podle akce (nový krok „Přihláška“ při založení a úpravě akce): povinné zůstává jen jméno a příjmení dítěte a e-mail účtu rodiče, všechna
  ostatní vestavěná pole včetně data narození a celé části o zákonných zástupcích jdou u akce skrýt, nechat nepovinná
  nebo vyžadovat (v API `fieldSettings`). Skryté pole zmizí z přihlášky, exportů, PDF i nástupní
  kontroly; co je vyplněné z dřívějška, pořadatel vidí dál.
- Průvodce přihláškou se rodiče ptá jen na pole, která akce chce, hvězdičku mají jen povinná a krok zákonných zástupců
  u akce bez zástupců není. Změní-li pořadatel pole nebo otázky během vyplňování, odeslání rodiče dovede k tomu, co chybí.
- Přihláška bez zákonného zástupce: e-maily chodí na účet rodiče, faktura a PDF jsou na jméno dítěte a e-mail účtu;
  pořadatel ho najde v detailu přihlášky v záložce Zákonní zástupci (v API `contactEmail`).
- Vlastní otázky přihlášky jdou přidat, upravit a seřadit rovnou při zakládání akce (v API `customFields`); chyba v jedné
  otázce nezaloží nic.
- Adresa druhého zákonného zástupce se ukládá a je v detailu přihlášky, v exportu i v PDF. Průvodce ji sbíral, ale
  server ji zahazoval.
- Demo nabízí ukázkové účty na všech místech s přihlášením, nejen na přihlašovací stránce: v průvodci přihláškou, na
  registraci, u zapomenutého hesla, na zavřeném prvním nastavení i na stránce „Přístup odepřen“, kde účet přepne.
  Úvod a detail akce v demu zvou vyzkoušet aplikaci jako pořadatel nebo rodič.
- Demo: návštěvník si založí vlastního pořadatele s názvem, logem a barvou, které pak uvidí v celé aplikaci. Dostane tábor
  s několika přihláškami a údaje k návratu, nezadává e-mail ani jiný osobní údaj a v noci se vše smaže. Počet omezují
  `Demo__MaxTrialOrganizers` (50) a `Demo__TrialOrganizersPerHour` (5 ze sítě). Pořadatel dema čte jen poštu své organizace.
- U e-mailů odeslaných k přihlášce se ukládá celý text a názvy příloh, dřív jen předmět. Kódy a odkazy s přístupem se
  neukládají. Text se maže s výmazem rodiče a u odpovědi ze schránky se smazáním zprávy, na kterou odpovídá.
- Vlákna pošty v API: schránka pořadatele i pošta přihlášky po konverzacích (`inbox/threads`, `mail-threads`) s počtem
  zpráv, nepřečtenými a poslední zprávou. Skládají se podle hlaviček zpráv, ne podle předmětu, a migrace je doplní i starší
  poště. Odpověď rodiče na odpověď ze schránky se nově přiřadí k přihlášce, u které je zpráva teď; po odebrání přihlášky
  zůstane nepřiřazená.
- MCP: nástroj `get_mail_thread` přečte celou konverzaci včetně odeslaných zpráv a seznamu příloh, dlouhé texty po
  částech. `list_application_emails` vrací skutečný text odeslaných e-mailů místo náhledu (`bodyPreview` odpadl).
- Pošta ukazuje celé konverzace: seznam má řádek na konverzaci s počtem zpráv, nepřečtenými a začátkem poslední zprávy,
  detail je časová osa přijatých i odeslaných zpráv s přílohami u své zprávy, sbalenými citacemi a odpovědí dole. Odpovědět
  jde i na starší zprávu a konverzace se stejným předmětem a adresou se nabídnou jako související.
- Demo: ve schránce pořadatele jsou dvě konverzace o více zprávách, jedna o faktuře přihlášky a druhá mimo přihlášky.
- AI asistent: pořadatel může na stránce AI asistent → Nástroje zapnout „Povolit AI přístup ke všem údajům“ (výchozí vypnuto,
  zapnutí se zapíše do auditu). AI aplikace pak vidí i rodná čísla, pojišťovnu, zdravotní omezení, adresy, poznámky rodičů
  a odpovědi na citlivé otázky. Platí pro celou instanci, i pro aplikace připojené dřív, a odpovídá za to pořadatel.
- MCP: nástroj `get_file_content` přečte se zapnutým přístupem dokumenty a soubory přihlášky i přílohy pošty (obrázek, text
  z PDF s originálem, textový soubor), nejvýš 10 MB.
- REST API s klíčem: pořadatel na stránce „REST API“ založí klíč pro vlastní program (jen čtení nebo i zápis, volitelná platnost, založení
  s heslem a e-mailem) a kdykoli ho odvolá. Klíč volá tytéž endpointy `api/…` jako aplikace v hlavičce `Authorization: Bearer` nebo `X-Api-Key`.
  Citlivé údaje dostane jen klíč, u kterého to pořadatel zaškrtl; hesla, zálohy, správa klíčů a mazání účtů přes klíč nejdou nikdy.
  Změna hesla klíče neruší, stránka po ní řekne, kolik jich dál platí. Popis povolených operací je na `/api/openapi.json`, návod na webu,
  limit nastavuje `RateLimiting__ApiKeyPermitLimit` (120 požadavků za minutu).
- Návod na webu: každá obrazovka pro pořadatele, rodiče i správu má kapitolu s postupem krok za krokem a skutečnými
  snímky aplikace. Úvod webu ukazuje aplikaci místo kresby.

### Změněno

- „Vyžadovat rodné číslo“ je v průvodci akce nově v kroku „Přihláška“ mezi ostatními poli a jde nastavit i na nepovinné.
- Odchod z rozepsané akce (nové i upravované) se nejdřív zeptá, aby se vyplněné údaje neztratily.
- Odeslání přihlášky kontroluje i rodné číslo českého dítěte a zdravotní pojišťovnu, když je akce vyžaduje. Dřív je
  hlídal jen formulář, takže neúplná přihláška uložená po částech (například přes AI asistenta) prošla.
- AI asistent vidí, která pole akce vyžaduje, a při prvním uložení zástupce už nechce vztah ani telefon, když je
  nevyžaduje akce; nastavení polí měnit ani navrhovat neumí.
- Export účastníků má nový sloupec „Druhý zástupce - adresa“ za telefonem druhého zástupce. U akce, která zástupce
  nechce, se sloupec s e-mailem jmenuje „E-mail účtu“.
- Rodné číslo poslané přes API k akci, která se na něj neptá, server neuloží (dřív ho uložil, i když ho pořadatel
  neviděl). Formulář ho u takové akce nenabízel.
- Smazání účtu rodiče datum narození dítěte smaže, místo aby ho nahradilo 1. 1. 1900.
- Pošta: archiv, spam, smazání a hromadné akce platí pro celou konverzaci (jednu zprávu jde smazat u ní) a přiřazení
  k přihlášce i pro ostatní zprávy téhož ověřeného odesílatele v konverzaci. Starší nepřečtená zpráva zůstane nepřečtená,
  dokud ji nerozbalíte.
- Pošta: když nejnovější zpráva konverzace přišla od neověřeného odesílatele nebo chce odpověď na novou adresu, míří odpověď
  na předchozí zprávu toho, s kým si píšete, a formulář řekne proč. Konverzace, jejíž poslední odpověď neodešla, má v seznamu
  „Neodesláno“ místo „Odpovězeno“.
- Záložka E-maily u přihlášky ukazuje tytéž konverzace jako Pošta, každou zprávu jednou a odeslané e-maily s celým textem.
  U starších e-mailů, jejichž text uložený není, to řekne.
- Schválení připojení AI aplikace výslovně vyzývá zamítnout připojení, na které odkaz poslal někdo jiný, i u ověřené
  aplikace (Claude, ChatGPT).

### Opraveno

- Demo: jedno nepovedené čtení nastavení instance už neskryje ukázkové účty a pruh dema, čtení se zopakuje.
- Přihlášení hned po odhlášení na pomalém připojení už nekončí ztracenou relací a novým přihlašováním.
- „Zpět na přihlášení“ na stránce zapomenutého hesla si pamatuje, kam jste před přihlášením šli (třeba do průvodce
  přihláškou), a po přihlášení se tam vrátíte.
- První nastavení: logo, které je moc velké nebo není JPG ani PNG, už z formuláře nezmizí beze slova, pole řekne proč.
- Vymazaná nepovinná odpověď na vlastní otázku v průvodci se smaže i na serveru; dřív zůstala ta z konceptu.
- Adresu druhého zákonného zástupce jde po odeslání přihlášky opravit v záložce „Změny“.
- Katalog akcí při rychlé změně filtrů občas ukázal výsledek předchozího filtru.
- Pruh obsazenosti je dlouhý podle všech obsazených míst, i když část dětí nemá vyplněné pohlaví.
- Oslovení v e-mailech a odpovědích bez jména zástupce nenechá prázdné místo s čárkou.
- Průvodce přihláškou u akce s dopravou: „Nahrát později“ v kroku Dokumenty vedlo na prázdný krok „Doprava a předání“.
- Dlouhý e-mail zástupce v souhrnu přihlášky nepřeteče přes okraj karty.
- AI asistent: rodné číslo v náhledu e-mailu se skryje i tehdy, když ho konec náhledu uřízne uprostřed, a výpis pošty
  neselže na zprávě s číslicemi jiného písma.
- Stránky aplikace už nejdou odrolovat pod svůj obsah do prázdna (nejvíc to bylo vidět v průvodci akce).
- Záložka Připravenost píše správně česky i u jedné až čtyř hotových přihlášek (dřív „Všech 1 přihláška je připraveno.“).
- Blueprint pro Render: limit přihlášení počítá adresu návštěvníka místo adresy Cloudflare a databáze se zakládá s 5 GB
  úložiště místo výchozích 15 GB (zhruba 17 USD měsíčně místo 20 USD). Instance založená na Renderu dřív potřebuje
  proměnnou `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` doplnit ručně.

## [1.0.0] - 2026-12-14

První vydání Tabormatu jako samostatně hostované aplikace: jedna instalace patří jedné organizaci, která pořádá dětské
tábory, soustředění a další akce.

### Upozornění

- Instalace z doby před vydáním: aktualizace smaže tabulku `LegalTextDetails` (názvy poskytovatelů ze zrušené šablony
  zásad), proto před ní zálohujte databázi. Zásady uložené ze šablony zůstanou, ale dokud organizace nevyplní texty
  souhlasů, nejde otevřít registrace a ani v už otevřené registraci rodič nepotvrdí souhlasy ani neodešle přihlášku;
  rozepsané přihlášky potvrdí souhlasy znovu v novém znění. Souhlas se samostatným odjezdem udělený dřív zůstává platný.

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
- Zásady zpracování osobních údajů a texty souhlasů v přihlášce (zpracování osobních údajů, potvrzení zásad, samostatný
  odjezd dítěte), které organizace vloží sama (Tabormat žádné výchozí právní znění nedodává) a bez kterých nejde otevřít
  registrace; souhlasy uložené s verzí a zněním textu, smazání účtu rodiče a automatické mazání starých dat.
- AI asistent přes MCP a OAuth 2.1 pro pořadatele i rodiče: čte, se svolením zapisuje a co nesmí udělat sám, nechá
  jako návrh ke schválení člověkem; citlivé údaje dětí nevydává.
- Vypínač AI asistenta pro celou instanci a pro jednotlivé nástroje.
- Značka organizace v aplikaci: název, logo a hlavní barva.
- Zálohy v aplikaci: stažení databáze a souborů a automatická záloha před aktualizací databáze.
- Zobrazení verze a upozornění na novou verzi (jde vypnout, bez telemetrie).
- Patička „Tabormat {verze} · MIT · Podpořit projekt“ s vypínatelným odkazem na podporu.
- Demo režim pro ukázkové instance.

## [1.0.0-rc.1] - 2026-12-14

Kandidát na vydání 1.0.0 (ověření postupu vydání); obsahuje totéž co sekce 1.0.0.
