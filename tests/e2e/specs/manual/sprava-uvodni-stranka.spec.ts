import { expect, test } from '@playwright/test';
import { registerOrganizer } from '../../support/api';
import { shot } from '../../support/manual';
import { onPicture, openMain, SAMPLE } from '../../support/manualMain';
import { blur } from '../../support/manualOrganizer';
import { toast } from '../../support/ui';

// Záložka Úvodní stránka v profilu pořadatele. Demo nastavení nemění, proto je scénář z hlavní instance stacku; režim se zapíná jen u nově založeného
// pořadatele a protože stack má organizací víc, na jeho úvodní stránku neplatí (platí jen v instalaci s jednou organizací).

test('profil: úvodní stránka', async ({ page, request }) => {
  const organizer = await registerOrganizer(request, { organizationName: SAMPLE.organization });
  await page.setViewportSize({ width: 1200, height: 1000 });
  await openMain(page, '/organizer/profile', organizer);

  // Odkaz na web na úvodní stránce bere Web ze záložky Základní údaje.
  await page.getByLabel('Web', { exact: true }).fill('https://tabornici.example/');
  await page.locator('[data-save-profile]').click();
  await expect(toast(page, 'Profil byl úspěšně uložen.', 'success')).toBeVisible();

  await page.getByRole('tab', { name: 'Úvodní stránka' }).click();
  const tab = page.locator('[data-home-page-tab]');
  const mode = tab.locator('label').filter({ has: page.getByRole('switch', { name: 'Režim jedné akce' }) });
  await mode.click();
  await tab.getByLabel('Text, když není vypsaná žádná akce').fill('Přihlášky na letní tábor otevřeme v lednu.\nSledujte náš web.');
  await blur(page);
  await onPicture(page, { [organizer.email]: SAMPLE.organizer });
  await shot(page, 'sprava-uvodni-stranka', { of: tab, mark: [mode, tab.locator('[data-save-home-page]')] });
});
