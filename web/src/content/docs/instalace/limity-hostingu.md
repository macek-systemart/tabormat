---
title: Limity hostingů a pošty
description: Na co Tabormat narazí u Railway, Renderu, poskytovatelů VPS a poštovních služeb – blokované porty SMTP, plány, disky a přihlášení heslem.
---

Limity hostingů a poskytovatelů pošty, na které Tabormat při instalaci narazí. Údaje pocházejí ze stránek
poskytovatelů ověřených 11. 12. 2026 (odkaz u každého bodu). Poskytovatelé je mění, před rozhodnutím je zkontrolujte.
Co primární zdroj nepotvrdil, je označené „neověřeno“.

## Co Tabormat potřebuje

- **Kontejner** z image `ghcr.io/macek-systemart/tabormat` (linux/amd64 a linux/arm64), port 8080, kontrola zdraví `/health`.
- **PostgreSQL 17.** Zálohy z aplikace volají `pg_dump` 17, který potřebuje server stejné nebo nižší hlavní verze.
- **Trvalé úložiště `/data`:** nahrané soubory, vygenerované klíče (`secrets.json`), setup token a zálohy. Bez něj se
  po restartu ztratí soubory i klíč k heslům pošty.
- **Odchozí SMTP** k poštovnímu serveru pořadatele (porty 465 nebo 587, případně 2525). Tabormat posílá poštu jen přes
  SMTP s přihlášením jménem a heslem. Na portu 465 používá TLS od začátku spojení (implicitní TLS), na ostatních
  portech STARTTLS.
- **Stálý běh.** Pošta z fronty a stahování schránek běží na pozadí; služba, která bez provozu usne, je nevyřídí.

## Přehled

