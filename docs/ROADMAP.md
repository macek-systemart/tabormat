# ROADMAP — plán vývoje po 1.0

Balíky funkcí, které přijdou po vydání 1.0, v tomto pořadí. Každý balík je jedna vedlejší verze (1.1, 1.2, …).
Termíny nejsou. Hotový balík se z tohoto souboru smaže a jeho funkce popíše `docs/FEATURES.md`; menší odložené
funkce a technický dluh jsou v `docs/BACKLOG.md`.

| Verze | Balík |
|---|---|
| 1.1 | W8 — Přihlásit znovu, sourozenci, pozvánky, validace |
| 1.2 | W5 — Fakturace zaměstnavateli (FKSP, benefity) a ISDOC |
| 1.3 | W6 — Banka a doručení faktur |
| 1.4 | W9 — Po akci |

Další balíky zatím zůstávají v backlogu jako jeden řádek: **W4 Storno a vratky** (B-322) a **W10 Úrazy, diety a léky**
(B-323).

## Co musí mít každý balík

- `bash tools/gate.sh changed` zelené a UX review dotčených obrazovek (`docs/TESTING.md` §3–§4).
- Nové stránky v `tests/e2e/routes.ts` s e2e testy, nové endpointy v `AuthzMatrix.Rows`.
- Řádky funkcí v `docs/FEATURES.md`, nová pravidla v `docs/DECISIONS.md`, migrace jen dopředné.
- Nové nástroje AI asistenta (MCP) podle pravidel MCP v `docs/DECISIONS.md`; mimo jiné vydají citlivé údaje dětí (rodné
  číslo, zdravotní údaje, pojišťovna, obsah dokumentů) jen se zapnutým „Povolit AI přístup ke všem údajům“.
- Vydání se sekcí v `CHANGELOG.md`.

## 1.1 — W8: Přihlásit znovu, sourozenci, pozvánky, validace

- **Přihlásit znovu:** nová přihláška předvyplněná z poslední přihlášky dítěte (dítě, zástupci, kontakty) s nabídkou
  znovupoužití dokumentů. **Přidat sourozence** zkopíruje zástupce.
- **Validace:**
  - věk k datům akce proti `MinAge`/`MaxAge` (rodiči varování, pořadateli příznak);
  - datum narození v budoucnu je chyba;
  - stejné dítě (jméno a datum narození) v jedné akci: u stejného účtu blokuje, jinak varování pořadateli.
- **Pozvánka minulým účastníkům:**
  - příjemci jsou zástupci schválených přihlášek vybraných minulých akcí, každý e-mail nese odhlašovací odkaz
    (`MarketingOptOut`);
  - právní základ je oprávněný zájem u vlastních zákazníků: balík ho zapíše jako pravidlo do `docs/DECISIONS.md`;
    do svých zásad ho doplní organizace sama (Tabormat právní znění nedodává);
  - náhled s počtem příjemců před odesláním.
- **Upozornit mě na otevření registrace** na veřejné stránce akce: e-mail, souhlas a potvrzovací kód; při otevření
  registrace přijde e-mail a odběr se smaže.
- **MCP:** `start_application_from_previous`, `send_event_invitation` (náhled a počet), `get_invitation_audience`.

## 1.2 — W5: Fakturace zaměstnavateli (FKSP, benefity) a ISDOC

- **Kdo platí** v přihlášce:
  - `PayerType`: rodič, nebo zaměstnavatel (FKSP, benefit);
  - `EmployerBilling`: název, IČO, DIČ, adresa, jméno nebo osobní číslo zaměstnance, text na faktuře, číslo
    objednávky, splatnost, e-mail účtárny a částka zaměstnavatele (prázdná = celá cena);
  - příznak „čeká na objednávku“ a nahraná objednávka.
- **Dohledání IČO v ARES** na serveru (cache, limit; výpadek ARES nevadí) předvyplní údaje firmy.
- **Faktura:**
  - snímek odběratele (`Buyer*`) s doplněním ze zástupce;
  - části faktury (`InvoicePart`: celá, zaměstnavatel, doplatek), takže přihláška může mít dvě platné faktury; stav
    platby přihlášky je jejich součet;
  - hromadné vystavení podle plátce;
  - faktura zaměstnavateli jde na e-mail účtárny s rodičem v kopii a splatností podle požadavku.
- **ISDOC 6.0.2:** XML vedle PDF (uložené, přiložené k e-mailu, ke stažení) a test validace proti oficiálnímu XSD
  zkopírovanému do testů.
- **Připravenost:** nový druh položky „plátce“ (B-433).
- **MCP:** `set_application_payer`, `lookup_company_by_ico` a vystavení po částech v nástroji faktur.

## 1.3 — W6: Banka a doručení faktur

- **Import výpisu:**
  - formáty GPC/ABO a CSV (FIO, ČS, KB, ČSOB s mapováním sloupců), transakce bez duplicit podle ID transakce;
  - návrhy párování podle variabilního symbolu a částky (plná, částečná, přeplatek) a seznam nespárovaných;
  - pořadatel schválí vybrané návrhy, platby se zaznamenají stávající logikou, volitelně s e-mailem
    `payment_confirmed`.
- **Doručení:**
  - nedoručenky (DSN, `multipart/report`) ze stahované schránky organizace se spárují s odeslaným e-mailem podle
    `Message-Id` a příjemce;
  - `ApplicationEmailLog.DeliveryStatus = Bounced`;
  - štítek u přihlášky, dlaždice „Nedoručené e-maily“ a akce „Poslat druhému zástupci“.
- **Dlaždice „Vystavené, neodeslané faktury“;** hromadné odeslání přeskočí už odeslané, pokud pořadatel nezvolí
  „znovu“.
- **MCP:** `propose_payment_matches` (text CSV do 1 MB), `record_payments_bulk`, `list_undelivered_emails`.
- Automatické stahování pohybů z FIO API zůstává v backlogu (B-329).

## 1.4 — W9: Po akci

- **Potvrzení o účasti v PDF:**
  - dítě, datum narození, akce, termín, místo, pořadatel s IČO a adresou, volitelně uhrazená částka;
  - volitelný obrázek razítka a podpisu v profilu pořadatele;
  - rodič si potvrzení stáhne po skončení akce;
  - pořadatel hromadně: ZIP, nebo e-mail s osobní přílohou každému rodiči.
- **Fotogalerie:** odkaz `Camp.GalleryUrl` s poznámkou; schváleným rodičům se ukáže po akci a je i proměnnou e-mailových
  šablon.
- **Ztráty a nálezy:**
  - `CampLostItem`: fotka, popis, kde se věc našla;
  - vidí je rodiče akce po jejím skončení;
  - rodič klikne „Je to naše“, pořadatel dostane upozornění a věc označí „Vráceno“;
  - mazání 6 měsíců po akci (`DataRetentionService`).
- **MCP:** `get_participation_confirmation` (podepsaný odkaz), `list_lost_items`, `add_lost_item` (bez fotky).
