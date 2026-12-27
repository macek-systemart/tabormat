import { expect, test } from '../../support/fixtures';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';

test('potvrzení registrace vyžaduje zaškrtnutí a odešle verze přečtených textů', async ({ page, problems }) => {
  await page.route(/\/api\/system\/features$/i, async (route) => {
    const response = await route.fetch();
    const features = await response.json();
    await route.fulfill({ response, json: { ...features, registrationNoticeRequired: true } });
  });
  await page.route(/\/api\/legal\/privacy-policy$/i, (route) => route.fulfill({
    json: { organizationName: 'Ukázková organizace', content: 'Úplné znění ukázkových zásad.\n'.repeat(60), version: 4,
      registrationNotice: 'Seznámil/a jsem se se zásadami organizace. https://poradatel.test/dokumentace/souhlasy/zasady-ochrany-osobnich-udaju-pro-rodice.pdf', registrationNoticeVersion: 8,
      updatedAt: '2026-01-01T00:00:00Z' },
  }));
  const confirmations: unknown[] = [];
  await page.route(/\/api\/auth\/register$/i, async (route) => {
    confirmations.push(route.request().postDataJSON().Confirmation);
    await route.fulfill({ status: 202, json: { message: 'Registraci jsme přijali.' } });
  });

  await page.goto('/auth/register');
  await waitForAppReady(page);
  await page.getByLabel(/^E-mail/).fill('rodic@example.test');
  await page.getByLabel(/^Heslo/).fill('Testovaci-heslo-123');
  await page.getByLabel(/^Potvrzení hesla/).fill('Testovaci-heslo-123');
  const checkbox = page.getByRole('checkbox', { name: /Seznámil\/a jsem se se zásadami/ });
  await expect(checkbox).not.toBeChecked();
  await page.getByRole('button', { name: 'Zaregistrovat se' }).click();
  await expect(page.getByText('Pro registraci potvrďte seznámení s informacemi.')).toBeVisible();
  expect(confirmations).toHaveLength(0);
  await page.setViewportSize({ width: 390, height: 844 });
  await expectNoHorizontalOverflow(page, 'Potvrzení registrace na telefonu');
  const open = page.getByRole('button', { name: 'Přečíst celé zásady ochrany osobních údajů' });
  await open.press('Enter');
  const dialog = page.getByRole('dialog');
  await expect(dialog).toContainText('Úplné znění ukázkových zásad.');
  await expect(dialog.getByRole('button', { name: 'Zavřít' })).toBeFocused();
  await page.keyboard.press('Tab');
  await page.keyboard.press('End');
  await expect.poll(() => dialog.locator('[data-modal-body]').evaluate(e => e.scrollTop)).toBeGreaterThan(0);
  expect(await seriousA11yViolations(page)).toEqual([]);
  await page.keyboard.press('Escape');
  await expect(open).toBeFocused();
  await checkbox.check();
  await page.getByRole('button', { name: 'Zaregistrovat se' }).click();
  await expect(page.getByRole('heading', { name: 'Ověřte svůj e-mail' })).toBeVisible();
  expect(confirmations).toEqual([{ NoticeVersion: 8, PolicyVersion: 4 }]);
  problems.assertClean();
});
