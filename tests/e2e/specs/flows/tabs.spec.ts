import type { Locator } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';

// Záložky (komponenta Tabs): šipky, Home a End přepínají záložky; výchozí akci prohlížeče (posun stránky nebo řady
// záložek) ruší skript záložek ve wwwroot/js/tabormat.js, takže fokusovaná záložka zůstane tam, kde ji uživatel vidí.

test('záložky: Home na posunuté stránce nechá stránku na místě a záložku na očích', async ({ page, problems, world }) => {
  await useSession(page, await world.session('organizer'));
  await page.goto('/organizer/profile');
  await waitForAppReady(page);

  const scroller = page.locator('[data-app-scroll]');
  // „Základní údaje“ je aktivní a první: Home záložku nemění, bez zrušené výchozí akce ale posune stránku na začátek.
  const tab = page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: 'Základní údaje' });
  await expect(tab).toHaveAttribute('aria-selected', 'true');

  // Víc stisků: první stisk na stránce prohlížeč někdy neposune ani bez opravy, další ano.
  for (let press = 1; press <= 3; press++) {
    // Předpoklad: stránka je posunutá a záložka je přitom vidět (jinak by test nic neověřil). Formulář se pod zátěží
    // dorenderuje až po načtení profilu, proto se posun opakuje, dokud stránka není dost dlouhá a posun nedrží.
    await expect
      .poll(() => scroller.evaluate((el) => { el.scrollTo({ top: 100, behavior: 'instant' }); return el.scrollTop; }))
      .toBe(100);
    await tab.focus();
    expect(await scroller.evaluate((el) => el.scrollTop)).toBe(100);
    await expect(tab).toBeInViewport();

    await page.keyboard.press('Home');
    await page.waitForTimeout(400); // scroll-smooth: posun by se rozjel postupně

    expect(await scroller.evaluate((el) => el.scrollTop), `Home č. ${press} neposune stránku`).toBe(100);
    await expect(tab).toBeFocused();
    await expect(tab).toBeInViewport();
  }
  problems.assertClean();
});

test('záložky: šipky, Home a End nespustí výchozí akci prohlížeče, jiné klávesy ano', async ({ page, problems, world }) => {
  await useSession(page, await world.session('organizer'));
  await page.goto('/organizer/profile');
  await waitForAppReady(page);
  // Posluchač na window běží až po skriptu záložek (ten poslouchá na document ve fázi capture).
  await page.evaluate(() => {
    const w = window as unknown as { tabKeys: Record<string, boolean> };
    w.tabKeys = {};
    window.addEventListener('keydown', (e) => (w.tabKeys[e.key] = e.defaultPrevented));
  });
  const prevented = (key: string) =>
    page.evaluate((k) => (window as unknown as { tabKeys: Record<string, boolean> }).tabKeys[k], key);
  const tablist = page.getByRole('tablist', { name: 'Záložky' });

  for (const key of ['ArrowLeft', 'ArrowRight', 'Home', 'End']) {
    await tablist.getByRole('tab', { selected: true }).focus();
    await page.keyboard.press(key);
    await expect.poll(() => prevented(key), `${key} na záložce nemá výchozí akci`).toBe(true);
  }

  await tablist.getByRole('tab', { selected: true }).focus();
  await page.keyboard.press('ArrowDown');
  await expect.poll(() => prevented('ArrowDown'), 'ArrowDown dál posouvá stránku').toBe(false);
  problems.assertClean();
});

