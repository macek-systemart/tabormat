import { expect, test, type Page } from '@playwright/test';
import { registerOrganizer, setPrivacyPolicy } from '../../support/api';
import { createMailbox, MAILBOX_SERVER, putMail } from '../../support/greenmail';
import { listInbox } from '../../support/inbox';
import { shot } from '../../support/manual';
import { onPicture, openMain, SAMPLE } from '../../support/manualMain';
import { blur } from '../../support/manualOrganizer';
import { waitForAppReady } from '../../support/ready';
import { scaled } from '../../support/timeouts';

// Demo nastavení pošty nemění ani se k cizím serverům nepřipojuje. Na obrázku jsou servery Seznamu; spojení ověřuje Mailpit a GreenMail stacku.

const MAIL = 'tabornici@example.cz';

async function fillSmtp(page: Page, security: string, host: string, port: string) {
  const form = page.locator('[data-own-smtp-form]');
  await form.getByLabel('Zabezpečení').selectOption(security);
  await form.getByLabel(/^Server \(SMTP\)/).fill(host);
  await form.getByLabel(/^Port/).fill(port);
  await form.getByLabel(/^Uživatelské jméno/).fill(MAIL);
  await form.getByLabel(/^Heslo/).fill('heslo-ke-schrance');
  await form.getByLabel(/^Adresa odesílatele/).fill(MAIL);
  await form.getByLabel(/^Jméno odesílatele/).fill(SAMPLE.organization);
  await blur(page);
}

test('nastavení pošty', async ({ page, request }) => {
  test.setTimeout(240_000);
  const organizer = await registerOrganizer(request, {
    organizationName: SAMPLE.organization,
    contactEmail: SAMPLE.organizer,
    contactPhone: '+420 000 100 200',
    street: 'Lesní 12',
    city: 'Jihlava',
    postalCode: '586 01',
  });
  await setPrivacyPolicy(request, organizer);
  const account = { [organizer.email]: SAMPLE.organizer };
  await page.setViewportSize({ width: 1200, height: 1400 });
  await openMain(page, '/organizer/mail-settings', organizer);
  const sending = page.locator('[data-mail-sending-card]');
  await fillSmtp(page, 'SslOnConnect', 'smtp.seznam.cz', '465');
  await onPicture(page, account);
  await shot(page, 'sprava-posta-odesilani', { of: sending, mark: page.locator('[data-mail-sending-save]') });

  await fillSmtp(page, 'StartTls', 'mailpit', '1025');
  await page.locator('[data-mail-sending-save]').click();
  await expect(page.locator('[data-own-smtp-state]')).toHaveAttribute('data-own-smtp-state', 'verified', { timeout: 50_000 });
  const replies = page.locator('[data-mail-replies-card]');
  await replies.getByRole('radio', { name: /Do mé schránky/ }).check();
  await blur(page);
  await onPicture(page, account);
  await shot(page, 'sprava-posta-odpovedi', { of: replies, mark: page.locator('[data-mail-replies-save]') });

  const card = page.locator('[data-mailbox-card]');
  await page.locator('[data-mailbox-setup]').click();
  const mailbox = await createMailbox();
  const fillMailbox = async (host: string, port: string, login: string) => {
    await card.getByLabel(/^Server \(IMAP\)/).fill(host);
    await card.getByLabel(/^Port/).fill(port);
    await card.getByLabel(/^Uživatelské jméno/).fill(login);
    await card.getByLabel(/^Heslo/).fill(mailbox.password);
    await blur(page);
  };
  await fillMailbox('imap.seznam.cz', '993', MAIL);
  await shot(page, 'sprava-posta-schranka', { of: card, mark: page.locator('[data-mailbox-save]') });
  await card.getByLabel('Zabezpečení').selectOption('StartTls');
  await fillMailbox(MAILBOX_SERVER.host, String(MAILBOX_SERVER.imapPort), mailbox.login);
  await page.locator('[data-mailbox-save]').click();
  await expect(card).toHaveAttribute('data-mailbox-card', 'active', { timeout: 50_000 });

  // Stáhne se jen to, co přijde po ověření schránky; stav pošty se zprávami ukáže víc než prázdný.
  for (const subject of ['Co s sebou na letní tábor', 'Dotaz na odjezd autobusu']) await putMail(mailbox, { recipients: [MAIL], subject });
  await expect.poll(async () => (await listInbox(request, organizer)).length, { timeout: scaled(45_000), message: 'zprávy jsou ve schránce' }).toBe(2);

  await page.reload();
  await waitForAppReady(page);
  await onPicture(page, account);
  await shot(page, 'sprava-posta-stav', { of: page.locator('[data-organizer-mail-status]') });
  const signature = page.locator('[data-mail-signature-card]');
  await shot(page, 'sprava-posta-podpis', { of: signature.locator('> div').filter({ has: page.locator('[data-signature-restore]') }) });
  await shot(page, 'sprava-posta-podpis-nahled', { of: signature.locator('> div').filter({ has: page.locator('[data-signature-preview]') }), padding: 12 });

  const snippets = page.locator('[data-reply-snippets-card]');
  await snippets.locator('[data-reply-snippet-suggestion-add]').first().click();
  await expect(snippets.locator('[data-reply-snippet]')).toHaveCount(1);
  await snippets.locator('[data-reply-snippet-add]').click();
  await snippets.getByLabel('Název').fill('Co s sebou');
  await snippets.getByLabel('Text').fill('Dobrý den,\n\nseznam věcí s sebou najdete v informacích k akci v detailu přihlášky.\n\nS pozdravem');
  await blur(page);
  await shot(page, 'sprava-posta-rychle-odpovedi', { of: snippets.locator('[data-reply-snippet-form]'), mark: snippets.locator('[data-reply-snippet-save]'), padding: 12 });
  await snippets.locator('[data-reply-snippet-cancel]').click();
  await shot(page, 'sprava-posta-upozorneni', { of: page.locator('[data-mail-notify-card]') });
  await shot(page, 'sprava-posta-zmeny', { of: page.locator('[data-change-notification-card]') });
});
