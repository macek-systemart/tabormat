import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { nextCampStep } from '../../support/campForm';
import { expect, test } from '../../support/fixtures';
import { expectNoHorizontalOverflow } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { confirmSubmission, fillChild, fillGuardian, next, submitWizard } from '../../support/wizard';

async function open(page: Page, path: string) {
  await page.goto(path);
  await waitForAppReady(page);
}

async function edit(page: Page, id: string) {
  await open(page, `/organizer/camps/${id}/edit`);
  await nextCampStep(page, 'Termíny a logistika');
  await nextCampStep(page, 'Publikum a kapacita');
  await nextCampStep(page, 'Přihláška');
  await expect(page.locator('[data-camp-consents]')).toBeVisible();
}

async function save(page: Page, id: string) {
  await page.locator('[data-save-any-step]').click();
  await expect(page).toHaveURL(new RegExp(`/organizer/camps/${id}$`));
  await waitForAppReady(page);
}

async function setMode(page: Page, key: string, label: string) {
  const group = page.locator(`[data-consent-mode="${key}"]`);
  await group.getByText(label, { exact: true }).click();
  await expect(group.getByRole('radio', { name: label, exact: true })).toBeChecked();
}

test('knihovna: dvě akce, nová verze a změna znění během vyplňování přihlášky', async ({ page, problems, request }) => {
  test.slow();
  const org = await api.seedOrganizerReadyToOpen(request);
  const parent = await api.registerParent(request);
  const first = await api.createCamp(request, org);
  const second = await api.createCamp(request, org);
  const label = 'Potvrzuji storno podmínky.';
  const original = 'Ukázkové storno podmínky pro první verzi.';
  const revised = 'Ukázkové storno podmínky po změně.';
  const note = 'Přijedeme o něco dříve.';
  const settings = page.locator('[data-camp-consents]');
  const dialog = page.getByRole('dialog');

  await useSession(page, org);
  await test.step('první akce: vypnutí potvrzení zásad a nový povinný souhlas', async () => {
    await edit(page, first.campId);
    await setMode(page, 'privacyPolicy', 'Vypnuto');
    await setMode(page, 'terms', 'Nepovinné');
    await settings.getByRole('button', { name: 'Nový souhlas' }).click();
    await dialog.getByLabel(/^Název/).fill('Storno podmínky');
    await dialog.getByLabel(/^Krátký popisek/).fill(label);
    await dialog.getByLabel(/^Celé znění/).fill(original);
    await setMode(page, 'draft', 'Povinné');
    await dialog.getByRole('button', { name: 'Uložit do knihovny' }).click();
    await expect(settings.locator('[data-custom-consent]')).toContainText('Verze 1');
    await save(page, first.campId);
  });

  await test.step('druhá akce: převzetí z knihovny a úprava nemění první akci', async () => {
    await edit(page, second.campId);
    await settings.getByRole('button', { name: 'Přidat z knihovny' }).click();
    await expect(dialog).toContainText(original);
    await dialog.getByRole('button', { name: 'Použít v přihlášce' }).press('Enter');
    const selected = settings.locator('[data-custom-consent]');
    await expect(selected.locator(':focus')).toHaveCount(1);
    await settings.getByRole('button', { name: 'Upravit znění' }).click();
    await dialog.getByLabel(/^Celé znění/).fill(revised);
    await dialog.getByRole('button', { name: 'Uložit novou verzi' }).press('Enter');
    await expect(selected).toContainText('Verze 2');
    await expect(selected.locator(':focus')).toHaveCount(1);
    await save(page, second.campId);
    await api.openRegistration(request, org, first.campId);
  });

  const child = api.newChild();
  const custom = page.getByRole('checkbox', { name: label });
  const read = page.getByRole('button', { name: 'Přečíst celé znění: Storno podmínky' });
  await test.step('rodič: nezaškrtnuté, bez vypnutých položek, dialog klávesnicí a nepovinné podmínky', async () => {
    await page.setViewportSize({ width: 390, height: 844 });
    await useSession(page, parent);
    await open(page, `/parent/camps/${first.campId}/apply`);
    await fillChild(page, child);
    await next(page);
    await fillGuardian(page, parent);
    await next(page);
    await expect(page.locator('[data-consent-key]')).toHaveCount(3);
    await expect(page.locator('[data-consent-organizer-privacy]')).toHaveCount(0);
    await expect(page.locator('[data-consent-key] input:checked')).toHaveCount(0);
    await read.focus();
    await page.keyboard.press('Enter');
    await expect(dialog.locator('[data-consent-full-text]')).toHaveText(original);
    await expectNoHorizontalOverflow(page, 'dialog souhlasu na telefonu');
    await page.keyboard.press('Escape');
    await expect(read).toBeFocused();
    await page.locator('[data-consent-processing] input').check();
    await next(page);
    await expect(custom).toBeFocused();
    await expect(custom).toHaveAttribute('aria-invalid', 'true');
    await custom.press('Space');
    await page.getByLabel(/^Poznámka rodiče/).fill(note);
    await next(page);
    await expect(page.locator('[data-review-section="consents"]')).toContainText(note);
  });

  await test.step('změna výběru před odesláním vyžádá jen nové potvrzení, poznámka zůstane', async () => {
    const path = `/api/camps/${first.campId}`;
    const camp = await (await api.call(request, 'GET', path, { session: org })).json();
    const other = await (await api.call(request, 'GET', `/api/camps/${second.campId}`, { session: org })).json();
    const revisionId = other.consentSettings.custom[0].revisionId;
    expect(camp.consentSettings.custom[0].revisionId).not.toBe(revisionId);
    const { name, startDate, endDate, capacity, price, currency, termsEnabled, termsText } = camp;
    await api.call(request, 'PUT', path, { session: org, data: {
      name, startDate, endDate, capacity, price, currency, termsEnabled, termsText,
      consentSettings: { ...camp.consentSettings, custom: [{ revisionId, mode: 'Required' }] },
    } });
    problems.allowStatus('/consents', 400); // Záměrně zastaralé znění při prvním pokusu.
    await confirmSubmission(page);
    await expect(page.locator('[data-questions-changed]')).toBeFocused();
    await expect(custom).not.toBeChecked();
    await expect(page.locator('[data-consent-processing] input')).toBeChecked();
    await expect(page.getByLabel(/^Poznámka rodiče/)).toHaveValue(note);
    await read.click();
    await expect(dialog.locator('[data-consent-full-text]')).toHaveText(revised);
    await dialog.getByRole('button', { name: 'Zavřít' }).last().click();
    await custom.check();
    await next(page);
  });

  const id = await submitWizard(page);
  await open(page, `/parent/applications/${id}?tab=form`);
  await expect(page.locator('[data-tab-content="form"]')).toContainText(revised);
  await expect(page.locator('[data-tab-content="form"]')).not.toContainText(original);
  await useSession(page, org);
  await page.setViewportSize({ width: 1440, height: 900 });
  await open(page, `/organizer/camps/${first.campId}/participants/${id}`);
  await page.getByRole('tab', { name: 'Souhlasy' }).click();
  const submission = page.locator('[data-consent-submission]');
  const answer = submission.locator('[data-consent-answer]').filter({ hasText: 'Storno podmínky' });
  await expect(answer).toContainText('Ano');
  await expect(answer).toContainText('verze 2');
  await answer.locator('summary').click();
  await expect(answer.getByText(revised, { exact: true })).toBeVisible();
  await expect(submission.locator('[data-consent-answer="terms"]')).toContainText('Ne');
  problems.assertClean();
});

