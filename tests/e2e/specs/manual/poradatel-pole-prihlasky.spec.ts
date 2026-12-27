import { test, type Page } from '@playwright/test';
import { addDraftQuestion, applicationField, nextCampStep, setFieldMode } from '../../support/campForm';
import { shot } from '../../support/manual';
import { blur, EVENTS, sampleOrganizer } from '../../support/manualOrganizer';
import { isoDate } from '../../support/ui';

const DAY = 864e5;

/** Průvodce založením akce na kroku „Přihláška“; akce nevznikne, nic se neuloží. */
async function openApplicationStep(page: Page) {
  await page.getByLabel(/^Název tábora/).fill('Jarní tábor „Za humny“');
  await nextCampStep(page, 'Termíny a logistika');
  await page.getByLabel(/^Datum zahájení/).fill(isoDate(new Date(Date.now() + 60 * DAY)));
  await page.getByLabel(/^Datum ukončení/).fill(isoDate(new Date(Date.now() + 64 * DAY)));
  await page.getByLabel(/^Místo konání/).fill('Tábořiště U Tří buků, Vysočina');
  await nextCampStep(page, 'Publikum a kapacita');
  await nextCampStep(page, 'Přihláška');
  await page.setViewportSize({ width: 1440, height: 1300 });
}

test('pole přihlášky v průvodci: režimy polí', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open('/organizer/camps/create');
  await openApplicationStep(page);
  const part = (key: string) => page.locator('[data-application-fields] > *', { has: applicationField(page, key) });

  await shot(page, 'poradatel-akce-souhlasy', { of: page.locator('[data-camp-consents]') });
  await shot(page, 'poradatel-pole-dite', { of: part('child.firstName'), mark: page.locator('[data-field-mode="child.insurance"]') });
  await shot(page, 'poradatel-pole-zastupci', { of: part('guardian1') });
  await setFieldMode(page, 'guardian1', 'Skryté');
  await blur(page);
  await shot(page, 'poradatel-pole-skryte', { of: part('guardian1'), mark: applicationField(page, 'guardian1').locator('> div').first() });
});

test('vlastní pole v průvodci', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open('/organizer/camps/create');
  await openApplicationStep(page);
  const drafts = page.locator('[data-custom-field-drafts]');
  const dialog = page.locator('[data-field-modal]');

  await shot(page, 'poradatel-pole-pridat', { of: drafts, mark: drafts.locator('[data-add-field]') });

  await drafts.locator('[data-add-field]').click();
  await dialog.locator('[data-field-type-select]').selectOption('Select');
  await dialog.getByLabel(/^Název pole/).fill('Velikost trička');
  await dialog.getByText('Povinné pole', { exact: true }).click();
  for (const option of ['S', 'M', 'L']) {
    await dialog.locator('[data-add-option]').click();
    await dialog.getByPlaceholder('Hodnota...').last().fill(option);
  }
  await blur(page);
  await shot(page, 'poradatel-pole-dialog', { of: dialog.locator('> div'), mark: dialog.locator('[data-validation="select"]') });
  await dialog.locator('[data-save-field]').click();

  await drafts.locator('[data-add-field]').click();
  await dialog.locator('[data-field-type-select]').selectOption('LongText');
  await dialog.getByLabel(/^Název pole/).fill('Alergie na jídlo');
  await dialog.getByLabel(/^Nápověda/).fill('Co má kuchyň vynechat.');
  await blur(page);
  await shot(page, 'poradatel-pole-citlive', { of: dialog.locator('> div'), mark: dialog.locator('label', { has: page.locator('[data-sensitive-toggle]') }) });
  await dialog.locator('[data-save-field]').click();

  await addDraftQuestion(page, { type: 'Checkbox', label: 'Umí plavat' });
  await shot(page, 'poradatel-pole-seznam', { of: drafts });
});

test('vlastní pole hotové akce', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open(await demo.camp(EVENTS.summer, '/custom-fields'));
  await shot(page, 'poradatel-pole-hotova-akce');
});