| Kde | Pošta (SMTP) | Úložiště `/data` | Poznámka |
|---|---|---|---|
| [Vlastní server (VPS)](/instalace/vps/) | podle poskytovatele, viz [VPS](#vps-vlastní-server) | disk serveru | nejlevnější; DNS a porty 80/443 |
| [Railway](/instalace/railway/), plán Pro | ano | svazek | Free, Trial a Hobby mají SMTP vypnuté |
| [Render](/instalace/render/), placené plány | ano (465, 587) | placený disk | Free usíná, nemá disk a blokuje 465 a 587 |

## Railway

- **SMTP je jen na plánu Pro a vyšším.** Free, Trial a Hobby mají SMTP vypnuté „to prevent spam and abuse“ a doporučují
  e-mailové služby přes HTTPS API, které Tabormat neumí. Po přechodu na Pro je potřeba službu znovu nasadit.
  ([Outbound Networking](https://docs.railway.com/reference/outbound-networking)) Jestli je na Hobby zablokovaný
  i port 2525: neověřeno.
- **Ceny** ([Pricing](https://railway.com/pricing), [Plans](https://docs.railway.com/reference/pricing/plans)): Hobby
  5 USD měsíčně (spotřeba 5 USD v ceně), Pro 20 USD měsíčně (spotřeba 20 USD v ceně), svazek 0,15 USD za GB a měsíc.
- **Svazek:** jeden na službu, bez replik, při novém nasazení krátký výpadek, nejde zmenšit. Velikost: Free a Trial
  0,5 GB, Hobby 5 GB. Pro: stránka svazků uvádí 50 GB, stránka plánů až 1 TB
  ([Volumes](https://docs.railway.com/reference/volumes)).
- **Free plán:** kontejnerové služby usnou po 5–10 minutách bez odchozího provozu a nejdou na nich vlastní domény
  ([Free Trial](https://docs.railway.com/reference/pricing/free-trial)).
- **PostgreSQL** běží z image Railway s TLS na základě oficiálního `postgres`. Zálohy se zapínají funkcí Backups
  ([PostgreSQL](https://docs.railway.com/databases/postgresql)).
- **Auto Updates** aktualizují službu z image na Docker Hubu a GHCR podle semver (jen patch, nebo minor + patch)
  v okně údržby v UTC. Na plánu Pro se před aktualizací zálohují svazky služby
  ([Image Auto Updates](https://docs.railway.com/deployments/image-auto-updates)). Jestli Auto Updates vyžadují
  konkrétní plán: neověřeno.

## Render

- **Free nestačí** ([Free](https://render.com/docs/free)): služba usne po 15 minutách bez příchozího provozu, nemá
  trvalý disk a odchozí porty 25, 465 a 587 jsou zablokované. Databáze Free vyprší 30 dní po vytvoření a nemá zálohy.
  Port 25 je zablokovaný u všech služeb, i placených. Jestli je na Free otevřený port 2525: neověřeno.
- **Nejlevnější použitelná sestava** ([Pricing](https://render.com/pricing)): služba `0.5c-512mb` 7 USD, disk 0,25 USD
  za GB a měsíc (10 GB = 2,50 USD) a databáze `0.1c-256mb` 6 USD s úložištěm 0,30 USD za GB (5 GB = 1,50 USD), zhruba
  17 USD měsíčně (stejně to odhadl Render při nasazení 16. 12. 2026). Bez `diskSizeGB` založí Render databázi s 15 GB.
  Prázdná instance zabrala zhruba 250 MB z 512 MB paměti, přihlášení trvalo 2 až 4 sekundy; běžný provoz: neověřeno.
- **Adresa návštěvníka:** před službou stojí Cloudflare, poslední adresa v `X-Forwarded-For` patří jemu a adresa
  návštěvníka je předposlední. Blueprint proto nastavuje `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`; bez toho by limit
  přihlášení sdíleli všichni za stejným uzlem Cloudflare (ověřeno nasazením 16. 12. 2026).
- **Odchozí pošta:** z placené služby jsou otevřené porty 465, 587 a 993 (ověřeno nasazením 16. 12. 2026).
- **Disk** ([Disks](https://render.com/docs/disks)): jen pro placené služby; služba s diskem nejde škálovat na víc
  instancí a nasazuje se s krátkým výpadkem; disk nejde zmenšit; snímek vzniká jednou za 24 hodin a drží se 7 dní.
- **Aktualizace:** služba z image se po vydání nové verze sama nenasadí. Nasazení spustí „Manual Deploy“ nebo
  [deploy hook](https://render.com/docs/deploy-hooks) (GET nebo POST na tajnou URL, parametr `imgURL` vybere značku).
  URL hooku je tajemství, při úniku ji vygenerujte znovu („Regenerate hook“).
- **Zálohy databáze** ([PostgreSQL Backups](https://render.com/docs/postgresql-backups)): obnova k bodu v čase 3 dny
  (Hobby) nebo 7 dní (Pro), logické exporty se drží 7 dní.

## VPS (vlastní server)

Instalace z [`deploy/compose`](/instalace/vps/) (Tabormat, PostgreSQL 17 a Caddy) potřebuje na serveru Docker, doménu s DNS záznamy A/AAAA na
server **ještě před prvním startem** a zvenku otevřené porty 80, 443 a 443/udp (certifikát Let's Encrypt získává Caddy
přes port 80 nebo 443, [Automatic HTTPS](https://caddyserver.com/docs/automatic-https)). Svazek s daty Caddy (certifikáty
a klíče) je trvalý, ne mezipaměť ([Caddy na Docker Hubu](https://hub.docker.com/_/caddy)).

Odchozí pošta podle poskytovatele:

| Poskytovatel | Zablokované | Odblokování | Zdroj |
|---|---|---|---|
| Hetzner Cloud | 25 a 465 (celý účet) | žádost „limit request“ po měsíci u Hetzneru a zaplacení první faktury, posuzuje se jednotlivě; **587 otevřený** | [FAQ](https://docs.hetzner.com/cloud/servers/faq/) |
| Oracle Cloud | 25 (tenancy založené po 23. 6. 2021) | žádost o výjimku „service limits request“; jestli ji může podat účet Always Free: neověřeno; že 465 a 587 nejsou blokované: neověřeno | [release note](https://docs.oracle.com/iaas/releasenotes/changes/f7e95770-9844-43db-916c-6ccbaf2cfe24) |
| DigitalOcean | 25, 465 a 587 na Dropletech | postup stránka neuvádí, doporučuje e-mailovou službu třetí strany; že je otevřený 2525: neověřeno | [Why is SMTP blocked](https://docs.digitalocean.com/support/why-is-smtp-blocked/) |

**Pozor na Seznam na novém Hetzneru:** Seznam nabízí SMTP jen na portu 465 (viz níže) a nový účet Hetzner má port 465
zablokovaný. Pošta ze Seznamu tam nepůjde, dokud Hetzner port neodblokuje. DigitalOcean pro Tabormat nedoporučujeme.

## Poštovní služby

Tabormat se k poště přihlašuje jménem a heslem (SMTP pro odesílání, IMAP nebo POP3 pro schránku). Přihlášení přes
OAuth neumí.

| Služba | Funguje s Tabormatem | Podmínka |
|---|---|---|
| Seznam.cz (Email.cz, Email Profi) | ano | SMTP `smtp.seznam.cz:465` (SSL/TLS), IMAP `imap.seznam.cz:993`; s dvoufázovým ověřením „Heslo pro aplikace“ |
| Gmail | ano, s heslem aplikace | dvoufázové ověření; změna hesla účtu hesla aplikací zruší |
| Google Workspace | obvykle ne, záleží na správci | heslo aplikace s dvoufázovým ověřením a pro schránku povolený IMAP |
| Microsoft 365 (Exchange Online) | odesílání jen výjimečně, schránka ne | SMTP AUTH zapnuté správcem a bez security defaults; od konce prosince 2026 ve výchozím stavu vypnuté |
| Outlook.com, Hotmail | ne | přihlášení heslem nefunguje od 16. 9. 2024 |

- **Seznam** ([poštovní programy](https://o-seznam.cz/napoveda/email/mohlo-by-se-hodit/postovni-programy-a-aplikace/),
  [dvoufázové ověření](https://o-seznam.cz/napoveda/ucet/en/dvoufazove-overeni/postovni-programy/)): SMTP
  `smtp.seznam.cz` port 465 se SSL/TLS a přihlášením, IMAP `imap.seznam.cz` port 993, POP3 `pop3.seznam.cz` port 995;
  u Email Profi je uživatelské jméno celá adresa. S dvoufázovým ověřením je potřeba „Heslo pro aplikace“ (Účet →
  Zabezpečení účtu → Dvoufázové ověření → Heslo pro aplikace); po vypnutí dvoufázového ověření přestane platit. Port
  587 stránka neuvádí. Limity odesílání: neověřeno.
- **Google** ([hesla aplikací](https://support.google.com/accounts/answer/185833?hl=en),
  [Gmail a aplikace třetích stran](https://support.google.com/mail/answer/7126229?hl=en)): přihlášení samotným heslem
  skončilo, výjimkou jsou hesla aplikací. Heslo aplikace jde vytvořit jen se zapnutým dvoufázovým ověřením a chybí
  u účtů s Advanced Protection, s dvoufázovým ověřením jen přes bezpečnostní klíče a u účtů „work, school, or other
  organization“. **Při změně hesla Google účtu Google hesla aplikací zruší** a pošta Tabormatu přestane fungovat, dokud
  pořadatel v nastavení pošty nezadá nové. Google Workspace přijme jen OAuth, nebo heslo aplikace s dvoufázovým ověřením
  ([poštovní programy](https://knowledge.workspace.google.com/admin/sync/set-up-gmail-with-a-third-party-email-client)), a správce musí
  [povolit IMAP](https://knowledge.workspace.google.com/admin/sync/recommendations-for-setting-up-imap) i programům bez OAuth. Jestli hesla
  aplikací může zakázat správce: neověřeno (Workspace k 17. 12. 2026).
- **Microsoft 365** ([konec basic auth](https://learn.microsoft.com/en-us/exchange/clients-and-mobile-in-exchange-online/deprecation-of-basic-authentication-exchange-online),
  [SMTP AUTH](https://techcommunity.microsoft.com/blog/exchange/updated-exchange-online-smtp-auth-basic-authentication-deprecation-timeline/4489835),
  [security defaults](https://learn.microsoft.com/en-us/entra/fundamentals/security-defaults)): IMAP a POP3 s heslem
  jsou vypnuté ve všech tenantech a znovu je nezapne nikdo, takže schránku Tabormat nepřipojí. SMTP AUTH s heslem
  funguje jen tam, kde ho správce zapnul a tenant nemá security defaults (ty starší ověřování blokují). Na konci prosince
  2026 se u existujících tenantů ve výchozím stavu vypne (správce ho může znovu zapnout), nové tenanty ho nemají
  a konečné datum odstranění Microsoft oznámí ve 2. pololetí 2027.
- **Outlook.com a Hotmail** ([oznámení](https://support.microsoft.com/en-us/topic/c5d65390-9676-4763-b41f-d7986499a90d)):
  od 16. 9. 2024 basic auth (IMAP, POP, SMTP) u žádného účtu nefunguje.
