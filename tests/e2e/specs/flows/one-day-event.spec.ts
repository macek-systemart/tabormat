import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';
import { captureDownload, isoDate, toast } from '../../support/ui';

// D-051 (B-063): jednodenní akce. Konec smí být v den začátku u všech typů akce, jen ne před ním (UI i server).
// Pořadatel ji založí průvodcem, otevře registraci, rodič ji najde v katalogu filtrem na ten den a plakát se stáhne.

/** Pole filtrů katalogu reagují na `change`, tedy až po opuštění pole. */
async function setFilter(page: Page, label: string, value: string) {
  const input = page.getByLabel(label, { exact: true });
  await input.fill(value);
  await input.blur();
  await waitForAppReady(page);
}

function registrationSwitch(page: Page) {
  return page.getByRole('switch', { name: 'Registrace' });
}

test.describe('jednodenní akce', () => {
  test('průvodce přijme konec v den začátku (konec před začátkem odmítne), akce jde do katalogu i na plakát', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const name = api.e2eName('Jednodenní výlet');
    const day = new Date(Date.now() + 50 * 864e5);
    const dayBefore = new Date(day.getTime() - 864e5);

    await useSession(page, org);
    await page.goto('/organizer/dashboard');
    await waitForAppReady(page);
    await page.getByRole('navigation', { name: 'Hlavní navigace' }).getByRole('link', { name: 'Tábory' }).click();
    await waitForAppReady(page);
    await page.getByRole('link', { name: /Vytvořit nový tábor/ }).click();
    await expect(page).toHaveURL(/\/organizer\/camps\/create$/);
    await waitForAppReady(page);

    // Krok 1 – název a typ „Jiná akce“ (popisky se pak skloňují jako „akce“).
    await expect(page.getByRole('heading', { name: 'Základní informace' })).toBeVisible();
    await page.getByLabel(/^Název tábora/).fill(name);
    await page.getByLabel(/^Typ akce/).selectOption('Other');
    await expect(page.getByLabel(/^Název akce/)).toHaveValue(name);
    await page.getByRole('button', { name: 'Další' }).click();

    // Krok 2 – konec před začátkem průvodce odmítne, konec v den začátku přijme.
    await expect(page.getByRole('heading', { name: 'Termíny a logistika' })).toBeVisible();
    await page.getByLabel(/^Datum zahájení/).fill(isoDate(day));
    await page.getByLabel(/^Datum ukončení/).fill(isoDate(dayBefore));
    await page.getByLabel(/^Místo konání/).fill('Brno, Lužánky');
    await page.getByRole('button', { name: 'Další' }).click();
    await expect(page.getByText('Datum ukončení nesmí být před datem zahájení')).toBeVisible();
    await page.getByLabel(/^Datum ukončení/).fill(isoDate(day));
    await page.getByRole('button', { name: 'Další' }).click();

    // Krok 3 – kapacita.
    await expect(page.getByRole('heading', { name: 'Publikum a kapacita' })).toBeVisible();
    await page.getByLabel(/^Kapacita/).fill('20');
    await page.getByLabel(/^Kapacita/).press('Tab');
    await page.getByRole('button', { name: 'Další' }).click();

    // Krok 4 – cena a vytvoření.
    await expect(page.getByRole('heading', { level: 1, name: 'Cena', exact: true })).toBeVisible();
    await page.getByLabel(/^Cena/).fill('250');
    await page.getByLabel(/^Cena/).press('Tab');
    await page.getByRole('button', { name: 'Vytvořit akci', exact: true }).click();

    await expect(page).toHaveURL(/\/organizer\/camps\/[0-9a-f-]{36}$/);
    await expect(toast(page, 'Akce vytvořena')).toBeVisible();
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name })).toBeVisible();
    const campId = page.url().split('/').pop()!;

    // Uložená akce začíná i končí týž den.
    const camp = await (await api.call(request, 'GET', `/api/camps/${campId}`, { session: org })).json();
    expect(camp.eventType).toBe(api.EventType.Other);
    expect(String(camp.startDate).slice(0, 10)).toBe(isoDate(day));
    expect(String(camp.endDate).slice(0, 10)).toBe(isoDate(day));

    // Otevření registrace přepínačem.
    await page.locator('label').filter({ has: registrationSwitch(page) }).click();
    await expect(toast(page, 'Registrace otevřena')).toBeVisible();
    await expect(registrationSwitch(page)).toBeChecked();

    // Plakát jednodenní akce se stáhne jako PDF (text plakátu ověřují unit testy generátoru).
    const poster = await captureDownload(page, `/api/camps/${campId}/poster`, () => page.getByRole('button', { name: /Stáhnout plakát/ }).click());
    expect(poster.contentType).toContain('application/pdf');
    expect(poster.body.subarray(0, 5).toString('latin1')).toBe('%PDF-');

    // Rodič ji v katalogu najde filtrem termínu „od“ = „do“ = den akce; filtr od následujícího dne ji nenabídne.
    const parent = await api.registerParent(request);
    await useSession(page, parent);
    await page.goto('/parent/camps');
    await waitForAppReady(page);
    // D-092: katalog s otevřenou akcí typu „Jiná akce“ se jmenuje „akce“ (sám nebo se tábory), ne „tábory“.
    await expect(page.getByRole('heading', { level: 1, name: 'Katalog akcí' })).toBeVisible();
    await page.getByRole('textbox', { name: 'Hledat akce...' }).fill(name);
    const card = page.locator(`[data-camp-id="${campId}"]`);
    await expect(card).toBeVisible();
    await setFilter(page, 'Termín od', isoDate(day));
    await setFilter(page, 'Termín do', isoDate(day));
    await expect(card).toBeVisible();
    await setFilter(page, 'Termín do', '');
    await setFilter(page, 'Termín od', isoDate(new Date(day.getTime() + 864e5)));
    await expect(card).toHaveCount(0);

    // Otevřená akce typu „Jiná akce“ mění pojmenování katalogu (a smazaná se do kontextu nepočítá) pro ostatní testy
    // sdíleného stacku (D-092), proto po ověření zmizí.
    await api.call(request, 'DELETE', `/api/camps/${campId}`, { session: org, expectStatus: 204 });
    problems.assertClean();
  });
});
