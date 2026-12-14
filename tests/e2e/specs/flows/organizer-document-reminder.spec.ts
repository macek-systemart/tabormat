import type { APIRequestContext, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { countMailsWithSubject, waitForMailWithSubject } from '../../support/mailpit';
import { waitForAppReady } from '../../support/ready';

// Urgence chybějícího dokumentu (W1, D-142): záložka „Připravenost“ nabízí „Urgovat chybějící dokumenty“. Formulář řekne, kolik rodičů e-mail dostane a co jim v něm stojí, a odešle se až
// kliknutím pořadatele; příjemce vybírá server (přihlášky bez dokumentu), text je šablona akce a každý rodič v něm čte seznam svého dítěte. Každý test má vlastního pořadatele, akci a přihlášky.

const DOCUMENT = 'Posudek lékaře';
const SUBJECT = 'Chybí dokumenty k přihlášce';

interface Seeded {
  org: api.OrganizerAccount;
  camp: api.OpenCamp;
  document: api.RequiredDocument;
  apps: api.ApplicationSeed[];
}

// Přihlášky jsou odeslané, pak pořadatel přidá povinný dokument: u všech chybí. Jeden rodič ho hned nahraje, takže ho urgovat nemá.
async function seed(request: APIRequestContext, count: number): Promise<Seeded> {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const apps: api.ApplicationSeed[] = [];
  for (let i = 0; i < count; i++) apps.push(await api.seedSubmittedApplication(request, camp));
  const document = await api.addRequiredDocument(request, org, camp.campId, DOCUMENT);
  return { org, camp, document, apps };
}

const fullName = (a: api.ApplicationSeed) => `${a.child.firstName} ${a.child.lastName}`;

async function openReminder(page: Page, s: Seeded) {
  await useSession(page, s.org);
  await page.goto(`/organizer/camps/${s.camp.campId}?tab=readiness`);
  await waitForAppReady(page);
  await expect(page.locator('[data-readiness-table]')).toBeVisible();
  await page.locator('[data-reminder-open]').click();
  await expect(page.locator('[data-reminder-modal]')).toBeVisible();
  await expect(page.locator('[data-reminder-recipients]')).toBeVisible();
}

test.describe('urgence chybějícího dokumentu', () => {
  test('pořadatel urguje dokument: formulář spočítá rodiče a odešle se až kliknutím, každý rodič čte seznam svého dítěte', async ({ page, problems, request }) => {
    // Náhled je sandboxovaný iframe (srcdoc bez allow-scripts). Playwright do něj vkládá init skript session
    // (support/auth.ts) a Chromium jeho zablokování zaloguje — to je očekávané chování sandboxu, ne chyba aplikace.
    problems.allowConsole(/Blocked script execution in 'about:srcdoc'/);
    const s = await seed(request, 3);
    const [first, second, uploaded] = s.apps;
    await api.uploadApplicationDocument(request, uploaded.parent, uploaded.applicationId, s.document.id);
    await openReminder(page, s);

    const modal = page.locator('[data-reminder-modal]');
    await expect(modal.locator('[data-reminder-count]')).toHaveText('E-mail dostane 2 rodiče (2 přihlášky).');
    await expect(modal.locator('[data-reminder-recipient]')).toHaveCount(2);
    await expect(modal.locator('[data-reminder-recipients]')).toContainText(fullName(first));
    await expect(modal.locator('[data-reminder-recipients]')).toContainText(fullName(second));
    await expect(modal.locator('[data-reminder-recipients]')).not.toContainText(uploaded.child.lastName);

    // Náhled ukáže, co přečte první rodič: šablona akce, ne text, který by někdo psal.
    await expect(modal.locator('[data-reminder-subject]')).toContainText(SUBJECT);
    await expect(modal.locator('iframe[data-reminder-body]')).toBeVisible();
    expect(await countMailsWithSubject(request, first.parent.email, SUBJECT), 'před odesláním nic nedošlo').toBe(0);

    // Volba konkrétního dokumentu nic nemění na příjemcích (oba mají jen tenhle dokument chybějící) a formulář se přepočítá.
    await modal.locator('select').selectOption(s.document.id);
    await expect(modal.locator('[data-reminder-count]')).toHaveText('E-mail dostane 2 rodiče (2 přihlášky).');
    expect(await countMailsWithSubject(request, second.parent.email, SUBJECT), 'volba dokumentu nic neodeslala').toBe(0);

    // The send button is in the footer of the dialog, outside the body that carries data-reminder-modal.
    await page.getByRole('dialog').locator('[data-reminder-send]').click();
    await expect(page.locator('[data-reminder-sent]')).toHaveText('Urgence odešla 2 rodičům.');
    await expect(page.locator('[data-reminder-modal]')).toHaveCount(0);

    for (const [app, other] of [[first, second], [second, first]] as const) {
      const mail = await waitForMailWithSubject(request, app.parent.email, SUBJECT);
      expect(mail.Text).toContain(fullName(app));
      expect(mail.Text).toContain(`Chybí dokument „${DOCUMENT}“`);
      expect(mail.Text, 'jméno cizího dítěte se do e-mailu nedostane').not.toContain(other.child.lastName);
      expect(mail.Text, 'všechny proměnné jsou doplněné').not.toContain('{{');
    }
    expect(await countMailsWithSubject(request, uploaded.parent.email, SUBJECT), 'rodič, který dokument nahrál, e-mail nedostal').toBe(0);
    problems.assertClean();
  });

  test('když dokument nechybí nikomu, tlačítko u souhrnu zmizí a formulář nic odeslat nenabízí', async ({ page, problems, request }) => {
    const s = await seed(request, 1);
    const [app] = s.apps;
    await api.uploadApplicationDocument(request, app.parent, app.applicationId, s.document.id);

    await useSession(page, s.org);
    await page.goto(`/organizer/camps/${s.camp.campId}?tab=readiness`);
    await waitForAppReady(page);
    await expect(page.locator('[data-tab="readiness"]').getByRole('heading', { level: 2, name: 'Připravenost' })).toBeVisible();
    await expect(page.locator('[data-reminder-open]')).toHaveCount(0);
    problems.assertClean();
  });
});
