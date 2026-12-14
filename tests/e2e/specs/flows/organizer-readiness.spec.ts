import type { APIRequestContext, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { countMailsWithSubject, waitForMailWithSubject } from '../../support/mailpit';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';

// Připravenost přihlášek (D-124, W7): co ještě chybí, vidí rodič (karta a štítek), pořadatel (záložka „Připravenost“ detailu akce, dlaždice na přehledu) a „Urgovat vybrané“ pošle
// každému rodiči seznam jeho dítěte jedním hromadným e-mailem (proměnné se doplňují po příjemcích, D-125). Každý test má vlastního pořadatele, akci a přihlášky (seed přes API);
// po odeslání přihlášek se přidá další povinný dokument, takže u všech chybí.

const MISSING_DOCUMENT = 'Posudek lékaře';
const NUDGE_SUBJECT = 'Co ještě chybí u přihlášky';

interface Seeded {
  org: api.OrganizerAccount;
  camp: api.OpenCamp;
  apps: api.ApplicationSeed[];
}

async function seedWithMissingDocument(request: APIRequestContext, count: number, campOverrides: Record<string, unknown> = {}): Promise<Seeded> {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org, campOverrides);
  const apps: api.ApplicationSeed[] = [];
  for (let i = 0; i < count; i++) apps.push(await api.seedSubmittedApplication(request, camp));
  await api.addRequiredDocument(request, org, camp.campId, MISSING_DOCUMENT);
  return { org, camp, apps };
}

const fullName = (a: api.ApplicationSeed) => `${a.child.firstName} ${a.child.lastName}`;
const rowOf = (page: Page, a: api.ApplicationSeed) => page.locator('[data-readiness-row]').filter({ hasText: a.child.lastName });

async function openReadiness(page: Page, s: Seeded) {
  await useSession(page, s.org);
  await page.goto(`/organizer/camps/${s.camp.campId}?tab=readiness`);
  await waitForAppReady(page);
  await expect(page.locator('[data-tab="readiness"]').getByRole('heading', { level: 2, name: 'Připravenost' })).toBeVisible();
  await expect(page.locator('[data-readiness-table]')).toBeVisible();
}

