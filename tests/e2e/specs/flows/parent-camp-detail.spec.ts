import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { E2E, uniqueEmail } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';

// Veřejný detail tábora pro rodiče (B-020): kdo tábor pořádá a jak ho kontaktovat, volná místa jako v katalogu
// a přihlášenému rodiči „Už máte přihlášku pro …“ s odkazem, aby nepodal přihlášku omylem dvakrát. Přihlášený rodič
// má detail i průvodce v AppShellu se svou navigací, návštěvník ve veřejném layoutu (D-058).

/** Navigace rodiče v postranním menu AppShellu (flows běží v desktopovém projektu, kde je menu vidět). */
const parentNav = (page: Page) => page.getByRole('navigation', { name: 'Hlavní navigace' });

/** Pořadatel s kontaktním e-mailem odlišným od přihlašovacího a s webem, připravený otevřít registraci. */
async function seedOrganizerWithContact(request: Parameters<typeof api.registerOrganizer>[0]) {
  const contactEmail = uniqueEmail('kontakt');
  const org = await api.registerOrganizer(request, { contactEmail, website: 'https://e2e-poradatel.tabormat.test' });
  await api.setPrivacyPolicy(request, org);
  await api.setConsentTexts(request, org);
  return { org, contactEmail };
}

test.describe('detail tábora pro rodiče', () => {
  test('návštěvník vidí pořadatele, jeho veřejný kontakt a volná místa jako v katalogu', async ({ page, problems, request }) => {
    const { org, contactEmail } = await seedOrganizerWithContact(request);
    const camp = await api.createCamp(request, org, { capacity: 3, showCapacity: true });
    await api.openRegistration(request, org, camp.campId);
    await api.seedSubmittedApplication(request, camp);

    await page.goto(`/parent/camps/${camp.campId}`);
    await waitForAppReady(page);

    await expect(page.getByRole('heading', { level: 1, name: camp.name })).toBeVisible();
    await expect(page.locator('[data-camp-organizer]')).toHaveText(org.organizationName);
    await expect(page.locator('[data-free-places] dd')).toHaveText('2 / 3');
    const contact = page.locator('[data-organizer-contact]');
    await expect(contact.getByRole('heading', { level: 2, name: 'Kontakt na pořadatele' })).toBeVisible();
    await expect(contact.getByRole('link', { name: contactEmail })).toHaveAttribute('href', `mailto:${contactEmail}`);
    await expect(contact.locator('[data-organizer-website]')).toHaveAttribute('href', 'https://e2e-poradatel.tabormat.test/');
    // Přihlašovací e-mail a telefon pořadatele zůstávají soukromé.
    await expect(page.getByText(org.email)).toHaveCount(0);
    await expect(page.getByText('777123456')).toHaveCount(0);
    // Podmínky tábora (B-085) jsou na detailu sbalené pod popisem, ne až v kroku Souhlasy průvodce.
    const terms = page.locator('[data-camp-terms]');
    await expect(terms.locator('summary')).toContainText('Podmínky tábora');
    await expect(terms.locator('[data-camp-terms-text]')).toBeHidden();
    await terms.locator('summary').click();
    await expect(terms.locator('[data-camp-terms-text]')).toHaveText('Podmínky e2e tábora: dítě musí mít s sebou kartičku pojišťovny.');
    problems.assertClean();
  });

  test('přihlášený rodič má detail i průvodce v AppShellu s navigací Moje přihlášky a Moje děti', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const parent = await api.registerParent(request);

    await useSession(page, parent);
    await page.goto(`/parent/camps/${camp.campId}`);
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: camp.name })).toBeVisible();
    await expect(page.locator('[data-public-header]')).toHaveCount(0);
    await expect(parentNav(page).getByRole('link', { name: 'Moje přihlášky' })).toHaveAttribute('href', '/parent/applications');
    await expect(parentNav(page).getByRole('link', { name: 'Moje děti' })).toHaveAttribute('href', '/parent/children');

    await page.locator('[data-apply-link]').click();
    await expect(page).toHaveURL(new RegExp(`/parent/camps/${camp.campId}/apply$`));
    await waitForAppReady(page);
    await expect(page.locator('[data-step="child-info"]')).toBeVisible();
    await expect(page.locator('[data-public-header]')).toHaveCount(0);
    await expect(parentNav(page).getByRole('link', { name: 'Moje přihlášky' })).toHaveCount(1);
    problems.assertClean();
  });

  test('návštěvník má detail ve veřejném layoutu; po přihlášení z hlavičky se vrátí na detail už v AppShellu', async ({
    page,
    problems,
    request,
  }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const parent = await api.registerParent(request);

    await page.goto(`/parent/camps/${camp.campId}`);
    await waitForAppReady(page);
    await expect(page.locator('[data-public-header]')).toBeVisible();
    await expect(parentNav(page)).toHaveCount(0);

    await page.locator('[data-login-link]').click();
    await expect(page).toHaveURL(/\/auth\/login\?returnUrl=/);
    await waitForAppReady(page);
    await page.getByLabel(/^E-mail/).fill(parent.email);
    await page.getByLabel(/^Heslo/).fill(E2E.password);
    await page.getByRole('button', { name: 'Přihlásit se', exact: true }).click();

    await expect(page).toHaveURL(new RegExp(`/parent/camps/${camp.campId}$`));
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: camp.name })).toBeVisible();
    await expect(page.locator('[data-public-header]')).toHaveCount(0);
    await expect(parentNav(page).getByRole('link', { name: 'Moje přihlášky' })).toHaveCount(1);
    problems.assertClean();
  });

  test('pořadatel vidí detail dál ve veřejném layoutu jako náhled, bez katalogu', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);

    await useSession(page, org);
    await page.goto(`/parent/camps/${camp.campId}`);
    await waitForAppReady(page);
    await expect(page.locator('[data-public-header]')).toBeVisible();
    await expect(page.locator('[data-organizer-notice]')).toHaveText(/Toto je náhled stránky pro rodiče/);
    await expect(page.locator('[data-catalog-link]')).toHaveCount(0);
    problems.assertClean();
  });

  test('rodič s odeslanou přihláškou vidí „Už máte přihlášku pro …“ s odkazem na ni', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const parent = await api.registerParent(request);
    const application = await api.seedSubmittedApplication(request, camp, parent);
    // Neodeslaný koncept upozornění nevyvolá (pokračuje se v něm v průvodci).
    await api.createApplication(request, parent, camp.campId);

    await useSession(page, parent);
    await page.goto(`/parent/camps/${camp.campId}`);
    await waitForAppReady(page);

    const notice = page.locator('[data-existing-applications]');
    const link = notice.getByRole('link', {
      name: `Už máte přihlášku pro ${application.child.firstName} ${application.child.lastName} – Nová`,
    });
    await expect(link).toBeVisible();
    await expect(notice.getByRole('link')).toHaveCount(1);
    // Další dítě jde přihlásit dál.
    await expect(page.locator('[data-apply-link]')).toBeVisible();

    await link.click();
    await expect(page).toHaveURL(new RegExp(`/parent/applications/${application.applicationId}$`));
    await waitForAppReady(page);
    await expect(page.locator('[data-application-header]')).toContainText(
      `${application.child.firstName} ${application.child.lastName}`,
    );
    problems.assertClean();
  });
});
