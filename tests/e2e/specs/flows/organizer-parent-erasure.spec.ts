import * as api from '../../support/api';
import { apiLogin, useSession } from '../../support/auth';
import { E2E, uniqueEmail } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';

// Smazání účtu rodiče pořadatelem na žádost rodiče (čl. 17 GDPR, jedna organizace na instanci): karta na stránce
// „Ochrana osobních údajů“ pořadatele, dialog s e-mailem účtu rodiče. Rodič musí mít u pořadatele odeslanou přihlášku, na akci,
// která ještě neskončila, smazání brání aktivní přihláška (zamítnutou nebo zrušenou server nepočítá). Smazání je anonymizace
// účtu: odeslaná přihláška zůstává pořadateli, rodič se k účtu už nepřihlásí; na výslovnou volbu se z ní vymažou i údaje o dítěti a rodině.
// Každý test si seeduje vlastní účty a akci.

const NOT_FOUND = 'Rodič s tímto e-mailem u vaší organizace nemá odeslanou přihlášku.';
const OTHER_ORGANIZER = 'Rodič má přihlášku i u jiného pořadatele, proto jeho účet nelze smazat. Smazat si ho může rodič sám po přihlášení.';
const ACTIVE_APPLICATION = 'Rodič má odeslanou přihlášku na akci, která ještě neskončila. Přihlášku nejprve zamítněte, nebo počkejte, až akce skončí.';

test('pořadatel smaže účet rodiče: neznámý e-mail a běžící přihláška smazání brání, po zamítnutí přihlášky účet zmizí a přihláška zůstane', async ({
  page,
  problems,
  request,
}) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const parent = await api.registerParent(request);
  const application = await api.seedSubmittedApplication(request, camp, parent);

  await useSession(page, org);
  await page.goto('/organizer/privacy-policy');
  await waitForAppReady(page);
  const card = page.locator('[data-parent-erasure-card]');
  await expect(card.getByRole('heading', { level: 2, name: 'Smazání účtu rodiče' })).toBeVisible();
  await expect(card).toContainText('Smazání je nevratné.');
  await card.getByRole('button', { name: 'Smazat účet rodiče…' }).click();

  const dialog = page.getByRole('dialog', { name: 'Smazat účet rodiče' });
  const email = dialog.getByLabel(/^E-mail účtu rodiče/);
  const confirm = dialog.getByRole('button', { name: 'Smazat účet', exact: true });
  const error = dialog.locator('[data-parent-erasure-error]');

  // Tlačítko je aktivní, až když je e-mail zadaný.
  await expect(confirm).toBeDisabled();

  // E-mail, který u pořadatele nikdo nemá: 404 a stejná odpověď jako pro rodiče z jiné organizace, nic se nesmaže.
  problems.allowStatus(`/api/organizers/${org.organizerId}/parent-erasure`, 404); // záměrně: neznámý e-mail
  await email.fill(uniqueEmail('parent'));
  await expect(confirm).toBeEnabled();
  await confirm.click();
  await expect(error).toHaveText(NOT_FOUND);
  await expect(dialog).toBeVisible();

  // Další pokus smaže chybu, e-mail rodiče s aktivní přihláškou na neskončenou akci server odmítne (409).
  problems.allowStatus(`/api/organizers/${org.organizerId}/parent-erasure`, 409); // záměrně: aktivní přihláška
  await email.fill(parent.email);
  await expect(error).toHaveCount(0);
  await confirm.click();
  await expect(error).toHaveText(ACTIVE_APPLICATION);
  expect((await apiLogin(request, parent.email, E2E.password)).role, 'účet dál existuje').toBe('Parent');

  // Zrušit dialog nic nesmaže a příště začne prázdný.
  await dialog.getByRole('button', { name: 'Zrušit' }).click();
  await expect(dialog).toBeHidden();
  await card.getByRole('button', { name: 'Smazat účet rodiče…' }).click();
  await expect(dialog.getByLabel(/^E-mail účtu rodiče/)).toHaveValue('');
  await dialog.getByRole('button', { name: 'Zrušit' }).click();

  // Po zamítnutí přihlášky smazání projde (velikost písmen a mezery v e-mailu nevadí).
  await api.setApplicationStatus(request, org, application.applicationId, 'Rejected', 'Smazání účtu na žádost rodiče');
  await card.getByRole('button', { name: 'Smazat účet rodiče…' }).click();
  await dialog.getByLabel(/^E-mail účtu rodiče/).fill(`  ${parent.email.toUpperCase()} `);
  await dialog.getByRole('button', { name: 'Smazat účet', exact: true }).click();
  await expect(toast(page, 'Účet rodiče byl smazán.', 'success')).toBeVisible();
  await expect(dialog).toBeHidden();

  // Účet je anonymizovaný (nepřihlásí se), přihláška i její údaje zůstaly pořadateli.
  const login = await request.post(`${E2E.apiUrl}/api/auth/login`, { data: { email: parent.email, password: E2E.password } });
  expect(login.status(), 'smazaný účet se nepřihlásí').toBe(401);
  const detail = await api.call(request, 'GET', `/api/applications/${application.applicationId}`, { session: org });
  expect(detail.status(), 'přihláška zůstala pořadateli').toBe(200);

  // Podruhé už rodiče nenajde (404 je povolené výš).
  await card.getByRole('button', { name: 'Smazat účet rodiče…' }).click();
  await dialog.getByLabel(/^E-mail účtu rodiče/).fill(parent.email);
  await dialog.getByRole('button', { name: 'Smazat účet', exact: true }).click();
  await expect(dialog.locator('[data-parent-erasure-error]')).toHaveText(NOT_FOUND);
  problems.assertClean();
});

