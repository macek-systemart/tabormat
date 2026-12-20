import type { APIRequestContext, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { newContextLikeProject } from '../../support/contexts';
import { expect, test } from '../../support/fixtures';
import { scaled } from '../../support/timeouts';
import { waitForMailWithSubject } from '../../support/mailpit';
import { watchForProblems } from '../../support/problems';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';

// Čekací listina (D-128, D-129): zaplněná akce přijme další přihlášky jako náhradníky, kteří místo nedrží. Pořadí se počítá z času
// odeslání; pořadatel nabídne uvolněné místo komukoli z listiny (i mimo pořadí), rodič nabídku přijme (přihláška je zase Nová a místo drží)
// nebo odmítne (zůstává na listině na svém pořadí). Seed přes API, kroky obou stran přes UI, e-maily z Mailpitu.

/** Pořadatel, tábor s jediným místem (a nabídkou na 5 dní) a tři odeslané přihlášky: první místo drží, druhá a třetí jsou náhradníci. */
async function seedFullCamp(request: APIRequestContext, overrides: Record<string, unknown> = {}) {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org, { capacity: 1, waitlistOfferDays: 5, ...overrides });
  const first = await api.seedSubmittedApplication(request, camp);
  const second = await api.seedSubmittedApplication(request, camp);
  const third = await api.seedSubmittedApplication(request, camp);
  return { org, camp, first, second, third };
}

/** Přihláška očima rodiče: stav, pořadí na listině a poslední nabídka místa. */
async function applicationOf(request: APIRequestContext, seed: api.ApplicationSeed) {
  const res = await api.call(request, 'GET', `/api/applications/${seed.applicationId}`, { session: seed.parent });
  return (await res.json()) as { status: string; waitlistPosition: number | null; waitlistOffer: { status: string } | null };
}

function campTab(page: Page, name: string) {
  return page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: new RegExp(name) });
}

/** Záložka Náhradníci akce pořadatele (načte seznam znovu). */
async function openWaitlist(org: Page, campId: string) {
  await org.goto(`/organizer/camps/${campId}?tab=waitlist`);
  await waitForAppReady(org);
  await expect(org.locator('[data-tab="waitlist"]')).toBeVisible();
  await expect(org.locator('[data-waitlist-summary]')).toBeVisible();
}

