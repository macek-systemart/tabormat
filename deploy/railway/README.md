# Tabormat na Railway

Šablona Railway pro Tabormat: služba z hotového image `ghcr.io/macek-systemart/tabormat`, databáze PostgreSQL 17 a svazek
`/data`. Údaje o Railway pochází z dokumentace ověřené 11. 12. 2026 (odkazy u jednotlivých bodů). Co dokumentace
nepotvrzuje, je označené „neověřeno“. Limity ostatních hostingů a poskytovatelů pošty shrnuje `docs/HOSTING.md`.

Railway nemá pro službu z image soubor s konfigurací (config as code). `railway.json` a `railway.toml` neznají zdroj
z image, dokumentace je označuje za zastaralé a od 1. 1. 2027 je Railway přestane číst
([Config as Code](https://docs.railway.com/reference/config-as-code)). Šablona se proto skládá v dashboardu podle tohoto
návodu.

## Než začnete: plán Railway kvůli poště

**Tabormat potřebuje plán Pro.** Plány Free, Trial a Hobby mají odchozí SMTP vypnuté. SMTP je jen od plánu Pro a po
přechodu na Pro je potřeba službu znovu nasadit
([Outbound Networking](https://docs.railway.com/reference/outbound-networking)). Tabormat posílá poštu jen přes SMTP,
takže na nižším plánu selže už ověření SMTP v průvodci `/setup`. Pro stojí 20 USD měsíčně a obsahuje spotřebu za 20 USD
([Pricing](https://railway.com/pricing)). Jestli je na Hobby zablokovaný i port 2525: neověřeno.

## Co šablona obsahuje

| Služba | Zdroj | Nastavení |
|---|---|---|
| `Tabormat` | image `ghcr.io/macek-systemart/tabormat:<x.y.z>` (plná verze, např. `1.0.0`) | svazek na `/data`, veřejná doména, healthcheck `/health`, proměnné níže, Auto Updates |
| `Postgres` | databáze PostgreSQL z dashboardu, image `ghcr.io/railwayapp-templates/postgres-ssl:17` | beze změn proměnných |

**PostgreSQL musí být hlavní verze 17.** Image Tabormatu obsahuje `pg_dump` 17 a záloha z aplikace potřebuje `pg_dump` stejné
nebo vyšší verze než server. Railway staví databázi z vlastního image s TLS na základě oficiálního `postgres`
([PostgreSQL](https://docs.railway.com/databases/postgresql)). Kterou hlavní verzi nasadí bez zásahu, dokumentace neuvádí
(neověřeno), proto šablona nastaví značku `17` (existuje v `ghcr.io/railwayapp-templates/postgres-ssl`, ověřeno 11. 12. 2026).
Podle dokumentace Railway ale databázi se změněným image, příkazem startu nebo proměnnými spravuje uživatel sám
([PostgreSQL](https://docs.railway.com/databases/postgresql)); jestli to platí i pro jinou značku téhož image Railway:
neověřeno, při založení šablony zkontrolovat.

### Proměnné služby `Tabormat`

| Proměnná | Hodnota | Proč |
|---|---|---|
| `DATABASE_URL` | `${{Postgres.DATABASE_URL}}` | připojení k databázi; aplikace z URL sestaví připojovací řetězec ([odkaz na proměnnou jiné služby](https://docs.railway.com/variables)) |
| `Setup__Token` | `${{secret(32)}}` | token průvodce prvním spuštěním; najdete ho v proměnných služby |
| `JwtSettings__SecretKey` | `${{secret(64)}}` | podpisový klíč přihlášení (aspoň 32 bajtů) |
| `MailSecrets__Key` | `${{secret(43, "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/")}}=` | klíč k heslům pošty, base64 přesně 32 bajtů |
| `PORT` | `8080` | port, na kterém image poslouchá; Railway jinak dosadí vlastní `PORT` a healthcheck by šel na jiný port ([Healthchecks](https://docs.railway.com/deployments/healthchecks)) |
| `RAILWAY_RUN_UID` | `0` | image běží jako uživatel bez rootu a do svazku by nemohl zapisovat ([Volumes](https://docs.railway.com/reference/volumes)) |
| `ForwardedHeaders__KnownNetworks__0` | `0.0.0.0/0` | viz [Adresa návštěvníka](#adresa-návštěvníka) |
| `ForwardedHeaders__KnownNetworks__1` | `::/0` | totéž pro IPv6 |

- **Generované hodnoty:** funkce šablony `secret(length, alphabet)` se vyhodnotí při nasazení šablony a výsledek nahradí
  `${{ … }}`. Výchozí délka je 32 znaků. Dokumentace ukazuje i doplnění textem za funkcí, například
  `${{secret(22, "…+/")}}==` pro base64 ([Create a Template](https://docs.railway.com/templates/create)).
  `MailSecrets__Key` používá stejný postup pro 32 bajtů: 43 náhodných znaků base64 a `=`. Že .NET takový řetězec přečte
  jako 32 bajtů, jsme ověřili na 2 000 náhodných hodnotách.
- **Adresa instance:** `Frontend__BaseUrl` a `PublicUrls__Api` šablona nenastavuje. Aplikace je vezme z proměnné
  `RAILWAY_PUBLIC_DOMAIN`, kterou Railway dává službě s veřejnou doménou
  ([Variables Reference](https://docs.railway.com/reference/variables)), a doplní `https://`. U vlastní domény nastavte
  obě proměnné na `https://vase-domena.cz`. Nastavená hodnota má přednost.
- **Pošta:** posílá ji SMTP organizace z průvodce `/setup`. Záložní SMTP instance (`Smtp__Host`) šablona nenastavuje;
  kdo ho doplní, musí nastavit i `Smtp__FromEmail`, jinak aplikace nenastartuje. Ostatní volitelné proměnné (zálohy,
  kontrola verze, AI asistent) popisuje `docs/ARCHITECTURE.md` §9.
- **Proměnné, které nenastavujte:** `ConnectionStrings__tabormatdb` by přebil `DATABASE_URL`. `ASPNETCORE_URLS` by přebil
  port 8080 z image.

### Svazek, síť a healthcheck

- **Svazek** na službě `Tabormat`, cesta `/data`: nahrané soubory, `secrets.json`, setup token a zálohy z aplikace.
  Služba smí mít jen jeden svazek a nesmí mít repliky. Při novém nasazení nastane krátký výpadek. Svazek nejde zmenšit.
  Velikost je podle plánu: Free a Trial 0,5 GB, Hobby 5 GB. U Pro uvádí stránka svazků 50 GB a stránka plánů až 1 TB
  ([Volumes](https://docs.railway.com/reference/volumes), [Plans](https://docs.railway.com/reference/pricing/plans)).
- **Veřejná síť:** Settings → Networking → Public Networking → Generate Domain, cílový port 8080
  ([Public Networking](https://docs.railway.com/networking/public-networking)). Jestli šablona přenese vygenerovanou doménu
  do nového projektu: neověřeno, při zkušebním nasazení zkontrolovat.
- **Healthcheck:** cesta `/health` (připravenost včetně databáze). Railway ho volá jen při nasazení a čeká nejvýš 300 s
  ([Healthchecks](https://docs.railway.com/deployments/healthchecks)). První start po aktualizaci čeká na migrace databáze.

### Adresa návštěvníka

Tabormat omezuje pokusy o přihlášení podle IP adresy. Za proxy Railway přichází každý požadavek z adresy proxy, takže by
se všichni návštěvníci počítali jako jeden. Šablona proto věří hlavičkám `X-Forwarded-For` a `X-Forwarded-Proto`
z jakékoli adresy (`0.0.0.0/0` a `::/0`). Veřejný provoz vede na službu přes doménu a proxy Railway. Že jiná cesta zvenku
(bez TCP proxy) neexistuje, dokumentace výslovně neříká (neověřeno). Ostatní služby projektu službu vidí v soukromé síti
a hlavičky by mohly podvrhnout. Aplikace bere poslední adresu v `X-Forwarded-For`. Kolik proxy Railway před službou má
a jestli tak aplikace dostane adresu návštěvníka: neověřeno, při zkušebním nasazení zkontrolovat v logu přihlášení.

## Aktualizace (Auto Updates)

Railway umí sám aktualizovat službu z image na Docker Hubu a GHCR
([Image Auto Updates](https://docs.railway.com/deployments/image-auto-updates)):

- Se značkou podle semver (např. `1.0.0`) Railway přepíše značku služby na novější verzi. Vybírá se „jen patch“, nebo
  „minor + patch“. Šablona používá plnou verzi a **minor + patch**. Hlavní verzi (2.0) aktualizujte ručně podle poznámek
  k vydání.
- Okno údržby je v UTC: Weekends, Night (02:00–06:00 UTC), Anytime nebo Custom. Nová verze se může projevit až za několik
  hodin, protože Railway výsledek kontroly ukládá do cache.
- Na plánu Pro Railway před aktualizací zálohuje svazky služby (záloha „Auto Update {image}“). Zálohy databáze se
  zapínají zvlášť funkcí Backups ([PostgreSQL](https://docs.railway.com/databases/postgresql)).
- Neověřeno: jestli Auto Updates vyžadují konkrétní plán a jestli Railway bere dvoudílnou značku `x.y` jako semver.

## Po nasazení

1. Otevřete veřejnou adresu služby a v ní `/setup`.
2. Zadejte setup token z proměnné `Setup__Token` (Variables služby `Tabormat`). Pokud proměnnou smažete, aplikace token
   vygeneruje a vypíše ho do logu nasazení.
3. Průvodce založí organizaci a vlastníka a ověří odesílání pošty. Na plánu nižším než Pro ověření SMTP selže (viz výše).
4. Zapněte zálohy databáze (Backups) a uložte si `MailSecrets__Key` mimo Railway: bez něj nejdou po obnově přečíst
   uložená hesla pošty.

## Založení a zveřejnění šablony (správce projektu)

Šablonu zakládá a zveřejňuje vlastník projektu ve svém účtu Railway. Postup podle
[Create a Template](https://docs.railway.com/templates/create) a
[Publish and Share](https://docs.railway.com/templates/publish-and-share):

1. **Založit šablonu:** Workspace settings → Templates → **New Template** (nebo z hotového projektu: Settings → Generate
   Template from Project → Create Template).
2. **Přidat službu `Tabormat`:** Add New → Docker Image → `ghcr.io/macek-systemart/tabormat:<poslední verze>`. Image musí být
   veřejný (balíček GHCR zveřejněný). Pravým tlačítkem → Attach Volume, cesta `/data`. V nastavení služby Public
   Networking s portem 8080, Healthcheck Path `/health` a Auto Updates „minor + patch“.
3. **Přidat databázi:** Add New → Database → PostgreSQL, v nastavení služby image `ghcr.io/railwayapp-templates/postgres-ssl:17`.
4. **Proměnné** služby `Tabormat` podle tabulky výše. U `DATABASE_URL` použít odkaz na proměnnou, ne opsanou hodnotu.
5. **Vytvořit šablonu** a zkopírovat její adresu. Zkušebně z ní nasadit do nového projektu a projít „Po nasazení“:
   start, `/health`, průvodce `/setup` včetně odeslání ověřovacího kódu a nahrání souboru (zápis do `/data`).
6. **Zveřejnit:** Publish u šablony (Workspace settings → Templates) a vyplnit formulář. Do marketplace se dostane jen
   zveřejněná šablona; nárok na podíl z útraty uživatelů šablony má jen ta
   ([Kickbacks](https://docs.railway.com/templates/kickbacks)).
7. **Tlačítko „Deploy on Railway“** do README a na web:

   ```markdown
   [![Deploy on Railway](https://railway.com/button.svg)](https://railway.com/new/template/<KÓD_ŠABLONY>?utm_medium=integration&utm_source=button&utm_campaign=tabormat)
   ```

Po vydání nové hlavní verze aktualizujte značku image v šabloně. Nová nasazení jinak startují na staré verzi a Auto
Updates je posune jen v rámci hlavní verze.