test('pořadatel smaže účet rodiče i s údaji z odeslaných přihlášek: přihláška zůstane, dítě v ní je anonymizované', async ({ page, problems, request }) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const parent = await api.registerParent(request);
  const application = await api.seedSubmittedApplication(request, camp, parent);
  await api.setApplicationStatus(request, org, application.applicationId, 'Rejected', 'Smazání účtu na žádost rodiče');

  await useSession(page, org);
  await page.goto('/organizer/privacy-policy');
  await waitForAppReady(page);
  const card = page.locator('[data-parent-erasure-card]');
  await card.getByRole('button', { name: 'Smazat účet rodiče…' }).click();
  const dialog = page.getByRole('dialog', { name: 'Smazat účet rodiče' });
  const box = dialog.getByLabel('Vymazat i údaje z odeslaných přihlášek');
  await expect(box, 'údaje přihlášek se mažou jen na výslovnou volbu').not.toBeChecked();
  await dialog.getByLabel(/^E-mail účtu rodiče/).fill(parent.email);
  await box.check();
  await dialog.getByRole('button', { name: 'Smazat účet', exact: true }).click();
  await expect(toast(page, 'Účet rodiče i údaje z jeho přihlášek byly smazány.', 'success')).toBeVisible();
  await expect(dialog).toBeHidden();

  const detail = await api.call(request, 'GET', `/api/applications/${application.applicationId}`, { session: org });
  expect(detail.status(), 'přihláška zůstala pořadateli').toBe(200);
  expect((await detail.json()).childSummary.firstName, 'jméno dítěte je anonymizované').toBe('Smazáno');
  problems.assertClean();
});

test('cizí pořadatel rodiče nesmaže: vlastním id je to 404 jako u neznámého účtu, cizím id 403, účet zůstane', async ({ request }) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const other = await api.registerOrganizer(request);
  const camp = await api.seedOpenCamp(request, org);
  const parent = await api.registerParent(request);
  await api.seedSubmittedApplication(request, camp, parent);

  const ownId = await api.call(request, 'POST', `/api/organizers/${other.organizerId}/parent-erasure`, {
    session: other,
    data: { parentEmail: parent.email },
    expectStatus: 404,
  });
  const foreignId = await api.call(request, 'POST', `/api/organizers/${org.organizerId}/parent-erasure`, {
    session: other,
    data: { parentEmail: parent.email },
    expectStatus: 403,
  });
  expect((await ownId.json()).error).toBe(NOT_FOUND);
  expect(foreignId.status()).toBe(403);
  expect((await apiLogin(request, parent.email, E2E.password)).role, 'účet dál existuje').toBe('Parent');
});

test('rodič s přihláškou i u jiného pořadatele se nesmaže: účet je jeden pro všechny pořadatele, API vrací 409 a nic se nezmění', async ({ request }) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const other = await api.seedOrganizerReadyToOpen(request);
  const parent = await api.registerParent(request);
  const first = await api.seedSubmittedApplication(request, await api.seedOpenCamp(request, org), parent);
  await api.seedSubmittedApplication(request, await api.seedOpenCamp(request, other), parent);
  await api.setApplicationStatus(request, org, first.applicationId, 'Rejected', 'Smazání účtu na žádost rodiče');

  const response = await api.call(request, 'POST', `/api/organizers/${org.organizerId}/parent-erasure`, {
    session: org,
    data: { parentEmail: parent.email },
    expectStatus: 409,
  });
  expect((await response.json()).error).toBe(OTHER_ORGANIZER);
  expect((await apiLogin(request, parent.email, E2E.password)).role, 'účet dál existuje').toBe('Parent');
});
