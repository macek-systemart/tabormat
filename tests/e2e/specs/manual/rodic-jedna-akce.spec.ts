import { expect, test, type Page } from '@playwright/test';
import { E2E } from '../../support/env';
import { shot } from '../../support/manual';
import { SAMPLE } from '../../support/manualMain';
import { EVENTS } from '../../support/manualOrganizer';
import { waitForAppReady } from '../../support/ready';

// Úvodní stránka v režimu jedné akce. Režim platí jen v instalaci s jedinou organizací, ukázková organizace dema je jediná, ale režim v ní zapnout nejde
// (demo nastavení nemění), proto scénář podstrčí odpověď `GET api/system/catalog` jako flows/single-event-home. Karta je skutečná akce dema.

const CATALOG_REQUEST = /\/api\/system\/catalog$/i;
const WEBSITE = 'https://tabornici.example/';

async function openHome(page: Page, singleEvent: Record<string, unknown>) {
  await page.route(CATALOG_REQUEST, async (route) => {
    const real = await route.fetch();
    await route.fulfill({ response: real, json: { ...(await real.json()), singleEvent } });
  });
  await page.goto(`${E2E.demoUrl}/`);
  await waitForAppReady(page);
  await expect(page.locator('[data-single-event]')).toBeVisible();
}

test('jedna akce: karta akce a text bez akce', async ({ page, request }) => {
  const camps = (await (await request.get(`${E2E.demoUrl}/api/camps?page=1&pageSize=50`)).json()) as { items: Array<{ name: string }> };
  const camp = camps.items.find((c) => c.name === EVENTS.summer);
  expect(camp, `akce „${EVENTS.summer}“`).toBeTruthy();

  await page.setViewportSize({ width: 1200, height: 800 });
  await openHome(page, { camp, text: '', organizationName: SAMPLE.organization, websiteUrl: WEBSITE });
  await shot(page, 'rodic-jedna-akce', { mark: page.locator('[data-camp-apply]') });

  await page.unroute(CATALOG_REQUEST);
  await page.setViewportSize({ width: 1200, height: 650 });
  await openHome(page, {
    camp: null,
    text: 'Přihlášky na letní tábor otevřeme v lednu.\nSledujte náš web.',
    organizationName: SAMPLE.organization,
    websiteUrl: WEBSITE,
  });
  await shot(page, 'rodic-jedna-akce-text', { mark: page.locator('a[data-single-event-website]') });
});
