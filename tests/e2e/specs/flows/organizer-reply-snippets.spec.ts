import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { assignInboxMessage, deliverToInbox } from '../../support/inbox';
import { countMailsWithSubject, waitForMailWithSubject } from '../../support/mailpit';
import { waitForAppReady } from '../../support/ready';
import { allowSandboxFrameNotice } from '../../support/sandboxFrame';
import { toast } from '../../support/ui';

// Rychlé odpovědi pořadatele (D-125, W7): správa v Nastavení pošty (navržené s „Přidat“, vlastní, pořadí, smazání s potvrzením) a vložení do hromadného e-mailu, kde se proměnné doplní
// každému rodiči zvlášť. Vložení jen doplní pole formuláře, odešle až člověk. Každý test má vlastního pořadatele (seed přes API).

const card = (page: Page) => page.locator('[data-reply-snippets-card]');
const snippets = (page: Page) => card(page).locator('[data-reply-snippet]');
const snippetNamed = (page: Page, name: string) => snippets(page).filter({ has: page.locator('[data-reply-snippet-name]', { hasText: name }) });

async function openMailSettings(page: Page) {
  await page.goto('/organizer/mail-settings');
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: 'Nastavení pošty' })).toBeVisible();
  await expect(card(page)).toBeVisible();
}

async function addCustom(page: Page, name: string, body: string) {
  await card(page).locator('[data-reply-snippet-add]').click();
  const form = card(page).locator('[data-reply-snippet-form]');
  await form.getByLabel('Název').fill(name);
  await form.getByLabel('Text').fill(body);
  await form.locator('[data-reply-snippet-save]').click();
  await expect(snippetNamed(page, name)).toHaveCount(1);
}

