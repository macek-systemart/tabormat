import { expect, type Locator, type Page } from '@playwright/test';

// Průvodce založení a úpravy akce (Components/Organizer/CampForm): krok se tu pozná podle nadpisu, nikdy podle pořadí nebo počtu kroků.

export type FieldMode = 'Skryté' | 'Nepovinné' | 'Povinné';

/** „Další“ a ověření, že se otevřel krok s daným nadpisem. */
export async function nextCampStep(page: Page, heading: string) {
  await page.getByRole('button', { name: 'Další', exact: true }).click();
  await expect(page.getByRole('heading', { level: 1, name: heading, exact: true })).toBeVisible();
}

/** Krok „Přihláška“: řádek vestavěného pole podle klíče katalogu (Tabormat.Shared/ApplicationFieldCatalog). */
export const applicationField = (page: Page, key: string): Locator => page.locator(`[data-application-field="${key}"]`);

/** Volba pole; přepínače jsou sr-only radio uvnitř labelu, proto se kliká na jejich text. */
export async function setFieldMode(page: Page, key: string, mode: FieldMode) {
  const group = page.locator(`[data-field-mode="${key}"]`);
  await group.getByText(mode, { exact: true }).click();
  await expect(group.getByRole('radio', { name: mode, exact: true })).toBeChecked();
}

export interface DraftQuestion {
  type: 'ShortText' | 'LongText' | 'Number' | 'Date' | 'Select' | 'MultiSelect' | 'Checkbox' | 'File';
  label: string;
  isRequired?: boolean;
  options?: string[];
}

/** Vlastní otázka v kroku „Přihláška“ ještě nezaložené akce (žádné volání API, otázka vznikne s akcí). */
export async function addDraftQuestion(page: Page, question: DraftQuestion) {
  const drafts = page.locator('[data-custom-field-drafts]');
  const modal = page.locator('[data-field-modal]');
  await drafts.locator('[data-add-field]').click();
  await modal.locator('[data-field-type-select]').selectOption(question.type);
  await modal.getByLabel(/^Název pole/).fill(question.label);
  if (question.isRequired) await modal.getByText('Povinné pole', { exact: true }).click();
  for (const option of question.options ?? []) {
    await modal.locator('[data-add-option]').click();
    await modal.getByPlaceholder('Hodnota...').last().fill(option);
  }
  await modal.locator('[data-save-field]').click();
  await expect(modal).toHaveCount(0);
  await expect(drafts.locator('[data-field-row]', { hasText: question.label })).toBeVisible();
}
