import { expect, test } from '@playwright/test';
import { minimalPdf } from '../../support/api';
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

test('akce: výběr titulní fotky a vlastního plakátu', async ({ page, request }) => {
  const demo = await trialOrganizer(page, request);
  await demo.open('/organizer/camps/create');
  const canvas = await page.context().newPage();
  try {
    await canvas.setViewportSize({ width: 640, height: 360 });
    const picture = async (name: string, sky: string, land: string, scene: string) => {
      await canvas.setContent(`<body style="margin:0"><svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 640 360">
        <rect width="640" height="360" fill="${sky}"/><circle cx="462" cy="109" r="58" fill="#ffdf8d"/>
        <path d="M0 235L155 100L258 190L383 64L640 255V360H0Z" fill="#486b73"/>
        <path d="M0 235Q128 185 300 237T640 215V360H0Z" fill="${land}"/>${scene}</svg>`);
      return { name, mimeType: 'image/png', buffer: await canvas.screenshot() };
    };
    await page.locator('#camp-photos').setInputFiles([
      await picture('tabor.png', '#a8dcea', '#577a41', '<path d="M92 310L215 143L338 310Z" fill="#ed9946"/><path d="M152 310L215 199L278 310Z" fill="#4d3e2d"/>'),
      await picture('rybnik.png', '#f7c38c', '#358293', '<path d="M285 251H455L420 286H317Z" fill="#8c4436"/><path d="M375 244V106L301 244Z" fill="#fff7de"/>'),
    ]);
  } finally {
    await canvas.close();
  }
  await expect(page.locator('[data-gallery-photo]')).toHaveCount(2);
  await page.locator('#camp-poster').setInputFiles({ name: 'Jarní tábor.pdf', mimeType: 'application/pdf', buffer: minimalPdf('Tabor') });
  await expect(page.locator('[data-custom-poster]')).toContainText('Jarní tábor.pdf');
  await shot(page, 'poradatel-akce-galerie', { of: page.locator('[data-camp-media]'), mark: page.getByRole('button', { name: 'Nastavit jako titulní' }) });
});

test('úprava a smazání akce', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open(await demo.camp(EVENTS.prepared, '/edit'));
  await shot(page, 'poradatel-akce-uprava', { mark: page.locator('[data-save-any-step]') });
  await page.locator('[data-delete-camp]:visible').click();
  await shot(page, 'poradatel-akce-smazani', { of: page.locator('[data-modal-panel]') });
});
