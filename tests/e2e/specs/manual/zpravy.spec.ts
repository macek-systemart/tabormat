import { expect, test } from '@playwright/test';
import { useSession } from '../../support/auth';
import { E2E } from '../../support/env';
import { shot } from '../../support/manual';
import { onPicture, SAMPLE } from '../../support/manualMain';
import { blur, sendApplication } from '../../support/manualOrganizer';
import { parentDemo } from '../../support/manualParent';
import { waitForAppReady } from '../../support/ready';

test('zprávy: rodič, fronta a odpověď pořadatele', async ({ page, request }) => {
  const { organizer, parent, campId, open } = await parentDemo(page, request);
  const applicationId = await sendApplication(request, parent, campId,
    { firstName: 'Matěj', lastName: 'Svoboda' }, { firstName: 'Jana', lastName: 'Svobodová' });
  await page.setViewportSize({ width: 1200, height: 900 });
  await open(`/parent/applications/${applicationId}?tab=messages`);
  await page.locator('[data-conversation-body]').fill('Dobrý den, v kolik hodin se sejdeme na nádraží?');
  await page.locator('[data-conversation-send]').click();
  await expect(page.locator('[data-conversation-message]')).toContainText('v kolik hodin');
  await onPicture(page, { [parent.email]: SAMPLE.parent });
  await blur(page);
  await shot(page, 'rodic-zpravy', { of: page.locator('[data-conversation]') });

  await useSession(page, organizer);
  await page.goto(`${E2E.demoUrl}/organizer/messages`);
  await waitForAppReady(page);
  await onPicture(page, { [parent.email]: SAMPLE.parent, [organizer.email]: SAMPLE.organizer });
  const row = page.locator(`[data-conversation-row][data-application-id="${applicationId}"]`);
  await expect(row).toBeVisible();
  await shot(page, 'poradatel-zpravy-fronta', { of: page.locator('[data-conversation-queue]'), mark: row });
  await row.click();
  await expect(page.locator('[data-conversation]')).toBeVisible();
  await page.locator('[data-conversation-body]').fill('Dobrý den, sraz je v sobotu v devět hodin.');
  await blur(page);
  await shot(page, 'poradatel-zpravy-konverzace', { of: page.locator('[data-conversation]') });
});
