import { test } from '@playwright/test';
import { DEMO, openDemo, shot } from '../../support/manual';

test('přehled pořadatele', async ({ page, request }) => {
  await openDemo(page, request, DEMO.organizer, '/organizer/dashboard');
  await shot(page, 'prehled');
});
