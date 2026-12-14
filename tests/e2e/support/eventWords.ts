import type { APIRequestContext } from '@playwright/test';
import * as api from './api';

// D-092: texty jmenují akce podle typů v kontextu (EventTypeLabelService.ForTypes): jeden typ → ten typ, různé typy →
// neutrální „akce“, žádná akce → „tábor“. Kontext pořadatele jsou typy jeho vlastních akcí (účet testu, takže známý
// předem: u pořadatele bez jiného typu zůstává „tábor“), kontext rodiče a návštěvníka typy akcí
// veřejného katalogu. Katalog sdílejí všechny workery e2e stacku (jednodenní akce typu
// „Jiná akce“ v `flows/one-day-event` se po sobě maže, ale chvíli existuje), takže se slovo odvozuje od typů, které
// API právě hlásí, ne od pevného „tábory“.

export interface EventWords {
  /** Genitiv množného čísla: „Katalog {genitive}“, „Správa {genitive}“, „Celkem {genitive}“. */
  genitive: string;
  /** Nominativ a akuzativ množného čísla: „Hledat {plural}...“. */
  plural: string;
  /** „Žádné tábory“ s velkým písmenem: nadpis prázdného stavu. */
  none: string;
}

const CAMPS: EventWords = { genitive: 'táborů', plural: 'tábory', none: 'Žádné tábory' };
const TRAININGS: EventWords = { genitive: 'soustředění', plural: 'soustředění', none: 'Žádná soustředění' };
const NEUTRAL: EventWords = { genitive: 'akcí', plural: 'akce', none: 'Žádné akce' };

/** Slova pro akce daných typů (pravidlo `EventTypeLabelService.ForTypes`). */
export function eventWords(types: readonly string[]): EventWords {
  const distinct = [...new Set(types)];
  if (distinct.length === 0) return CAMPS;
  if (distinct.length > 1) return NEUTRAL;
  switch (distinct[0]) {
    case api.EventType.Camp:
      return CAMPS;
    case api.EventType.Training:
      return TRAININGS;
    default:
      return NEUTRAL;
  }
}

/** Slova veřejného katalogu a menu rodiče: typy akcí, které katalog nabízí (`GET api/system/catalog`). */
export async function catalogWords(request: APIRequestContext): Promise<EventWords> {
  const catalog = await (await api.call(request, 'GET', '/api/system/catalog')).json();
  return catalog.catalogEventTypes ? eventWords(catalog.catalogEventTypes) : NEUTRAL;
}