test.describe('rychlé odpovědi', () => {
  test.beforeEach(({ problems }) => allowSandboxFrameNotice(problems));

  test('navržená odpověď se přidá tlačítkem, vlastní jde přidat, přesunout a smazat po potvrzení', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    await useSession(page, org);
    await openMailSettings(page);

    // Nic se pořadateli nezakládá samo: seznam je prázdný a nabízí navržené odpovědi.
    await expect(card(page).locator('[data-reply-snippets-empty]')).toBeVisible();
    await expect(snippets(page)).toHaveCount(0);
    const suggestion = card(page).locator('[data-reply-snippet-suggestion="missing-items"]');
    await expect(suggestion).toContainText('Co chybí');
    await suggestion.locator('[data-reply-snippet-suggestion-add]').click();
    await expect(snippetNamed(page, 'Co chybí')).toHaveCount(1);
    await expect(card(page).locator('[data-reply-snippet-suggestion="missing-items"]'), 'přidaná navržená odpověď se nenabízí znovu').toHaveCount(0);

    // Vlastní odpověď s neznámou proměnnou: editor upozorní, že ji nikdo nevyplní; uložit jde (je to varování, ne zákaz).
    await card(page).locator('[data-reply-snippet-add]').click();
    const form = card(page).locator('[data-reply-snippet-form]');
    await form.getByLabel('Název').fill('Vlastní pozdrav');
    await form.getByLabel('Text').fill('Dobry den, {{childName}} {{nope}}');
    await expect(form.locator('[data-reply-snippet-form-unknown]')).toContainText('{{nope}}');
    await form.getByLabel('Text').fill('Dobry den, {{childName}}.');
    await expect(form.locator('[data-reply-snippet-form-unknown]')).toHaveCount(0);
    await form.locator('[data-reply-snippet-variable="campName"]').click();
    await expect(form.getByLabel('Text')).toHaveValue(/\{\{campName\}\}/);
    await form.locator('[data-reply-snippet-save]').click();
    await expect(snippetNamed(page, 'Vlastní pozdrav')).toHaveCount(1);

    // Pořadí tlačítky (dosáhne na ně klávesnice i telefon): druhá nahoru.
    await expect(snippets(page).nth(1).locator('[data-reply-snippet-name]')).toHaveText('Vlastní pozdrav');
    await page.getByRole('button', { name: 'Posunout Vlastní pozdrav nahoru' }).click();
    await expect(snippets(page).nth(0).locator('[data-reply-snippet-name]')).toHaveText('Vlastní pozdrav');
    await page.reload();
    await waitForAppReady(page);
    await expect(snippets(page).nth(0).locator('[data-reply-snippet-name]'), 'pořadí je uložené').toHaveText('Vlastní pozdrav');

    // Smazání se ptá a zrušení nic nesmaže.
    await snippetNamed(page, 'Vlastní pozdrav').locator('[data-reply-snippet-delete]').click();
    await page.locator('[data-cancel]').click();
    await expect(snippetNamed(page, 'Vlastní pozdrav')).toHaveCount(1);
    await snippetNamed(page, 'Vlastní pozdrav').locator('[data-reply-snippet-delete]').click();
    await page.locator('[data-confirm]').click();
    await expect(snippetNamed(page, 'Vlastní pozdrav')).toHaveCount(0);
    await expect(snippetNamed(page, 'Co chybí')).toHaveCount(1);
    problems.assertClean();
  });

  test('vložení do hromadného e-mailu: proměnné se doplní každému rodiči a odešle až pořadatel', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const first = await api.seedSubmittedApplication(request, camp);
    const second = await api.seedSubmittedApplication(request, camp);
    const marker = api.uid();
    const subject = `e2e Rychlá odpověď ${marker}`;
    await useSession(page, org);
    await openMailSettings(page);
    await addCustom(page, 'Pozdrav s jménem', `Dobry den, {{childName}} ma misto na {{campName}}. ${marker}`);

    await page.goto(`/organizer/camps/${camp.campId}?tab=participants`);
    await waitForAppReady(page);
    await page.getByRole('checkbox', { name: 'Vybrat vše' }).check();
    await page.getByRole('toolbar', { name: 'Hromadné akce' }).getByRole('button', { name: /Odeslat e-mail/ }).click();

    const modal = page.locator('[data-bulk-email-modal]');
    await modal.locator('[data-bulk-email-subject]').fill(subject);
    await modal.locator('[data-reply-snippet-select]').selectOption({ label: 'Pozdrav s jménem' });
    // Vložení jen doplní pole (s proměnnými, ty doplní server každému zvlášť); nic se neodeslalo.
    await expect(modal.locator('[data-bulk-email-body]')).toHaveValue(new RegExp(`\\{\\{childName\\}\\}.*${marker}`, 's'));
    await modal.locator('[data-bulk-email-submit]').click();
    await expect(toast(page, 'E-mail odeslán 2 příjemcům.')).toBeVisible();

    for (const [app, other] of [[first, second], [second, first]] as const) {
      const mail = await waitForMailWithSubject(request, app.parent.email, subject);
      expect(mail.Text).toContain(`Dobry den, ${app.child.firstName} ${app.child.lastName} ma misto na ${camp.name}.`);
      expect(mail.Text).toContain(marker);
      expect(mail.Text, 'jméno cizího dítěte se do e-mailu nedostane').not.toContain(other.child.lastName);
      expect(mail.Text).not.toContain('{{');
    }
    problems.assertClean();
  });

  test('vložení do odpovědi ze schránky: proměnné se doplní z přihlášky a odešle až pořadatel', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const application = await api.seedSubmittedApplication(request, camp);
    const parentEmail = application.parent.email;
    const marker = api.uid();
    const subject = `e2e Dotaz ${marker}`;
    const emailId = await deliverToInbox(request, org, { from: parentEmail, subject, body: 'Dobry den, ptam se, co s sebou.' });
    await assignInboxMessage(request, org, emailId, application.applicationId);
    await useSession(page, org);
    await openMailSettings(page);
    await addCustom(page, 'Pozdrav k dotazu', `Dobry den, k ${'{{childName}}'} na ${'{{campName}}'}. ${marker}`);

    await page.goto(`/organizer/inbox/${emailId}`);
    await waitForAppReady(page);
    await expect(page.locator('[data-inbox-subject]')).toHaveText(subject);
    await page.locator('[data-reply-snippet-select]').selectOption({ label: 'Pozdrav k dotazu' });

    // Vložení jen doplní pole odpovědi, proměnné doplní server z přihlášky; nic se neodeslalo.
    const text = page.getByLabel('Text odpovědi');
    await expect(text).toHaveValue(`Dobry den, k ${application.child.firstName} ${application.child.lastName} na ${camp.name}. ${marker}`);
    await expect(page.locator('[data-reply-snippet-unfilled]'), 'všechny proměnné se podařilo vyplnit').toHaveCount(0);
    expect(await countMailsWithSubject(request, parentEmail, `Re: ${subject}`), 'vložení nic neodeslalo').toBe(0);

    await page.locator('[data-inbox-reply-send]').click();
    await expect(page.locator('[data-inbox-reply-sent]')).toContainText(parentEmail);
    const mail = await waitForMailWithSubject(request, parentEmail, `Re: ${subject}`);
    expect(`${mail.Text}${mail.HTML}`, 'odešel vyplněný text').toContain(`${application.child.firstName} ${application.child.lastName} na ${camp.name}`);
    expect(`${mail.Text}${mail.HTML}`).toContain(marker);
    expect(`${mail.Text}${mail.HTML}`, 'v odeslaném textu nezůstala proměnná').not.toContain('{{');
    problems.assertClean();
  });
});
