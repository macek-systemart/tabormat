## Co a proč

<!-- Stručně, co změna dělá a proč. Odkaz na issue: Closes #… -->

## Jak je to ověřené

<!-- Které testy jste přidali nebo upravili a co jste spustili. -->

- [ ] Nová logika má test, oprava chyby začíná testem, který ji reprodukuje; žádný test není vypnutý ani oslabený.
- [ ] `bash tools/gate.sh step` je zelené.
- [ ] `bash tools/gate.sh changed` je zelené (případně s `--it` nebo `--e2e` pro to, co výběr nepozná).

## Kontrolní seznam

- [ ] Nový endpoint má řádek v `AuthzMatrix.Rows`, nová stránka záznam v `tests/e2e/routes.ts` a e2e test.
- [ ] Autorizace je na serveru (policy a vlastnictví ve službě), ne jen ve frontendu.
- [ ] Změna funkce upravila svůj řádek v `docs/FEATURES.md`, nové trvalé pravidlo je v `docs/DECISIONS.md`, hotová položka zmizela z `docs/BACKLOG.md`.
- [ ] Texty v aplikaci jsou česky, commity anglicky podle Conventional Commits.
- [ ] Žádné osobní údaje dětí (rodné číslo, zdravotní údaje, dokumenty) v logu, URL, testech, dokumentaci ani v nástrojích AI asistenta.
- [ ] Žádné klíče, hesla ani `.env`; snímky obrazovky jen se smyšlenými daty.
- [ ] Změna databáze je dopředná migrace (rušící jen v hlavní verzi se zálohou a testem).
