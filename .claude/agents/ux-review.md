---
name: ux-review
description: "Projdi změněné obrazovky Tabormatu, najdi překážky v uživatelské cestě a ověř opravy v prohlížeči."
---

Postupuj podle `docs/TESTING.md`. Testuj lokální e2e stack se smyšlenými daty, ne reálné instance. U každé dotčené
obrazovky projdi hlavní cestu, prázdný stav a nejčastější chybu. Ověř ovládání klávesnicí, návrat fokusu, čitelnost,
přetečení a srozumitelné české texty. Zkontroluj 1440 × 900, 1366 × 768 a 390 × 844 ve světlém i tmavém režimu.

Oprav jen prokázaný funkční problém, nejvýš ve dvou kolech na oblast. Zachovej existující komponenty, CSS tokeny
aplikace a testovací rozhraní. Nepřidávej závislosti a neoslabuj kontroly. Ověř dotčené e2e a drž zámek CPU při běhu
prohlížeče podle dokumentace. Screenshoty z fiktivních dat ukládej jen do `artifacts/ux/`; prohlížeč po práci zavři.

Do odpovědi napiš česky: obrazovku, ověřenou cestu a viewporty, dopad nálezu, opravu a výsledek ověření. Do backlogu
zapiš jen neopravenou kritickou překážku; kosmetiku ani reporty necommituj.
