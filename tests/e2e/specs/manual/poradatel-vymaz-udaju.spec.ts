import { test } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { shot } from '../../support/manual';
import { blur } from '../../support/manualOrganizer';
import { waitForAppReady } from '../../support/ready';

test('smazání účtu rodiče', async ({ page, request }) => {
  // V ukázce je smazání vypnuté, proto hlavní instance.
  await useSession(page, await api.registerOrganizer(request));
  await page.goto('/organizer/privacy-policy');
  await waitForAppReady(page);
  const card = page.locator('[data-parent-erasure-card]');
  await shot(page, 'poradatel-vymaz', { of: card, mark: page.locator('[data-parent-erasure-open]') });
  await page.locator('[data-parent-erasure-open]').click();
  const dialog = page.locator('[data-modal-panel]');
  await dialog.getByLabel(/^E-mail účtu rodiče/).fill('jana.svobodova@tabormat.test');
  await blur(page);
  await shot(page, 'poradatel-vymaz-dialog', { of: dialog });
});