test('vypnuté souhlasy: krok zmizí jen bez poznámky, povinná poznámka zůstane', async ({ page, problems, request }) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const parent = await api.registerParent(request);
  await useSession(page, parent);
  for (const note of ['Hidden', 'Required']) {
    const camp = await api.createCamp(request, org, {
      termsEnabled: false, consentSettings: { dataProcessing: 'Hidden', privacyPolicy: 'Hidden', terms: 'Hidden', custom: [] },
      fieldSettings: { parentNote: note },
    });
    await api.openRegistration(request, org, camp.campId);
    await open(page, `/parent/camps/${camp.campId}/apply`);
    await fillChild(page, api.newChild());
    await next(page);
    await fillGuardian(page, parent);
    await next(page);
    if (note === 'Required') {
      await expect(page.getByRole('heading', { level: 1, name: 'Poznámka rodiče' })).toBeVisible();
      await expect(page.locator('[data-consent-key]')).toHaveCount(0);
      await next(page);
      await expect(page.getByLabel(/^Poznámka rodiče/)).toHaveAttribute('aria-invalid', 'true');
      await page.getByLabel(/^Poznámka rodiče/).fill('Vzkaz pořadateli.');
      await next(page);
    } else {
      await expect(page.locator('[data-review-section="consents"]')).toHaveCount(0);
    }
    await submitWizard(page);
  }
  problems.assertClean();
});
