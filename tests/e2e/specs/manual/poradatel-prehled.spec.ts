import { test } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { shot } from '../../support/manual';
import { sampleOrganizer } from '../../support/manualOrganizer';

test('přehled: dlaždice a aktivní akce', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open('/organizer/dashboard');
  const tiles = page.locator('[data-dashboard-tiles]');
  await shot(page, 'poradatel-prehled-dlazdice', { of: tiles, mark: tiles.locator('[data-dashboard-link="applications"]') });

  const camps = page.locator('div.rounded-xl', { has: page.getByRole('heading', { level: 2, name: /^Aktivní/ }) }).last();
  await page.setViewportSize({ width: 1200, height: 1000 });
  await camps.locator('[data-camp-actions]').first().getByRole('button').click();
  await shot(page, 'poradatel-prehled-akce', { of: camps, mark: camps.getByRole('menu') });
});

test('přehled nové organizace: Začínáme', async ({ page, request }) => {
  await useSession(page, await api.registerOrganizer(request));
  await page.goto('/organizer/dashboard');
  await page.locator('[data-setup-checklist]').waitFor();
  await shot(page, 'poradatel-prehled-zaciname', { of: page.locator('[data-setup-checklist]') });
});
