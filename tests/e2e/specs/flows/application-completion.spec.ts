import type { APIRequestContext, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { newContextLikeProject } from '../../support/contexts';
import { expect, test } from '../../support/fixtures';
import { watchForProblems } from '../../support/problems';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';
import { checkAllConsents, next } from '../../support/wizard';

// Doplnění přihlášky po „Vyžádat doplnění“ (B-022, B-056, B-100): pořadatel napíše, co doplnit → rodič zprávu vidí
// v detailu přihlášky, „Doplnit přihlášku“ otevře průvodce nad touž přihláškou, rodič upraví údaje, znovu potvrdí
// souhlasy a přihlášku znovu odešle → pořadatel v hlavičce detailu vidí svou žádost i to, že rodič odpověděl, a schválí.
// Zamítnutý dokument rodič v průvodci nahraje znovu. Seed přes API, kroky obou stran přes UI.

const MESSAGE = 'Doplňte prosím zdravotní omezení.\nA velikost trička L.';

async function seed(request: APIRequestContext) {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const app = await api.seedSubmittedApplication(request, camp);
  return { org, camp, app };
}

/** Detail přihlášky rodiče → „Doplnit přihlášku“ → průvodce v režimu doplnění. */
async function openCompletion(parent: Page, campId: string, applicationId: string) {
  await parent.goto(`/parent/applications/${applicationId}`);
  await waitForAppReady(parent);
  await parent.locator('[data-next-step="completion"] [data-next-step-action]').click();
  await expect(parent).toHaveURL(new RegExp(`/parent/camps/${campId}/apply\\?completion=${applicationId}$`));
  await waitForAppReady(parent);
  await expect(parent.locator('[data-completion-request]')).toContainText('Doplňujete přihlášku, kterou vám pořadatel vrátil');
}

/** Odeslání v režimu doplnění: vlastní potvrzení a obrazovka „Doplněná přihláška byla odeslána“. */
async function resubmit(parent: Page, applicationId: string) {
  await expect(parent.getByRole('heading', { level: 1, name: 'Kontrola a odeslání' })).toBeVisible();
  await parent.getByRole('button', { name: 'Odeslat', exact: true }).click();
  const dialog = parent.getByRole('dialog', { name: 'Odeslat doplněnou přihlášku' });
  await expect(dialog).toContainText('Doplněnou přihlášku pošleme pořadateli, který ji znovu posoudí.');
  await dialog.getByRole('button', { name: 'Odeslat doplněnou přihlášku' }).click();
  const success = parent.locator('[data-submit-success]');
  await expect(success.getByRole('heading', { level: 1, name: 'Doplněná přihláška byla odeslána' })).toBeVisible();
  await expect(success.locator('[data-application-detail-button]')).toHaveAttribute('href', `/parent/applications/${applicationId}`);
}

test.describe('doplnění přihlášky', () => {
  test('žádost pořadatele → rodič vidí zprávu, upraví a znovu odešle → pořadatel vidí odpověď a schválí', async ({
    page,
    problems,
    request,
    browser,
  }, testInfo) => {
    test.slow(); // D-148: trvá přes 30 s i v klidu (4 workery), limit 60 s by při cizí zátěži nemíval rezervu
    const { org, camp, app } = await seed(request);
    const orgPage = page;

    await test.step('pořadatel v detailu vyžádá doplnění se zprávou', async () => {
      await useSession(orgPage, org);
      await orgPage.goto(`/organizer/camps/${camp.campId}/participants/${app.applicationId}`);
      await waitForAppReady(orgPage);
      await orgPage.locator('select').filter({ has: orgPage.locator('option', { hasText: 'Změnit stav...' }) }).selectOption('PendingCompletion');
      const dialog = orgPage.getByRole('dialog', { name: 'Vyžádat doplnění' });
      await expect(dialog).toContainText('uvidí ji i v detailu přihlášky');
      await dialog.getByLabel('Zpráva pro rodiče').fill(MESSAGE);
      await dialog.locator('[data-completion-confirm]').click();
      await expect(toast(orgPage, 'Přihláška čeká na doplnění')).toBeVisible();
      // B-100: pořadatel svou žádost vidí pod stavem.
      await expect(orgPage.locator('[data-completion-request] [data-completion-message]')).toHaveText(MESSAGE);
      await expect(orgPage.locator('[data-completion-resubmitted]')).toHaveCount(0);
    });

    const parentContext = await newContextLikeProject(browser, testInfo);
    const parent = await parentContext.newPage();
    const parentProblems = watchForProblems(parent);
    await useSession(parent, app.parent);

    await test.step('rodič v detailu přihlášky vidí zprávu pořadatele a „Doplnit přihlášku“', async () => {
      await parent.goto(`/parent/applications/${app.applicationId}`);
      await waitForAppReady(parent);
      const notice = parent.locator('[data-next-step="completion"]');
      await expect(notice).toContainText('Pořadatel žádá o doplnění přihlášky.');
      await expect(notice.locator('[data-next-step-message]')).toContainText('Zpráva od pořadatele');
      await expect(notice.locator('[data-next-step-message] p.whitespace-pre-line')).toHaveText(MESSAGE);
      await expect(notice.locator('[data-next-step-action]')).toHaveText(/Doplnit přihlášku/);
    });

    await test.step('průvodce nad touž přihláškou: zpráva, údaje z přihlášky, úprava, souhlasy znovu', async () => {
      await openCompletion(parent, camp.campId, app.applicationId);
      await expect(parent.locator('[data-completion-request] [data-completion-message]')).toContainText('A velikost trička L.');
      await expect(parent.locator('[data-restored-draft]')).toHaveCount(0);
      const childStep = parent.locator('[data-step="child-info"]');
      await expect(childStep.getByLabel(/^Příjmení/)).toHaveValue(app.child.lastName);
      await childStep.getByLabel(/^Zdravotní omezení/).fill('Alergie na pyl a ořechy.');
      await next(parent);
      await expect(parent.locator('[data-primary-guardian]').getByLabel(/^Jméno/)).toHaveValue('Jana');
      await next(parent);
      const tshirt = parent.locator(`article[data-custom-field-id="${camp.tshirtField.id}"]`).first().getByLabel(/^Velikost trička/);
      await expect(tshirt).toHaveValue('M');
      await tshirt.selectOption('L');
      await next(parent);
      // D-024: souhlasy se dávají znovu při odeslání.
      await expect(parent.locator('[data-consent-processing] input[type=checkbox]')).not.toBeChecked();
      await checkAllConsents(parent);
      await next(parent);
      // Odeslaný dokument má pořadatel: zůstává, jak je (bez „Odebrat“ a nahrazení).
      const card = parent.locator(`article[data-required-document-id="${camp.requiredDocument.id}"]`);
      await expect(card.locator(`[data-uploaded-document="${camp.requiredDocument.id}"]`)).toContainText('Čeká na kontrolu');
      await expect(card.locator('[data-remove-document]')).toHaveCount(0);
      await expect(card.locator('input[type=file]')).toHaveCount(0);
      await next(parent);
      await resubmit(parent, app.applicationId);
    });

    await test.step('server: tatáž přihláška je zase Nová, s upravenými údaji a datem znovuodeslání', async () => {
      const mine = await (await api.call(request, 'GET', `/api/parents/me/applications?campId=${camp.campId}`, { session: app.parent })).json();
      expect(mine.items.map((a: { applicationId: string }) => a.applicationId), 'žádná druhá přihláška').toEqual([app.applicationId]);
      const detail = await (await api.call(request, 'GET', `/api/applications/${app.applicationId}`, { session: app.parent })).json();
      expect(detail.status).toBe('New');
      expect(detail.resubmittedAt).not.toBeNull();
      const child = await (await api.call(request, 'GET', `/api/applications/${app.applicationId}/child`, { session: app.parent })).json();
      expect(child.healthRestrictions).toBe('Alergie na pyl a ořechy.');
    });

    await test.step('pořadatel vidí svou žádost i odpověď rodiče a přihlášku schválí', async () => {
      await orgPage.reload();
      await waitForAppReady(orgPage);
      // Stav „Nová“ (štítek; dítě se jmenuje Novák…, proto přesná shoda).
      await expect(orgPage.locator('main').getByText('Nová', { exact: true }).first()).toBeVisible();
      await expect(orgPage.locator('[data-completion-request] [data-completion-message]')).toHaveText(MESSAGE);
      await expect(orgPage.locator('[data-completion-resubmitted]')).toContainText('Rodič přihlášku doplnil a znovu odeslal');
      await orgPage.locator('[data-approve-application]').click();
      await orgPage.getByRole('dialog', { name: 'Potvrzení změny stavu' }).getByRole('button', { name: 'Potvrdit' }).click();
      await expect(toast(orgPage, 'Přihláška schválena')).toBeVisible();
      await expect(orgPage.locator('main')).toContainText('Schváleno');
      // Po rozhodnutí je žádost historie: hlavička ji už neukazuje.
      await expect(orgPage.locator('[data-completion-request]')).toHaveCount(0);
    });

    parentProblems.assertClean();
    await parentContext.close();
    problems.assertClean();
  });

  test('zamítnutý dokument: průvodce ukáže důvod, bez nového dokumentu nepustí dál, nahraný znovu se odešle', async ({
    page,
    problems,
    request,
  }) => {
    const { org, camp, app } = await seed(request);
    await api.call(request, 'PATCH', `/api/applications/${app.applicationId}/documents/${app.uploadedDocumentId}/review`, {
      session: org,
      data: { newStatus: 'Rejected', comment: 'Chybí podpis lékaře.' },
    });
    await api.call(request, 'PATCH', `/api/applications/${app.applicationId}/status`, {
      session: org,
      data: { newStatus: 'PendingCompletion' },
    });

    await useSession(page, app.parent);
    await openCompletion(page, camp.campId, app.applicationId);
    // Bez zprávy pořadatele průvodce jen řekne, co dělat.
    await expect(page.locator('[data-completion-request] [data-completion-message]')).toHaveCount(0);
    await next(page);
    await next(page);
    await next(page);
    await checkAllConsents(page);
    await next(page);

    const card = page.locator(`article[data-required-document-id="${camp.requiredDocument.id}"]`);
    await expect(card.locator(`[data-rejected-document="${camp.requiredDocument.id}"]`)).toContainText('Pořadatel dokument zamítl');
    await expect(card.locator('[data-review-comment]')).toHaveText('Chybí podpis lékaře.');
    await next(page);
    await expect(page.getByText(`Dokument „${camp.requiredDocument.name}“ pořadatel zamítl, nahrajte ho znovu.`)).toBeVisible();

    await card.locator('[data-dropzone-input]').setInputFiles({
      name: 'podepsane-potvrzeni.pdf',
      mimeType: 'application/pdf',
      buffer: api.minimalPdf('Podepsane potvrzeni'),
    });
    await expect(card.locator(`[data-uploaded-document="${camp.requiredDocument.id}"]`)).toContainText('podepsane-potvrzeni.pdf');
    await next(page);
    await resubmit(page, app.applicationId);

    const detail = await (await api.call(request, 'GET', `/api/applications/${app.applicationId}`, { session: org })).json();
    expect(detail.status).toBe('New');
    problems.assertClean();
  });
});
