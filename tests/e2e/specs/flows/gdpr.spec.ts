import * as api from '../../support/api';
import { apiLogin, useSession } from '../../support/auth';
import { E2E } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';

// GDPR přes UI: samoobslužné smazání účtu rodiče (karta na stránce změny hesla).
// Každý test si seeduje vlastní účty a tábory.

const ACTIVE_APPLICATIONS_ERROR =
  'Účet nelze smazat, dokud máte odeslanou přihlášku na akci, která ještě neskončila. Přihlášku nejprve zrušte nebo kontaktujte pořadatele.';

test.describe('smazání účtu', () => {
  test('rodič smaže účet heslem a potvrzením; odeslaná přihláška na běžící tábor smazání brání', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const parent = await api.registerParent(request);
    const application = await api.seedSubmittedApplication(request, camp, parent);

    await useSession(page, parent);
    await page.goto('/auth/change-password');
    await waitForAppReady(page);
    const card = page.locator('[data-account-deletion]');
    await expect(card.getByRole('heading', { level: 2, name: 'Smazání účtu' })).toBeVisible();
    const password = card.getByLabel(/^Heslo pro potvrzení/);
    const confirm = card.getByRole('checkbox', { name: 'Rozumím, že smazání účtu je nevratné' });
    const remove = card.getByRole('button', { name: 'Smazat účet' });

    // Tlačítko je aktivní jen s heslem a zaškrtnutým potvrzením.
    await expect(remove).toBeDisabled();
    await password.fill('Spatne-Heslo-123!');
    await expect(remove).toBeDisabled();
    await confirm.check();
    await expect(remove).toBeEnabled();

    // Špatné heslo: server účet nesmaže, karta ukáže důvod a heslo vymaže.
    problems.allowStatus('/api/account', 400); // záměrně špatné heslo
    await remove.click();
    await expect(card.getByRole('alert').getByText('Nesprávné heslo.', { exact: true })).toBeVisible();
    await expect(password).toHaveValue('');
    await expect(remove).toBeDisabled();

    // Správné heslo, ale odeslaná přihláška na tábor, který ještě neskončil: smazání server odmítne (409).
    problems.allowStatus('/api/account', 409); // záměrně: aktivní odeslaná přihláška
    await password.fill(E2E.password);
    await remove.click();
    await expect(card.getByRole('alert').getByText(ACTIVE_APPLICATIONS_ERROR, { exact: true })).toBeVisible();
    expect((await apiLogin(request, parent.email, E2E.password)).role, 'účet dál existuje').toBe('Parent');

    // Po zrušení přihlášky smazání projde: odhlášení, návrat na úvod, starými údaji se už nepřihlásí.
    await api.call(request, 'POST', `/api/applications/${application.applicationId}/cancel`, { session: parent });
    await password.fill(E2E.password);
    await remove.click();
    await expect(toast(page, 'Váš účet byl smazán.', 'success')).toBeVisible();
    await expect(page).toHaveURL(`${E2E.baseUrl}/`);
    await expect.poll(() => page.evaluate(() => localStorage.getItem('authToken'))).toBeNull();
    const login = await request.post(`${E2E.apiUrl}/api/auth/login`, { data: { email: parent.email, password: E2E.password } });
    expect(login.status(), 'smazaný účet se nepřihlásí').toBe(401);
    problems.assertClean();
  });

  test('pořadatel kartu smazání účtu nevidí (jeho účet maže jen provozovatel)', async ({ page, problems, request }) => {
    const org = await api.registerOrganizer(request);
    await useSession(page, org);
    await page.goto('/auth/change-password');
    await waitForAppReady(page);
    await expect(page.getByRole('button', { name: 'Změnit heslo' })).toBeVisible();
    await expect(page.locator('[data-account-deletion]')).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Smazat účet' })).toHaveCount(0);
    problems.assertClean();
  });
});