test.describe('připravenost přihlášek', () => {
  test('pořadatel vidí, co chybí, a urguje vybrané: každý rodič dostane seznam svého dítěte', async ({ page, problems, request }) => {
    const s = await seedWithMissingDocument(request, 3);
    const [first, second, untouched] = s.apps;
    await openReadiness(page, s);

    await expect(page.locator('[data-readiness-headline]')).toContainText('0 z 3');
    await expect(page.locator('[data-readiness-kind="DocumentMissing"]')).toContainText('3 bez dokumentu');
    await expect(page.locator('[data-readiness-row]')).toHaveCount(3);
    for (const app of s.apps) await expect(rowOf(page, app)).toContainText(`Chybí dokument „${MISSING_DOCUMENT}“`);

    // Souhrn je zároveň filtr: stisknutá volba je vidět a zrušit ji jde „Vymazat filtry“.
    await page.locator('[data-readiness-kind="DocumentMissing"]').click();
    await expect(page.locator('[data-readiness-kind="DocumentMissing"]')).toHaveAttribute('aria-pressed', 'true');
    await page.locator('[data-readiness-clear]').click();
    await expect(page.locator('[data-readiness-kind="DocumentMissing"]')).toHaveAttribute('aria-pressed', 'false');

    await rowOf(page, first).locator('input[type=checkbox]').check();
    await rowOf(page, second).locator('input[type=checkbox]').check();
    await page.locator('[data-readiness-nudge]').click();

    // Formulář hromadného e-mailu s rychlou odpovědí „Co chybí“; nic se neodeslalo, dokud pořadatel nestiskne Odeslat.
    const modal = page.locator('[data-bulk-email-modal]');
    await expect(modal.locator('[data-bulk-email-count]')).toContainText('Odeslat e-mail 2 vybraným účastníkům.');
    await expect(modal.locator('[data-bulk-email-subject]')).toHaveValue(new RegExp(NUDGE_SUBJECT));
    await expect(modal.locator('[data-bulk-email-body]')).toHaveValue(/\{\{missingItems\}\}/);
    expect(await countMailsWithSubject(request, first.parent.email, NUDGE_SUBJECT), 'před odesláním nic nedošlo').toBe(0);

    // Náhled pro jednoho příjemce ukáže, co přečte jeho rodič (seznam jeho dítěte).
    await modal.locator('[data-bulk-email-preview-show]').click();
    await expect(modal.locator('[data-bulk-email-preview-body]')).toContainText(`Chybí dokument „${MISSING_DOCUMENT}“`);
    await expect(modal.locator('[data-bulk-email-preview-body]')).not.toContainText('{{');

    await modal.locator('[data-bulk-email-submit]').click();
    await expect(toast(page, 'E-mail odeslán 2 příjemcům.')).toBeVisible();

    for (const [app, other] of [[first, second], [second, first]] as const) {
      const mail = await waitForMailWithSubject(request, app.parent.email, NUDGE_SUBJECT);
      expect(mail.Subject, 'předmět nese jméno dítěte tohoto rodiče').toContain(fullName(app));
      expect(mail.Text).toContain(fullName(app));
      expect(mail.Text).toContain(`Chybí dokument „${MISSING_DOCUMENT}“`);
      expect(mail.Text, 'jméno cizího dítěte se do e-mailu nedostane').not.toContain(other.child.lastName);
      expect(mail.Text, 'všechny proměnné jsou doplněné').not.toContain('{{');
    }
    expect(await countMailsWithSubject(request, untouched.parent.email, NUDGE_SUBJECT), 'nevybraný rodič e-mail nedostal').toBe(0);
    problems.assertClean();
  });

  // UX review W7: odpověď „nic nechybí“ stála pod dlouhou tabulkou mimo obrazovku a stisk tlačítka vypadal, že nic neudělal. Teď stojí hned nad lištou s tlačítkem.
  test('urgence vybraných, kterým nic nechybí, odpoví hned nad tlačítkem a nabídne napsat i tak', async ({ page, problems, request }) => {
    const s = await seedWithMissingDocument(request, 2);
    const [done] = s.apps;
    const documents = (await (await api.call(request, 'GET', `/api/camps/${s.camp.campId}/required-documents`, { session: s.org })).json()) as Array<{ id: string; name: string }>;
    await api.uploadApplicationDocument(request, done.parent, done.applicationId, documents.find((d) => d.name === MISSING_DOCUMENT)!.id);

    await page.setViewportSize({ width: 390, height: 844 });
    await openReadiness(page, s);
    await rowOf(page, done).locator('input[type=checkbox]').check();
    await page.locator('[data-readiness-nudge]').click();

    const notice = page.locator('[data-floating-action-bar] [data-readiness-nothing-to-urge]');
    await expect(notice).toContainText('nic nechybí');
    await expect(notice, 'odpověď je vidět bez posouvání').toBeInViewport({ ratio: 1 });
    await expect(page.locator('[data-bulk-email-modal]')).toHaveCount(0);

    await notice.locator('[data-readiness-urge-anyway]').click();
    await expect(page.locator('[data-bulk-email-modal] [data-bulk-email-count]')).toContainText('1');
    await expect(notice).toHaveCount(0);
    problems.assertClean();
  });

  test('rodič vidí kartu „Co ještě chybí“ a štítek v seznamu přihlášek; po nahrání zbývá jen čekání na pořadatele', async ({ page, problems, request }) => {
    const s = await seedWithMissingDocument(request, 1);
    const [app] = s.apps;
    const extra = (await (await api.call(request, 'GET', `/api/camps/${s.camp.campId}/required-documents`, { session: s.org })).json()) as Array<{ id: string; name: string }>;
    const missing = extra.find((d) => d.name === MISSING_DOCUMENT)!;

    await useSession(page, app.parent);
    await page.goto('/parent/applications');
    await waitForAppReady(page);
    await expect(page.locator('[data-readiness-badge="missing"]:visible')).toContainText('Chybí 1 položka');

    await page.goto(`/parent/applications/${app.applicationId}`);
    await waitForAppReady(page);
    const card = page.locator('[data-readiness-card]');
    await expect(card).toHaveAttribute('data-readiness-state', 'missing');
    await expect(card.getByRole('heading', { level: 2, name: 'Co ještě chybí' })).toBeVisible();
    await expect(card.locator('[data-readiness-item][data-kind="DocumentMissing"]')).toContainText(MISSING_DOCUMENT);

    // Rodič dokument nahraje (stejné volání jako průvodce): z jeho strany je hotovo, dokument čeká na kontrolu pořadatele.
    await api.uploadApplicationDocument(request, app.parent, app.applicationId, missing.id);
    await page.reload();
    await waitForAppReady(page);
    await expect(page.locator('[data-readiness-card]')).toHaveAttribute('data-readiness-state', 'waiting');
    await expect(page.locator('[data-readiness-card]')).toContainText('Čeká na pořadatele');

    await page.goto('/parent/applications');
    await waitForAppReady(page);
    await expect(page.locator('[data-readiness-badge="done"]:visible')).toContainText('Vše hotovo');
    problems.assertClean();
  });

  test('dlaždice na přehledu: akce do 14 dnů s nepřipravenými přihláškami vede na záložku Připravenost', async ({ page, problems, request }) => {
    const soon = new Date();
    soon.setUTCHours(8, 0, 0, 0);
    soon.setUTCDate(soon.getUTCDate() + 5);
    const end = new Date(soon);
    end.setUTCDate(end.getUTCDate() + 3);
    const s = await seedWithMissingDocument(request, 2, { startDate: soon.toISOString(), endDate: end.toISOString() });

    await useSession(page, s.org);
    await page.goto('/organizer/dashboard');
    await waitForAppReady(page);
    const tile = page.locator('[data-dashboard-link="readiness"]');
    await expect(tile).toContainText('Akce do 14 dnů: nepřipraveno');
    await expect(tile).toContainText('2');
    await tile.click();
    await expect(page).toHaveURL(new RegExp(`/organizer/camps/${s.camp.campId}\\?tab=readiness$`));
    await waitForAppReady(page);
    await expect(page.locator('[data-readiness-row]')).toHaveCount(2);
    problems.assertClean();
  });

  test('dlaždice na přehledu se neukáže, když nic není nepřipraveno', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    await api.seedOpenCamp(request, org);

    await useSession(page, org);
    await page.goto('/organizer/dashboard');
    await waitForAppReady(page);
    await expect(page.locator('[data-dashboard-link]').first()).toBeVisible();
    await expect(page.locator('[data-dashboard-link="readiness"]')).toHaveCount(0);
    problems.assertClean();
  });
});