// Záložky detailu akce (UX review W3/W7, W1): odkaz rovnou na poslední záložku otevíral řadu s aktivní záložkou za okrajem
// a dvanáct záložek se na notebook nevešlo. Nastavení akce mají pod záložkou „Nastavení“ vlastní řadu a každá svůj ?tab=.
// Na notebooku se obě řady vejdou bez posouvání (husté záložky bez ikon); na telefonu se každá řada posune tak, aby její
// aktivní záložka byla celá vidět.
test('záložky akce: na notebooku se vejdou, na telefonu je aktivní záložka z odkazu celá vidět', async ({ page, problems, request }) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  await useSession(page, org);
  // První řada záložek je detail akce, pod ní řada nastavení (editor informací pro rodiče má pod nimi ještě vlastní).
  const rows = [
    { tablist: page.getByRole('tablist', { name: 'Záložky', exact: true }).first(), label: 'Nastavení', name: 'řada záložek akce' },
    { tablist: page.getByRole('tablist', { name: 'Záložky nastavení' }), label: 'Informace pro rodiče', name: 'řada záložek nastavení' },
  ];
  const insideRow = (tablist: Locator) => () =>
    tablist.getByRole('tab', { selected: true }).evaluate((el) => {
      const row = el.closest('[role="tablist"]')!.getBoundingClientRect();
      const tab = el.getBoundingClientRect();
      return tab.left >= row.left - 1 && tab.right <= row.right + 1;
    });

  await page.setViewportSize({ width: 1366, height: 768 });
  await page.goto(`/organizer/camps/${camp.campId}?tab=parent-info`);
  await waitForAppReady(page);
  for (const { tablist, label, name } of rows) {
    await expect(tablist.getByRole('tab', { selected: true })).toHaveText(label);
    expect(await tablist.evaluate((el) => el.scrollWidth - el.clientWidth), `${name}: na notebooku se neposouvá`).toBeLessThanOrEqual(0);
  }

  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(`/organizer/camps/${camp.campId}?tab=parent-info`);
  await waitForAppReady(page);
  for (const { tablist, label, name } of rows) {
    await expect(tablist.getByRole('tab', { selected: true })).toHaveText(label);
    expect(await tablist.evaluate((el) => el.scrollWidth > el.clientWidth), `${name}: předpoklad je, že na telefonu posouvá`).toBe(true);
    await expect.poll(insideRow(tablist), `${name}: aktivní záložka je celá vidět`).toBe(true);
  }
  expect(await page.locator('[data-app-scroll]').evaluate((el) => el.scrollTop), 'posouvá se jen řada, ne stránka').toBe(0);
  problems.assertClean();
});

// On a laptop every tab must fit; on a phone the linked tab must be fully visible even at the end of the row.
test('záložky přihlášky: na notebooku se vejdou, na telefonu je aktivní záložka z odkazu celá vidět', async ({ page, problems, request }) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const app = await api.seedSubmittedApplication(request, camp);
  await useSession(page, org);
  const tablist = page.getByRole('tablist', { name: 'Záložky', exact: true }).first();
  const active = tablist.getByRole('tab', { selected: true });
  const url = `/organizer/camps/${camp.campId}/participants/${app.applicationId}?tab=history`;

  await page.setViewportSize({ width: 1366, height: 768 });
  await page.goto(url);
  await waitForAppReady(page);
  await expect(active).toContainText('Historie změn');
  await expect(tablist.getByRole('tab', { name: 'Zprávy', exact: true })).toBeVisible();
  await expect(tablist.getByRole('tab', { name: 'E-maily', exact: true })).toBeVisible();
  expect(await tablist.evaluate((el) => el.scrollWidth - el.clientWidth), 'řada záložek přihlášky se na notebooku neposouvá').toBeLessThanOrEqual(0);

  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(url);
  await waitForAppReady(page);
  await expect(active).toContainText('Historie změn');
  expect(await tablist.evaluate((el) => el.scrollWidth > el.clientWidth), 'předpoklad: na telefonu řada posouvá').toBe(true);
  await expect
    .poll(() =>
      active.evaluate((el) => {
        const row = el.closest('[role="tablist"]')!.getBoundingClientRect();
        const tab = el.getBoundingClientRect();
        return tab.left >= row.left - 1 && tab.right <= row.right + 1;
      }),
      'aktivní záložka je v řadě celá vidět',
    )
    .toBe(true);
  problems.assertClean();
});
