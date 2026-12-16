import { expect, type Page } from '@playwright/test';
import type * as api from './api';
import type { Session } from './auth';
import { isoDate } from './ui';

// Kroky průvodce přihláškou (Pages/Parent/ApplicationWizard.razor) akce s výchozími poli přihlášky, sdílené specs/flows a journeys.
// Přihlášku s jinými poli vyplňuje specs/flows/application-fields.spec.ts.

export const next = (page: Page) => page.getByRole('button', { name: 'Další', exact: true }).click();

/** Krok „Údaje o dítěti“. */
export async function fillChild(page: Page, child: api.ChildSeed) {
  const step = page.locator('[data-step="child-info"]');
  await expect(step.getByRole('heading', { level: 1, name: 'Údaje o dítěti' })).toBeVisible();
  await step.getByLabel(/^Jméno/).fill(child.firstName);
  await step.getByLabel(/^Příjmení/).fill(child.lastName);
  await step.getByLabel(/^Pohlaví/).selectOption('Male');
  await step.getByLabel(/^Rodné číslo/).fill(child.birthNumber);
  // Datum narození se dopočítá z rodného čísla a pole se zamkne.
  await expect(step.getByLabel(/^Datum narození/)).toHaveValue(isoDate(child.dateOfBirth));
  await expect(step.getByLabel(/^Datum narození/)).toBeDisabled();
  await step.getByLabel(/^Zdravotní pojišťovna/).selectOption({ index: 1 });
  await step.getByLabel(/^Zdravotní omezení/).fill('Alergie na pyl.');
}

/** Krok „Zákonní zástupci“ (primární zástupce; e-mail je převzatý z účtu). */
export async function fillGuardian(page: Page, parent: Session) {
  const primary = page.locator('[data-primary-guardian]');
  await expect(page.getByRole('heading', { level: 1, name: 'Zákonní zástupci' })).toBeVisible();
  await primary.getByLabel(/^Jméno/).fill('Jana');
  await primary.getByLabel(/^Příjmení/).fill('Nováková');
  await primary.getByLabel(/^Vztah k dítěti/).selectOption('Mother');
  await expect(primary.getByLabel(/^E-mail/)).toHaveValue(parent.email);
  await expect(primary.getByLabel(/^E-mail/)).toBeDisabled();
  await primary.getByLabel(/^Telefon/).fill('777123456');
  await primary.getByLabel(/^Adresa/).fill('U Lesa 12, Praha');
}

/** Krok „Souhlasy“: všechny povinné souhlasy; akce bez podmínek (`terms: false`) jejich souhlas nemá. */
export async function checkAllConsents(page: Page, { terms = true } = {}) {
  await expect(page.getByRole('heading', { level: 1, name: 'Souhlasy' })).toBeVisible();
  await expect(page.locator('[data-consent-terms]')).toHaveCount(terms ? 1 : 0);
  for (const hook of ['processing', ...(terms ? ['terms'] : []), 'organizer-privacy']) {
    await page.locator(`[data-consent-${hook}] input[type=checkbox]`).check();
  }
}

/** Odeslání z kroku „Kontrola“ i s potvrzením, bez čekání na výsledek. */
export async function confirmSubmission(page: Page) {
  await expect(page.getByRole('heading', { level: 1, name: 'Kontrola a odeslání' })).toBeVisible();
  await page.getByRole('button', { name: 'Odeslat', exact: true }).click();
  const dialog = page.getByRole('dialog', { name: 'Odeslat přihlášku' });
  await dialog.getByRole('button', { name: 'Odeslat přihlášku' }).click();
}

export async function submitWizard(page: Page): Promise<string> {
  await confirmSubmission(page);
  const success = page.locator('[data-submit-success]');
  await expect(success.getByRole('heading', { level: 1, name: 'Přihláška byla úspěšně odeslána' })).toBeVisible();
  const id = (await success.locator('p.break-all').innerText()).trim();
  expect(id).toMatch(/^[0-9a-f-]{36}$/);
  return id;
}

