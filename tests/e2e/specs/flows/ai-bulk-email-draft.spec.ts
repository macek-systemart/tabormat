import type { APIRequestContext, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { countMailsWithSubject, waitForMailWithSubject } from '../../support/mailpit';
import { callMcpTool, connectViaApi, disconnectApps } from '../../support/oauth';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';

// Koncept hromadného e-mailu od AI asistenta (D-126, W7): nástroj `draft_bulk_email` uloží koncept a NEODEŠLE nic. Pořadatel ho vidí na kartě „Koncept od AI asistenta“ (komu, předmět a text,
// náhled pro jednoho rodiče), může ho zahodit, nebo ho „Upravit a odeslat“ z formuláře hromadného e-mailu; teprve odeslání člověkem zařadí e-maily rodičům (jeden na adresu, proměnné po
// příjemcích) a koncept zavře. Tlačítko „Použít“ tu není. Každý test má vlastního pořadatele a akci a po sobě odpojí AI aplikaci.

const MISSING_DOCUMENT = 'Posudek lékaře';

interface Seeded {
  org: api.OrganizerAccount;
  camp: api.OpenCamp;
  apps: api.ApplicationSeed[];
}

async function seed(request: APIRequestContext): Promise<Seeded> {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const apps = [await api.seedSubmittedApplication(request, camp), await api.seedSubmittedApplication(request, camp)];
  await api.addRequiredDocument(request, org, camp.campId, MISSING_DOCUMENT);
  return { org, camp, apps };
}

async function draftViaAssistant(request: APIRequestContext, s: Seeded, clientName: string, subject: string, body: string): Promise<void> {
  const { tokens } = await connectViaApi(request, s.org, clientName, 'Write');
  const called = await callMcpTool(request, tokens.access_token, 'draft_bulk_email', {
    campId: s.camp.campId,
    applicationIds: s.apps.map((a) => a.applicationId),
    subject,
    body,
  });
  expect(called, 'nástroj uložil koncept').toEqual({ status: 200, isError: false });
}

async function openParticipants(page: Page, s: Seeded) {
  await useSession(page, s.org);
  await page.goto(`/organizer/camps/${s.camp.campId}?tab=participants`);
  await waitForAppReady(page);
}

const draftCard = (page: Page) => page.locator('[data-proposal][data-proposal-kind="bulk_email"]');

test.describe('koncept hromadného e-mailu od AI', () => {
  test('koncept nic neodešle: karta ukáže text a náhled, „Použít“ není a rodiče e-mail nedostali', async ({ page, request, problems }) => {
    const s = await seed(request);
    const clientName = api.e2eName('Claude').slice(0, 60);
    const subject = `e2e Koncept AI ${api.uid()}`;
    try {
      await draftViaAssistant(request, s, clientName, subject, 'Dobry den, {{guardianName}}, u {{childName}} chybi: {{missingItems}}');
      await openParticipants(page, s);

      const card = draftCard(page);
      await expect(card).toBeVisible();
      await expect(page.locator('[data-proposals]').getByRole('heading', { level: 2, name: 'Koncept od AI asistenta' })).toBeVisible();
      await expect(card.locator('[data-proposal-title]')).toContainText('Koncept hromadného e-mailu');
      await expect(card.locator('[data-proposal-recipients]')).toContainText('Nic se neodeslalo');
      await expect(card.locator('[data-proposal-recipients]')).toContainText('e-mailů k odeslání: 2');
      await expect(card.locator('[data-proposal-field="subject"]')).toContainText(subject);
      await expect(card.locator('[data-proposal-field="body"]')).toContainText('{{missingItems}}');
      await expect(card.locator('[data-proposal-apply]'), 'koncept se jedním kliknutím neodešle').toHaveCount(0);
      await expect(card.locator('[data-proposal-open-draft]')).toBeVisible();

      // Náhled pro jednoho příjemce ukáže, co přečte jeho rodič.
      await card.locator('[data-bulk-email-preview-show]').click();
      await expect(card.locator('[data-bulk-email-preview-body]')).toContainText(`Chybí dokument „${MISSING_DOCUMENT}“`);
      await expect(card.locator('[data-bulk-email-preview-body]')).not.toContainText('{{');

      for (const app of s.apps) {
        expect(await countMailsWithSubject(request, app.parent.email, subject), 'rodič e-mail nedostal').toBe(0);
      }
      problems.assertClean();
    } finally {
      await disconnectApps(request, s.org, [clientName]);
    }
  });

  test('na stránce AI asistenta je u konceptu odkaz na akci, ne tlačítko bez účinku', async ({ page, request, problems }) => {
    const s = await seed(request);
    const clientName = api.e2eName('Claude').slice(0, 60);
    const subject = `e2e Koncept na stránce asistenta ${api.uid()}`;
    try {
      await draftViaAssistant(request, s, clientName, subject, 'Dobry den, {{childName}}.');
      await useSession(page, s.org);
      await page.goto('/ai-asistent');
      await waitForAppReady(page);

      const card = draftCard(page);
      await expect(card).toBeVisible();
      await expect(card.locator('[data-proposal-open-draft]'), 'tahle stránka formulář neotevře, tlačítko by nic neudělalo').toHaveCount(0);
      await expect(card.locator('[data-proposal-apply]')).toHaveCount(0);
      await card.locator('[data-proposal-open-draft-link]').click();
      await waitForAppReady(page);
      await expect(page).toHaveURL(new RegExp(`/organizer/camps/${s.camp.campId}\\?tab=participants`));
      await expect(draftCard(page).locator('[data-proposal-open-draft]'), 'na stránce akce je tlačítko, které formulář otevře').toBeVisible();
      for (const app of s.apps) {
        expect(await countMailsWithSubject(request, app.parent.email, subject), 'rodič e-mail nedostal').toBe(0);
      }
      problems.assertClean();
    } finally {
      await disconnectApps(request, s.org, [clientName]);
    }
  });

  test('„Zahodit“ koncept zruší a nic se neodešle', async ({ page, request, problems }) => {
    const s = await seed(request);
    const clientName = api.e2eName('Claude').slice(0, 60);
    const subject = `e2e Zahozený koncept ${api.uid()}`;
    try {
      await draftViaAssistant(request, s, clientName, subject, 'Dobry den, {{childName}}.');
      await openParticipants(page, s);
      await expect(draftCard(page)).toBeVisible();

      await draftCard(page).locator('[data-proposal-discard]').click();
      await expect(draftCard(page)).toHaveCount(0);
      await page.reload();
      await waitForAppReady(page);
      await expect(draftCard(page), 'zahozený koncept se nevrátí').toHaveCount(0);
      for (const app of s.apps) {
        expect(await countMailsWithSubject(request, app.parent.email, subject)).toBe(0);
      }
      problems.assertClean();
    } finally {
      await disconnectApps(request, s.org, [clientName]);
    }
  });

  test('„Upravit a odeslat“: pořadatel text přečte, upraví a odešle; rodiče dostanou své seznamy a koncept zmizí', async ({ page, request, problems }) => {
    const s = await seed(request);
    const [first, second] = s.apps;
    const clientName = api.e2eName('Claude').slice(0, 60);
    const subject = `e2e Odeslaný koncept ${api.uid()}`;
    const added = `Pripisek pořadatele ${api.uid()}`;
    try {
      await draftViaAssistant(request, s, clientName, subject, 'Dobry den, {{guardianName}}, u {{childName}} chybi: {{missingItems}}');
      await openParticipants(page, s);

      await draftCard(page).locator('[data-proposal-open-draft]').click();
      const modal = page.locator('[data-bulk-email-modal]');
      await expect(modal.locator('[data-bulk-email-draft-note]')).toContainText('Nic se neodeslalo');
      await expect(modal.locator('[data-bulk-email-count]')).toContainText('Odeslat e-mail 2 vybraným účastníkům.');
      await expect(modal.locator('[data-bulk-email-subject]')).toHaveValue(subject);
      const body = modal.locator('[data-bulk-email-body]');
      await expect(body).toHaveValue(/\{\{missingItems\}\}/);
      await body.fill(`${await body.inputValue()}\n\n${added}`);
      await modal.locator('[data-bulk-email-submit]').click();
      await expect(toast(page, 'E-mail odeslán 2 příjemcům.')).toBeVisible();

      for (const [app, other] of [[first, second], [second, first]] as const) {
        const mail = await waitForMailWithSubject(request, app.parent.email, subject);
        expect(mail.Text, 'odešel text, který pořadatel odeslal, i s jeho dodatkem').toContain(added);
        expect(mail.Text).toContain(`${app.child.firstName} ${app.child.lastName}`);
        expect(mail.Text).toContain(`Chybí dokument „${MISSING_DOCUMENT}“`);
        expect(mail.Text, 'jméno cizího dítěte se do e-mailu nedostane').not.toContain(other.child.lastName);
        expect(mail.Text).not.toContain('{{');
        expect(await countMailsWithSubject(request, app.parent.email, subject), 'jeden e-mail na rodiče').toBe(1);
      }

      // Koncept je odeslaný a zavřený: po obnovení stránky už není nabízen.
      await page.reload();
      await waitForAppReady(page);
      await expect(draftCard(page)).toHaveCount(0);
      problems.assertClean();
    } finally {
      await disconnectApps(request, s.org, [clientName]);
    }
  });
});
