import { expect, test, type Page } from '@playwright/test';
import { call, createCamp, minimalPdf, openRegistration, registerOrganizer, setConsentTexts, setPrivacyPolicy } from '../../support/api';
import { E2E } from '../../support/env';
import { shot } from '../../support/manual';
import { onPicture, openMain, SAMPLE } from '../../support/manualMain';
import { blur } from '../../support/manualOrganizer';
import { parentDemo } from '../../support/manualParent';

const next = (page: Page) => page.locator('[data-wizard-next]');

// Registraci demo nedovolí, první krok je proto z hlavní instance.
test('přihláška: účet rodiče', async ({ page, request }) => {
  const organizer = await registerOrganizer(request, { organizationName: SAMPLE.organization });
  await setPrivacyPolicy(request, organizer);
  await setConsentTexts(request, organizer);
  const day = (days: number) => new Date(Date.now() + days * 864e5).toISOString().slice(0, 10);
  const camp = await createCamp(request, organizer, {
    name: 'Výprava do skal',
    location: 'Turistická ubytovna U Skály, Vysočina',
    price: 2400,
    startDate: day(90),
    endDate: day(94),
  });
  await openRegistration(request, organizer, camp.campId);
  await openMain(page, `/parent/camps/${camp.campId}/apply`);
  await page.locator('[data-auth-tab-register]').click();
  await page.getByLabel(/^E-mail/).fill(SAMPLE.parent);
  await page.getByLabel(/^Heslo/).fill(E2E.password);
  await page.getByLabel(/^Potvrzení hesla/).fill(E2E.password);
  await blur(page);
  await page.setViewportSize({ width: 1200, height: 850 });
  await shot(page, 'rodic-prihlaska-ucet', { mark: page.locator('[data-auth-tabs]') });
});

test('přihláška: výběr uloženého dítěte', async ({ page, request }) => {
  const { parent, campId, open } = await parentDemo(page, request);
  await call(request, 'POST', `${E2E.demoUrl}/api/parents/me/children`, {
    session: parent, data: { firstName: 'Matěj', lastName: 'Svoboda' },
  });
  await open(`/parent/camps/${campId}/apply`);
  const picker = page.locator('[data-profile-picker]');
  await expect(picker).toBeVisible();
  await shot(page, 'rodic-vyber-ditete', { of: picker, mark: picker.locator('select') });
});

test('přihláška: kroky průvodce', async ({ page, request }) => {
  const { parent, campId, open } = await parentDemo(page, request, { documentRequired: true });
  const mail = { [parent.email]: SAMPLE.parent };
  await page.setViewportSize({ width: 1200, height: 1000 });
  await open(`/parent/camps/${campId}/apply`);
  const child = page.locator('[data-step="child-info"]');
  await child.getByLabel(/^Jméno/).fill('Matěj');
  await child.getByLabel(/^Příjmení/).fill('Svoboda');
  await child.getByLabel(/^Pohlaví/).selectOption('Male');
  await child.getByLabel(/^Datum narození/).fill(`${new Date().getFullYear() - 9}-02-09`);
  await blur(page);
  await onPicture(page, mail);
  await shot(page, 'rodic-prihlaska-dite', { mark: next(page) });
  await page.setViewportSize({ width: 1200, height: 900 });

  await next(page).click();
  const guardian = page.locator('[data-primary-guardian]');
  await guardian.getByLabel(/^Jméno/).fill('Jana');
  await guardian.getByLabel(/^Příjmení/).fill('Svobodová');
  await guardian.getByLabel(/^Vztah k dítěti/).selectOption('Mother');
  await guardian.getByLabel(/^Telefon/).fill('+420 000 111 222');
  await guardian.getByLabel(/^Adresa/).fill('Polní 7, 586 01 Jihlava');
  await blur(page);
  await onPicture(page, mail);
  await page.setViewportSize({ width: 1200, height: 1200 });
  await shot(page, 'rodic-prihlaska-zastupci', { of: guardian });

  await next(page).click();
  await page.getByLabel(/^Velikost trička/).selectOption('140');
  await page.getByLabel(/^S kým chce být/).fill('S Adamem z oddílu');
  await blur(page);
  await shot(page, 'rodic-prihlaska-udaje', { of: page.locator('[data-step="custom-fields"]') });

  await next(page).click();
  for (const hook of ['processing', 'terms', 'organizer-privacy']) await page.locator(`[data-consent-${hook}] input[type=checkbox]`).check();
  await blur(page);
  await shot(page, 'rodic-prihlaska-souhlasy', { of: page.locator('[data-step="consents"]'), mark: page.locator('[data-consent-terms]') });

  await next(page).click();
  const required = page.locator('[data-step="documents"] [data-required-document-id]').filter({ hasText: 'Podepsaný řád výpravy' });
  await required.locator('[data-dropzone-input]').setInputFiles({ name: 'rad-vypravy-podepsany.pdf', mimeType: 'application/pdf', buffer: minimalPdf('Rad vypravy') });
  await expect(required.locator('[data-uploaded-document]')).toBeVisible();
  await blur(page);
  await shot(page, 'rodic-prihlaska-dokumenty', { of: required, mark: required.locator('[data-uploaded-document]') });

  await next(page).click();
  const logistics = page.locator('[data-logistics-card]');
  await logistics.getByLabel('Doprava na akci').selectOption({ index: 1 });
  await logistics.getByLabel('Doprava z akce domů').selectOption({ index: 1 });
  await logistics.locator('[data-add-person]').click();
  await logistics.getByLabel('Jméno a příjmení').fill('Eva Malá');
  await logistics.getByLabel('Vztah k dítěti').fill('babička');
  await logistics.getByLabel('Telefon').fill('000 111 333');
  await blur(page);
  await page.setViewportSize({ width: 1200, height: 1300 });
  await shot(page, 'rodic-prihlaska-doprava', { of: logistics, mark: logistics.locator('[data-logistics-persons]') });

  await next(page).click();
  await expect(page.locator('[data-step="review-submit"]')).toBeVisible();
  await page.setViewportSize({ width: 1280, height: 900 });
  await onPicture(page, mail);
  await shot(page, 'rodic-prihlaska-kontrola', { mark: next(page) });

  await next(page).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Odeslat přihlášku' }).click();
  const success = page.locator('[data-submit-success]');
  await expect(success).toBeVisible();
  const number = await success.getByText(/^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/).innerText();
  await onPicture(page, { ...mail, [number]: '7c1d0b52-4e8a-4f36-9a25-3b6f8e0d1c94' });
  await shot(page, 'rodic-prihlaska-odeslana', { of: success });

  // Další přihláška na stejnou akci zůstala neodeslaná: průvodce v ní pokračuje.
  await call(request, 'POST', `${E2E.demoUrl}/api/camps/${campId}/applications`, { session: parent, expectStatus: 201 });
  await open(`/parent/camps/${campId}/apply`);
  await shot(page, 'rodic-prihlaska-rozpracovana', { of: page.locator('[data-restored-draft]'), mark: page.locator('[data-start-over]') });
});