test.describe('čekací listina', () => {
  test('rodičovský katalog rozlišuje rezervaci a přihlášku i po uzavření akce', async ({ page, problems, request }) => {
    test.setTimeout(scaled(120_000));
    const { org, camp, first, second } = await seedFullCamp(request);
    await api.setApplicationStatus(request, org, first.applicationId, 'Rejected', 'e2e: uvolnění místa');
    await api.call(request, 'POST', `/api/applications/${second.applicationId}/waitlist-offer`, { session: org, expectStatus: 201 });
    await api.call(request, 'PATCH', `/api/camps/${camp.campId}/registration`, { session: org, data: { isOpen: false } });

    await useSession(page, second.parent);
    await page.goto('/parent/camps');
    await waitForAppReady(page);
    await page.getByRole('button', { name: 'Rezervované' }).click();
    await expect(page.locator(`[data-camp-id="${camp.campId}"]`)).toHaveCount(1);
    await expect(page).toHaveURL(/mine=reserved/);
    await page.locator(`[data-camp-id="${camp.campId}"] a[href$="/${camp.campId}"]`).click();
    await page.goBack();
    await expect(page.getByRole('button', { name: 'Rezervované' })).toHaveAttribute('aria-pressed', 'true');
    await expect(page.locator(`[data-camp-id="${camp.campId}"]`)).toHaveCount(1);

    await api.call(request, 'POST', `/api/applications/${second.applicationId}/waitlist-offer/accept`, { session: second.parent });
    await page.getByRole('button', { name: 'Přihlášené' }).click();
    await expect(page.locator(`[data-camp-id="${camp.campId}"]`)).toHaveCount(1);
    await page.getByRole('button', { name: 'Rezervované' }).click();
    await expect(page.locator(`[data-camp-id="${camp.campId}"]`)).toHaveCount(0);
    problems.assertClean();
  });

  test('sourozenci mají jednu kartu akce a po odvolání nabídky už nemají rezervaci', async ({ page, problems, request }) => {
    test.setTimeout(scaled(120_000));
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org, { capacity: 3 });
    const { parent } = await api.seedSubmittedApplication(request, camp);
    await api.seedSubmittedApplication(request, camp, parent);
    const other = await api.seedSubmittedApplication(request, camp);
    const waiting = await api.seedSubmittedApplication(request, camp, parent);
    await api.setApplicationStatus(request, org, other.applicationId, 'Rejected', 'e2e: uvolnění místa');
    await api.call(request, 'POST', `/api/applications/${waiting.applicationId}/waitlist-offer`, { session: org, expectStatus: 201 });

    await useSession(page, parent);
    await page.goto('/parent/camps?mine=reserved');
    await waitForAppReady(page);
    const card = page.locator(`[data-camp-id="${camp.campId}"]`);
    await expect(page.getByRole('button', { name: 'Rezervované' })).toHaveAttribute('aria-pressed', 'true');
    await expect(card).toHaveCount(1);
    await api.setApplicationStatus(request, org, waiting.applicationId, 'Rejected', 'e2e: ukončení nabídky místa');
    await page.reload();
    await waitForAppReady(page);
    await expect(page.getByText(/neodpovídají zadaným filtrům|Momentálně nejsou k dispozici/)).toBeVisible();
    await expect(card).toHaveCount(0);
    await page.getByRole('button', { name: 'Přihlášené' }).click();
    await expect(card).toHaveCount(1);
    problems.assertClean();
  });

  test('plná akce: náhradníci v pořadí → uvolněné místo → nabídka mimo pořadí → rodič ji přijme', async ({ page, problems, request, browser }, testInfo) => {
    // Dlouhý tok se dvěma prohlížeči: v klidu asi 55 s, při plné bráně přesáhl výchozích 60 s (spadl na limitu).
    test.setTimeout(scaled(120_000));
    const { org, camp, first, second, third } = await seedFullCamp(request);
    const orgPage = page;

    await test.step('server: první přihláška drží místo, další dvě jsou náhradníci v pořadí odeslání', async () => {
      expect((await applicationOf(request, first)).status).toBe('New');
      expect(await applicationOf(request, second)).toMatchObject({ status: 'Waitlisted', waitlistPosition: 1, waitlistOffer: null });
      expect(await applicationOf(request, third)).toMatchObject({ status: 'Waitlisted', waitlistPosition: 2 });
      // Rodič náhradníka dostane e-mail „Jste náhradník“ s pořadím (a ne „Přihláška přijata“).
      const mail = await waitForMailWithSubject(request, second.parent.email, 'Jste náhradník');
      expect(mail.Text).toContain('Vaše pořadí: 1');
    });

    const secondContext = await newContextLikeProject(browser, testInfo);
    const secondParent = await secondContext.newPage();
    const secondProblems = watchForProblems(secondParent);
    await useSession(secondParent, second.parent);
    const thirdContext = await newContextLikeProject(browser, testInfo);
    const thirdParent = await thirdContext.newPage();
    const thirdProblems = watchForProblems(thirdParent);
    await useSession(thirdParent, third.parent);

    await test.step('rodič: detail plné akce nabízí „přihlásit jako náhradník“, detail přihlášky říká pořadí', async () => {
      await secondParent.goto(`/parent/camps/${camp.campId}`);
      await waitForAppReady(secondParent);
      await expect(secondParent.locator('[data-apply-link]')).toContainText('Obsazeno — přihlásit jako náhradník');
      await expect(secondParent.locator('[data-camp-waitlist-note]')).toContainText('místo nedrží');
      await secondParent.goto(`/parent/applications/${second.applicationId}`);
      await waitForAppReady(secondParent);
      await expect(secondParent.locator('[data-application-header]')).toContainText('Náhradník — pořadí 1');
      await expect(secondParent.locator('[data-next-step="waitlist"]')).toContainText('žádné nedrží');
      await expect(secondParent.locator('[data-offer-accept]')).toHaveCount(0);
    });

    await test.step('pořadatel: záložka Náhradníci má dva řádky v pořadí a bez volného místa nic nenabídne', async () => {
      await useSession(orgPage, org);
      await orgPage.goto(`/organizer/camps/${camp.campId}`);
      await waitForAppReady(orgPage);
      await expect(campTab(orgPage, 'Náhradníci')).toContainText('(2)');
      await campTab(orgPage, 'Náhradníci').click();
      await waitForAppReady(orgPage);
      await expect(orgPage.locator('[data-waitlist-row]')).toHaveCount(2);
      await expect(orgPage.locator('[data-waitlist-row]').first()).toHaveAttribute('data-waitlist-position', '1');
      await expect(orgPage.locator(`[data-waitlist-row="${second.applicationId}"]`)).toHaveAttribute('data-waitlist-position', '1');
      await expect(orgPage.locator(`[data-waitlist-row="${third.applicationId}"]`)).toHaveAttribute('data-waitlist-position', '2');
      await expect(orgPage.locator('[data-waitlist-free-places]')).toHaveText('0 z 1');
      await expect(orgPage.locator('[data-waitlist-offer-days]')).toHaveText('5 dní');
      await expect(orgPage.locator('[data-waitlist-help]')).toContainText('i mimo pořadí');
      await expect(orgPage.locator(`[data-offer-place="${second.applicationId}"]`)).toBeDisabled();
      await expect(orgPage.locator(`[data-offer-place="${third.applicationId}"]`)).toBeDisabled();
      await expect(orgPage.locator(`[data-waitlist-row="${third.applicationId}"] [data-offer-blocked]`)).toContainText('Není volné místo');
    });

    await test.step('místo se uvolní (pořadatel zamítne první přihlášku): pořadatel dostane e-mail a dlaždici na přehledu', async () => {
      await api.setApplicationStatus(request, org, first.applicationId, 'Rejected', 'e2e: uvolnění místa');
      const mail = await waitForMailWithSubject(request, org.email, 'Uvolnilo se místo');
      expect(mail.Text).toContain('Volných míst: 1, náhradníků čeká: 2');
      expect(mail.Text).toContain('?tab=waitlist');
      await orgPage.goto('/organizer/dashboard');
      await waitForAppReady(orgPage);
      const waitlistTile = orgPage.locator('a[data-dashboard-link="waitlist"]');
      await expect(waitlistTile).toContainText('Volné místo');
      await expect(waitlistTile).toHaveAttribute('href', `/organizer/camps/${camp.campId}?tab=waitlist`);
    });

    await test.step('pořadatel nabídne místo třetímu v pořadí (mimo pořadí): potvrzení to řekne, e-mail odejde', async () => {
      await orgPage.locator('a[data-dashboard-link="waitlist"]').click();
      await waitForAppReady(orgPage);
      await expect(orgPage.locator('[data-waitlist-free-places]')).toHaveText('1 z 1');
      await orgPage.locator(`[data-offer-place="${third.applicationId}"]`).click();
      const dialog = orgPage.getByRole('dialog', { name: 'Nabídnout místo?' });
      await expect(dialog).toContainText('mimo pořadí');
      await expect(dialog).toContainText('5 dní');
      await dialog.locator('[data-confirm]').click();
      await expect(toast(orgPage, 'Nabídka místa byla odeslána rodiči.')).toBeVisible();
      const row = orgPage.locator(`[data-waitlist-row="${third.applicationId}"]`);
      await expect(row.locator('[data-waitlist-offer]')).toContainText('Čeká na odpověď');
      // Otevřená nabídka drží místo: druhému v pořadí už nic nabídnout nejde.
      await expect(orgPage.locator('[data-waitlist-free-places]')).toHaveText('0 z 1');
      await expect(orgPage.locator(`[data-offer-place="${second.applicationId}"]`)).toBeDisabled();
      const mail = await waitForMailWithSubject(request, third.parent.email, 'Nabízíme Vám místo');
      expect(mail.Text).toContain('rezervované do');
    });

    await test.step('rodič: nabídka s tlačítky, „Přijmout místo“ vrátí přihlášku jako Novou, která místo drží', async () => {
      await thirdParent.goto(`/parent/applications/${third.applicationId}`);
      await waitForAppReady(thirdParent);
      const offer = thirdParent.locator('[data-next-step="waitlist-offer"]');
      await expect(offer).toContainText('Pořadatel vám nabízí místo');
      await expect(offer).toContainText('rezervované do');
      await offer.locator('[data-offer-accept]').click();
      await expect(toast(thirdParent, 'Místo je vaše')).toBeVisible();
      await expect(thirdParent.locator('[data-application-header]')).toContainText('Nová');
      await expect(thirdParent.locator('[data-offer-accept]')).toHaveCount(0);
      expect(await applicationOf(request, third)).toMatchObject({ status: 'New', waitlistPosition: null });
    });

    await test.step('pořadatel: místo je zase obsazené, druhý náhradník je dál první na listině', async () => {
      await openWaitlist(orgPage, camp.campId);
      await expect(orgPage.locator('[data-waitlist-row]')).toHaveCount(1);
      await expect(orgPage.locator(`[data-waitlist-row="${second.applicationId}"]`)).toHaveAttribute('data-waitlist-position', '1');
      await expect(orgPage.locator('[data-waitlist-free-places]')).toHaveText('0 z 1');
      await expect(orgPage.locator(`[data-offer-place="${second.applicationId}"]`)).toBeDisabled();
      expect(await applicationOf(request, second)).toMatchObject({ status: 'Waitlisted', waitlistPosition: 1 });
    });

    problems.assertClean();
    secondProblems.assertClean();
    thirdProblems.assertClean();
    await secondContext.close();
    await thirdContext.close();
  });

  test('odmítnutá nabídka: rodič zůstává na listině na svém pořadí a pořadatel se to dozví', async ({ page, problems, request, browser }, testInfo) => {
    const { org, camp, first, second } = await seedFullCamp(request);
    await api.setApplicationStatus(request, org, first.applicationId, 'Rejected', 'e2e: uvolnění místa');
    await api.call(request, 'POST', `/api/applications/${second.applicationId}/waitlist-offer`, { session: org, expectStatus: 201 });

    const parentContext = await newContextLikeProject(browser, testInfo);
    const parent = await parentContext.newPage();
    const parentProblems = watchForProblems(parent);
    await useSession(parent, second.parent);

    await test.step('rodič odmítnutí potvrdí a dál čeká na svém pořadí', async () => {
      await parent.goto(`/parent/applications/${second.applicationId}`);
      await waitForAppReady(parent);
      await parent.locator('[data-offer-decline]').click();
      const dialog = parent.getByRole('dialog', { name: 'Odmítnout nabízené místo?' });
      await expect(dialog).toContainText('zůstanete na svém pořadí');
      await dialog.getByRole('button', { name: 'Odmítnout místo' }).click();
      await expect(toast(parent, 'Místo jste odmítli')).toBeVisible();
      await expect(parent.locator('[data-application-header]')).toContainText('Náhradník — pořadí 1');
      await expect(parent.locator('[data-next-step="waitlist"]')).toContainText('Místo jste odmítli');
      await expect(parent.locator('[data-offer-accept]')).toHaveCount(0);
      expect(await applicationOf(request, second)).toMatchObject({ status: 'Waitlisted', waitlistPosition: 1, waitlistOffer: { status: 'Declined' } });
    });

    await test.step('pořadatel dostane e-mail, vidí odmítnutou nabídku a může místo nabídnout znovu', async () => {
      const mail = await waitForMailWithSubject(request, org.email, 'Rodič odmítl nabídnuté místo');
      expect(mail.Text).toContain('Přihláška zůstává mezi náhradníky');
      await useSession(page, org);
      await openWaitlist(page, camp.campId);
      const row = page.locator(`[data-waitlist-row="${second.applicationId}"]`);
      await expect(row.locator('[data-waitlist-offer]')).toContainText('Odmítnuto');
      await expect(page.locator('[data-waitlist-free-places]')).toHaveText('1 z 1');
      await expect(row.locator('[data-offer-place]')).toBeEnabled();
    });

    problems.assertClean();
    parentProblems.assertClean();
    await parentContext.close();
  });

  // D-133: volné místo, na které čekají náhradníci, je pro nově příchozího obsazené (nepředběhne listinu), a zamítnutý náhradník se nedá schválit mimo listinu, jen vrátit na původní pořadí.
  test('volné místo patří náhradníkům; zamítnutý náhradník se vrátí na listinu na původní pořadí', async ({ page, problems, request, browser }, testInfo) => {
    const { org, camp, first, second, third } = await seedFullCamp(request);
    const orgPage = page;
    await api.call(request, 'POST', `/api/applications/${first.applicationId}/cancel`, { session: first.parent });

    await test.step('server a rodič: místo je volné, ale nový zájemce se může přihlásit jen jako náhradník', async () => {
      const detail = (await (await api.call(request, 'GET', `/api/camps/${camp.campId}`)).json()) as { isFull: boolean; isRegistrationOpen: boolean };
      expect(detail).toMatchObject({ isFull: true, isRegistrationOpen: true });
      const newcomerContext = await newContextLikeProject(browser, testInfo);
      const newcomerPage = await newcomerContext.newPage();
      const newcomerProblems = watchForProblems(newcomerPage);
      await useSession(newcomerPage, await api.registerParent(request));
      await newcomerPage.goto(`/parent/camps/${camp.campId}`);
      await waitForAppReady(newcomerPage);
      await expect(newcomerPage.locator('[data-apply-link]')).toContainText('Obsazeno — přihlásit jako náhradník');
      await expect(newcomerPage.locator('[data-camp-waitlist-note]')).toContainText('na volná čekají dřívější náhradníci');
      newcomerProblems.assertClean();
      await newcomerContext.close();
    });

    await test.step('pořadatel: zamítnutý náhradník nedržel místo, hlavička nabízí jen návrat mezi náhradníky', async () => {
      await api.setApplicationStatus(request, org, second.applicationId, 'Rejected', 'e2e: zamítnutí náhradníka');
      expect(await applicationOf(request, third)).toMatchObject({ status: 'Waitlisted', waitlistPosition: 1 });
      await useSession(orgPage, org);
      await orgPage.goto(`/organizer/camps/${camp.campId}/participants/${second.applicationId}`);
      await waitForAppReady(orgPage);
      await expect(orgPage.locator('[data-rejected-from-waitlist]')).toContainText('přihláška nedržela místo');
      const statusSelect = orgPage.locator('select').filter({ has: orgPage.locator('option', { hasText: 'Změnit stav...' }) });
      await expect(statusSelect.locator('option')).toHaveText(['Změnit stav...', 'Vrátit mezi náhradníky']);
    });

    await test.step('pořadatel vrátí přihlášku na listinu: je zase první, rodič dostane e-mail s pořadím', async () => {
      const statusSelect = orgPage.locator('select').filter({ has: orgPage.locator('option', { hasText: 'Změnit stav...' }) });
      await statusSelect.selectOption('Waitlisted');
      const confirm = orgPage.getByRole('dialog', { name: 'Vrátit mezi náhradníky' });
      await expect(confirm).toContainText('na pořadí, které měla');
      await confirm.getByRole('button', { name: 'Potvrdit' }).click();
      await expect(toast(orgPage, 'Přihláška je znovu mezi náhradníky')).toBeVisible();
      await expect(orgPage.getByText('Náhradník — pořadí 1').first()).toBeVisible();
      expect(await applicationOf(request, second)).toMatchObject({ status: 'Waitlisted', waitlistPosition: 1 });
      expect(await applicationOf(request, third)).toMatchObject({ status: 'Waitlisted', waitlistPosition: 2 });
    });

    problems.assertClean();
  });

  test('akce bez čekací listiny: plná akce přihlášku odmítá jako dřív', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org, { capacity: 1, allowWaitlist: false });
    await api.seedSubmittedApplication(request, camp);
    const parent = await api.registerParent(request);

    // Server: ani koncept na plnou akci bez listiny nevznikne.
    const refused = await api.call(request, 'POST', `/api/camps/${camp.campId}/applications`, { session: parent, expectStatus: 400 });
    expect((await refused.json()).error).toBeTruthy();

    // Rodič: detail říká „Obsazeno“ bez tlačítka a průvodce se neotevře.
    await useSession(page, parent);
    await page.goto(`/parent/camps/${camp.campId}`);
    await waitForAppReady(page);
    await expect(page.locator('[data-camp-unavailable]')).toContainText('Všechna místa jsou obsazená');
    await expect(page.locator('[data-apply-link]')).toHaveCount(0);
    await page.goto(`/parent/camps/${camp.campId}/apply`);
    await waitForAppReady(page);
    await expect(page.locator('[data-camp-full]')).toBeVisible();

    // Pořadatel: záložka Náhradníci tu není (listina je vypnutá a nikdo nečeká).
    await useSession(page, org);
    await page.goto(`/organizer/camps/${camp.campId}`);
    await waitForAppReady(page);
    await expect(page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Náhradníci/ })).toHaveCount(0);
    problems.assertClean();
  });
});
