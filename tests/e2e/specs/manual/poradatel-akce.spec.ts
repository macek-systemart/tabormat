import { expect, test } from '@playwright/test';
import { nextCampStep } from '../../support/campForm';
import { shot } from '../../support/manual';
import { blur, EVENTS, sampleOrganizer, trialOrganizer } from '../../support/manualOrganizer';
import { isoDate } from '../../support/ui';

test('seznam akcí', async ({ page, request }) => {
  await sampleOrganizer(page, request);
  await shot(page, 'poradatel-akce-seznam', { mark: page.getByRole('link', { name: /Vytvořit novou akci/ }) });
});

test('průvodce založením akce', async ({ page, request }) => {
  const demo = await trialOrganizer(page, request);
  const year = new Date().getFullYear() + 1;
  await demo.open('/organizer/camps/create');
  await page.setViewportSize({ width: 1200, height: 1000 });
  const next = page.locator('[data-wizard-next]');

  await page.getByLabel(/^Název tábora/).fill('Jarní tábor „Za humny“');
  await page.getByLabel(/^Popis/).fill('Pět dní her a výprav v okolí tábořiště. Spíme v chatkách, vaříme společně a večer sedíme u ohně.');
  await blur(page);
  await shot(page, 'poradatel-akce-krok-zaklad', { mark: next });

  await nextCampStep(page, 'Termíny a logistika');
  await page.getByLabel(/^Datum zahájení/).fill(isoDate(new Date(Date.UTC(year, 4, 3))));
  await page.getByLabel(/^Datum ukončení/).fill(isoDate(new Date(Date.UTC(year, 4, 7))));
  await page.getByLabel(/^Místo konání/).fill('Tábořiště U Tří buků, Vysočina');
  await blur(page);
  await shot(page, 'poradatel-akce-krok-termin', { mark: page.locator('[data-registration-schedule-fields]') });

  await nextCampStep(page, 'Publikum a kapacita');
  await page.getByLabel(/^Kapacita/).fill('24');
  await blur(page);
  await shot(page, 'poradatel-akce-krok-kapacita', { mark: page.locator('[data-allow-waitlist]') });

  await nextCampStep(page, 'Přihláška');
  await page.evaluate(() => window.scrollTo(0, 0));
  await shot(page, 'poradatel-akce-krok-prihlaska');

  await nextCampStep(page, 'Cena');
  await page.getByLabel(/^Cena/).fill('3200');
  await blur(page);
  const create = page.getByRole('button', { name: 'Vytvořit tábor', exact: true });
  await page.setViewportSize({ width: 1200, height: 750 });
  await shot(page, 'poradatel-akce-krok-cena', { mark: create });

  await create.click();
  await expect(page).toHaveURL(/\/organizer\/camps\/[0-9a-f-]{36}$/);
  await shot(page, 'poradatel-akce-vytvorena', { mark: page.locator('[data-registration-state]') });
});

test('úprava a smazání akce', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open(await demo.camp(EVENTS.prepared, '/edit'));
  await shot(page, 'poradatel-akce-uprava', { mark: page.locator('[data-save-any-step]') });
  await page.locator('[data-delete-camp]:visible').click();
  await shot(page, 'poradatel-akce-smazani', { of: page.locator('[data-modal-panel]') });
});
