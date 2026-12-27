import type { Locator, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { catalogWords } from '../../support/eventWords';
import { expect, test } from '../../support/fixtures';
import { expectOrganizerSender, waitForMail } from '../../support/mailpit';
import { seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { captureDownload, toast } from '../../support/ui';
import { checkAllConsents, fillChild, fillGuardian, next, submitWizard } from '../../support/wizard';

// Rodič přes UI: katalog → detail tábora → průvodce přihláškou (dítě, zástupci, vlastní pole, souhlasy, dokumenty,
// kontrola) → odeslání → potvrzovací e-mail → moje přihlášky → detail → doplnění dokumentu → moje děti.


interface ParentCamp extends api.OpenCamp {
  org: api.OrganizerAccount;
  secondDocument: api.RequiredDocument;
}

async function seedParentCamp(request: Parameters<typeof api.seedOpenCamp>[0]): Promise<ParentCamp> {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  // Druhý dokument není povinný k odeslání (submissionRequired=false): rodič ho smí doplnit až v detailu přihlášky.
  const secondDocument = await api.addRequiredDocument(request, org, camp.campId, 'Kopie kartičky pojišťovny', false);
  return { ...camp, org, secondDocument };
}

function applicationRow(page: Page, applicationId: string): Locator {
  return page.locator(`tr[data-application-row][data-application-id="${applicationId}"]`);
}

test.describe('přihláška dítěte', () => {
  test('katalog → detail → průvodce → odeslání → e-mail → moje přihlášky → detail → doplnění dokumentu → moje děti', async ({
    page,
    problems,
    request,
  }) => {
    const camp = await seedParentCamp(request);
    const parent = await api.registerParent(request);
    const child = api.newChild();

    await useSession(page, parent);
    await page.goto('/parent/camps');
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: `Katalog ${(await catalogWords(request)).genitive}` })).toBeVisible();

    // Katalog: vyhledání tábora podle názvu.
    await page.getByRole('textbox', { name: /^Hledat .+\.\.\.$/ }).fill(camp.name);
    const card = page.locator(`[data-camp-id="${camp.campId}"]`);
    await expect(card).toBeVisible();
    await expect(card.getByRole('heading', { name: camp.name })).toBeVisible();
    await card.getByRole('link', { name: /Zobrazit detail/ }).click();

    // Detail tábora.
    await expect(page).toHaveURL(new RegExp(`/parent/camps/${camp.campId}$`));
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: camp.name })).toBeVisible();
    await page.locator('[data-apply-link]').click();
    await expect(page).toHaveURL(new RegExp(`/parent/camps/${camp.campId}/apply$`));
    await waitForAppReady(page);

    // Krok 1: validace a vyplnění dítěte. Odmítnuté „Další“ řekne, kolik polí chybí, a dá fokus na první z nich.
    await next(page);
    await expect(page.getByText('Jméno je povinné')).toBeVisible();
    await expect(page.locator('[data-wizard-invalid-summary]')).toHaveText('Doplňte nebo opravte 6 polí.');
    await expect(page.locator('[data-step="child-info"]').getByLabel(/^Jméno/)).toBeFocused();
    const wrongChecksum = child.birthNumber.replace(/\d$/, (d) => String((Number(d) + 1) % 10));
    await page.locator('[data-step="child-info"]').getByLabel(/^Rodné číslo/).fill(wrongChecksum);
    await next(page);
    await expect(page.getByText('Rodné číslo nemá platný kontrolní součet (není dělitelné 11)')).toBeVisible();
    await fillChild(page, child);
    await next(page);

    // Krok 2: zástupce.
    await fillGuardian(page, parent);
    await next(page);

    // Krok 3: doplňující údaje (vlastní pole pořadatele).
    await expect(page.getByRole('heading', { level: 1, name: 'Doplňující údaje' })).toBeVisible();
    await expect.soft(page.locator('article[data-custom-field-id]'), 'každé vlastní pole je v průvodci jen jednou').toHaveCount(1);
    const tshirt = page.locator(`article[data-custom-field-id="${camp.tshirtField.id}"]`).first();
    // Název pole pořadatele je popiskem samotného výběru (přístupné jméno), ne nadpisem vedle obecného „Vyberte možnost“.
    await expect(tshirt.getByLabel(/^Velikost trička/)).toBeVisible();
    await next(page);
    await expect(page.getByText('Pole „Velikost trička“ je povinné')).toBeVisible();
    await tshirt.getByLabel(/^Velikost trička/).selectOption('M');
    await next(page);

    // Krok 4: souhlasy (bez souhlasu se zpracováním nejde pokračovat — „Další“ řekne, co chybí, a fokus skočí na
    // první nezaškrtnutý souhlas), podmínky tábora v modálu. Popisky souhlasů jsou vlastní texty pořadatele.
    await next(page);
    await expect(page.locator('#consent-error-dataProcessing')).toHaveText('Pro pokračování potvrďte tento souhlas');
    await expect(page.locator('[data-consent-processing] input[type=checkbox]')).toBeFocused();
    await expect(page.getByLabel(api.E2E_LEGAL.dataProcessing)).toBeVisible();
    await expect(page.getByLabel(api.E2E_LEGAL.privacyPolicyConsent)).toBeVisible();
    await expect(page.getByRole('heading', { level: 1, name: 'Souhlasy' })).toBeVisible();
    await page.locator('[data-show-terms]').click();
    const terms = page.getByRole('dialog', { name: 'Celé znění souhlasu' });
    await expect(terms.locator('[data-consent-document]')).toHaveAttribute('tabindex', '0');
    await expect(terms.locator('[data-consent-full-text]')).toContainText('kartičku pojišťovny');
    await terms.getByRole('button', { name: 'Zavřít' }).last().click();
    await checkAllConsents(page);
    await page.locator('[data-parent-note]').getByLabel(/^Poznámka rodiče/).fill('Tomáš je poprvé na táboře.');
    await next(page);

    // Krok 5: dokumenty — povinný k odeslání nahrát hned (bez něj průvodce nepustí dál), volitelný „Nahrát později“
    // a doplnit v detailu.
    await expect(page.getByRole('heading', { level: 1, name: 'Dokumenty' })).toBeVisible();
    await next(page);
    await expect(page.getByText(`Dokument „${camp.requiredDocument.name}“ je povinný pro odeslání přihlášky.`)).toBeVisible();
    await expect(page.getByText(`Dokument „${camp.secondDocument.name}“ je povinný pro odeslání přihlášky.`)).toHaveCount(0);
    const camera = page.getByLabel(`Vyfotit dokument: ${camp.requiredDocument.name}`, { exact: true });
    await expect(camera).toHaveAttribute('capture', 'environment');
    await expect(camera).toHaveAttribute('accept', 'image/*');
    const picker = page.getByLabel(`Vybrat soubor: ${camp.requiredDocument.name}`, { exact: true });
    await expect(picker).not.toHaveAttribute('capture');
    await expect(picker).toHaveAttribute('accept', /\.pdf/);
    await picker.setInputFiles({ name: 'bezinfekcnost.pdf', mimeType: 'application/pdf', buffer: api.minimalPdf('Bezinfekcnost') });
    await expect(page.locator(`[data-uploaded-document="${camp.requiredDocument.id}"]`)).toContainText('bezinfekcnost.pdf');
    // B-147: v průvodci bez toastu (přežil až do Kontroly); nahrání ohlásí stavová oblast kroku.
    await expect(page.locator('[data-upload-announcement]')).toHaveText(`Dokument „${camp.requiredDocument.name}“ je nahraný: bezinfekcnost.pdf.`);
    await expect(toast(page, 'Dokument byl úspěšně nahrán.')).toHaveCount(0);
    // Povinný je nahraný, chybí jen volitelný: teď „Nahrát později“ dává smysl (B-082).
    await page.locator('[data-skip-documents]').click();

    // Krok 6: kontrola a odeslání.
    await expect(page.locator('[data-review-section="child-info"]')).toContainText(`${child.firstName} ${child.lastName}`);
    await expect(page.locator('[data-review-section="guardians"]')).toContainText('Jana Nováková');
    await expect(page.locator('[data-review-section="custom-fields"]')).toContainText('M');
    await expect(page.locator('[data-review-section="documents"]')).toContainText('Nahráno');
    await expect(page.locator('[data-review-section="documents"]')).toContainText('Nenahráno');
    const applicationId = await submitWizard(page);

    // Potvrzovací e-mail rodiči.
    const mail = await waitForMail(request, parent.email, 'Přihláška přijata ke zpracování');
    expect(mail.Subject).toBe(`Přihláška přijata ke zpracování – ${camp.name}`);
    // E-mail odešel SMTP instance a odpověď rodiče by šla na kontaktní e-mail pořadatele.
    await expectOrganizerSender(request, mail, { replyTo: camp.org.email, replyToName: camp.org.organizationName });

    // Moje přihlášky → detail.
    await page.locator('[data-my-applications-button]').click();
    await expect(page).toHaveURL(/\/parent\/applications$/);
    await waitForAppReady(page);
    const row = applicationRow(page, applicationId);
    await expect(row).toContainText(camp.name);
    await expect(row).toContainText(`${child.firstName} ${child.lastName}`);
    await row.locator('a[data-open-detail]').click();
    await expect(page).toHaveURL(new RegExp(`/parent/applications/${applicationId}$`));
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: camp.name })).toBeVisible();
    await expect(page.locator('[data-application-header]')).toContainText(`${child.firstName} ${child.lastName}`);

    // Doplnění druhého dokumentu v detailu.
    await page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Dokumenty/ }).click();
    const second = page.locator(`[data-tab-content="documents"] article[data-required-document-id="${camp.secondDocument.id}"]`);
    await expect(second.locator('[data-doc-not-uploaded]')).toBeVisible();
    // Playwright supplies the image; which native app opens is a decision of the phone.
    const photograph = second.getByLabel(`Vyfotit dokument: ${camp.secondDocument.name}`, { exact: true });
    await expect(photograph).toHaveAttribute('capture', 'environment');
    await expect(second.getByLabel(`Vybrat soubor: ${camp.secondDocument.name}`, { exact: true })).not.toHaveAttribute('capture');
    await photograph.setInputFiles({ name: 'karticka.png', mimeType: 'image/png', buffer: api.tinyPng() });
    await expect(second.locator('[data-doc-uploaded]')).toBeVisible();
    await expect(toast(page, 'Dokument byl úspěšně nahrán.')).toBeVisible();
    const docs = await (await api.call(request, 'GET', `/api/applications/${applicationId}/documents`, { session: parent })).json();
    expect(docs.map((d: { fileName: string }) => d.fileName).sort()).toEqual(['bezinfekcnost.pdf', 'karticka.png']);

    // Moje děti: přehled dětí rodiče s dítětem z přihlášky.
    await page.goto('/parent/children');
    await waitForAppReady(page);
    await expect(page, 'stránka Moje děti existuje (nepřesměruje jinam)').toHaveURL(/\/parent\/children$/);
    await expect(page.getByRole('heading', { level: 1, name: 'Moje děti' })).toBeVisible();
    await expect(page.getByText(`${child.firstName} ${child.lastName}`)).toBeVisible();
    problems.assertClean();
  });

  test('„Nahrát později“ nepřeskočí dokument povinný k odeslání: průvodce zůstane na kroku Dokumenty', async ({
    page,
    problems,
    request,
  }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const parent = await api.registerParent(request);

    await useSession(page, parent);
    await page.goto(`/parent/camps/${camp.campId}/apply`);
    await waitForAppReady(page);
    await fillChild(page, api.newChild());
    await next(page);
    await fillGuardian(page, parent);
    await next(page);
    await expect(page.getByRole('heading', { level: 1, name: 'Doplňující údaje' })).toBeVisible();
    await page.locator(`article[data-custom-field-id="${camp.tshirtField.id}"]`).first().getByLabel(/^Velikost trička/).selectOption('M');
    await next(page);
    await checkAllConsents(page);
    await next(page);

    // Bez dokumentu povinného k odeslání server přihlášku odmítne, proto ho průvodce nesmí přeskočit: „Nahrát později“
    // (mluví o volitelných dokumentech) tu není (B-082, B-204) a „Další“ ukáže chybu a zůstane na kroku Dokumenty.
    const documents = page.locator('[data-step="documents"]');
    await expect(documents.getByRole('heading', { level: 1, name: 'Dokumenty' })).toBeVisible();
    await expect(documents.locator('[data-skip-documents]')).toHaveCount(0);
    await next(page);
    await expect(documents.getByText(`Dokument „${camp.requiredDocument.name}“ je povinný pro odeslání přihlášky.`)).toBeVisible();
    await expect(documents.getByRole('heading', { level: 1, name: 'Dokumenty' })).toBeVisible();
    await expect(page.locator('[data-step="review-submit"]')).toHaveCount(0);
    problems.assertClean();
  });

  test('průvodce zvládne všechny typy vlastních polí a hodnoty uloží', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.createCamp(request, org);
    const add = (fieldType: string, label: string, extra: Record<string, unknown> = {}) =>
      api.call(request, 'POST', `/api/camps/${camp.campId}/custom-fields`, {
        session: org,
        data: { fieldType, label, isRequired: true, sortOrder: 0, ...extra },
        expectStatus: 201,
      });
    const fields = {
      shortText: await (await add('ShortText', 'Přezdívka', { validationMinLength: 2 })).json(),
      longText: await (await add('LongText', 'Co dítě baví')).json(),
      number: await (await add('Number', 'Počet sourozenců', { validationMinValue: 0, validationMaxValue: 10 })).json(),
      date: await (await add('Date', 'Datum poslední prohlídky')).json(),
      select: await (await add('Select', 'Strava', { options: [{ value: 'bezna', label: 'Běžná', sortOrder: 0 }, { value: 'vege', label: 'Vegetariánská', sortOrder: 1 }] })).json(),
      multi: await (await add('MultiSelect', 'Zájmy', { options: [{ value: 'sport', label: 'Sport', sortOrder: 0 }, { value: 'hudba', label: 'Hudba', sortOrder: 1 }, { value: 'priroda', label: 'Příroda', sortOrder: 2 }] })).json(),
      checkbox: await (await add('Checkbox', 'Umí plavat')).json(),
    };
    await api.openRegistration(request, org, camp.campId);
    const parent = await api.registerParent(request);
    const child = api.newChild();

    await useSession(page, parent);
    await page.goto(`/parent/camps/${camp.campId}/apply`);
    await waitForAppReady(page);
    await fillChild(page, child);
    await next(page);
    await fillGuardian(page, parent);
    await next(page);

    await expect(page.getByRole('heading', { level: 1, name: 'Doplňující údaje' })).toBeVisible();
    // Každé pole pořadatele se zobrazí právě jednou (soft: při duplicitě pokračujeme s první kopií).
    await expect.soft(page.locator('article[data-custom-field-id]'), 'každé vlastní pole je v průvodci jen jednou').toHaveCount(7);
    const field = (f: { id: string }) => page.locator(`article[data-custom-field-id="${f.id}"]`).first();
    await field(fields.shortText).getByLabel(/^Přezdívka/).fill('T');
    await next(page);
    await expect(field(fields.shortText).getByText('Pole „Přezdívka“ musí mít alespoň 2 znaky')).toBeVisible();
    // Matice obrazovek načítá jen první krok průvodce: tady je krokovník s hotovými kroky a pole s chybami.
    expect(await seriousA11yViolations(page), 'axe serious/critical na kroku „Doplňující údaje“ s chybami').toEqual([]);
    await field(fields.shortText).getByLabel(/^Přezdívka/).fill('Tomík');
    await field(fields.longText).getByLabel(/^Co dítě baví/).fill('Lego, fotbal a hledání brouků.');
    await field(fields.number).getByLabel(/^Počet sourozenců/).fill('2');
    await field(fields.number).getByLabel(/^Počet sourozenců/).press('Tab');
    await field(fields.date).getByLabel(/^Datum poslední prohlídky/).fill('2026-03-01');
    await field(fields.select).getByLabel(/^Strava/).selectOption('vege');
    await field(fields.multi).locator('[data-custom-field-option="sport"] input[type=checkbox]').check();
    await field(fields.multi).locator('[data-custom-field-option="priroda"] input[type=checkbox]').check();
    await field(fields.checkbox).getByLabel(/^Umí plavat/).check();
    await next(page);

    await checkAllConsents(page);
    await next(page);
    const applicationId = await submitWizard(page);

    const saved = await (await api.call(request, 'GET', `/api/applications/${applicationId}/custom-fields`, { session: org })).json();
    const byId = Object.fromEntries(saved.values.map((v: { customFieldId: string }) => [v.customFieldId, v]));
    expect(byId[fields.shortText.id].stringValue).toBe('Tomík');
    expect(byId[fields.longText.id].stringValue).toBe('Lego, fotbal a hledání brouků.');
    expect(byId[fields.number.id].numberValue).toBe(2);
    expect(byId[fields.date.id].dateValue).toMatch(/^2026-03-01/);
    expect(byId[fields.select.id].stringValue).toBe('vege');
    expect([...byId[fields.multi.id].multiSelectValues].sort()).toEqual(['priroda', 'sport']);
    expect(byId[fields.checkbox.id].boolValue).toBe(true);
    problems.assertClean();
  });

  test('rodič vidí uložené odpovědi a stáhne si vyplněnou přihlášku jako PDF', async ({ page, problems, request }) => {
    const camp = await seedParentCamp(request);
    const { parent, child, applicationId } = await api.seedSubmittedApplication(request, camp);
    await useSession(page, parent);
    await page.goto(`/parent/applications/${applicationId}`);
    await waitForAppReady(page);
    await page.getByRole('tab', { name: 'Vyplněná přihláška' }).click();
    const form = page.locator('[data-tab-content="form"]');
    await expect(form.getByText('aktuálně uložené údaje', { exact: false })).toBeVisible();
    await expect(form.getByText(`${child.firstName} ${child.lastName}`, { exact: true })).toBeVisible();
    await expect(form.getByText(camp.tshirtField.label, { exact: true })).toBeVisible();
    await expect(form.getByText('M', { exact: true })).toBeVisible();
    await expect(form.getByText(camp.requiredDocument.name, { exact: true })).toBeVisible();
    await expect(form.getByText('Čeká na kontrolu', { exact: true })).toBeVisible();
    await expect(form.getByText('Nenahráno', { exact: true })).toBeVisible();
    const file = await captureDownload(page, `/applications/${applicationId}/parent-form/pdf`,
      () => form.getByRole('button', { name: 'Stáhnout PDF' }).click());
    expect(file.contentType).toContain('application/pdf');
    expect(file.body.subarray(0, 4).toString()).toBe('%PDF');
    expect(file.download?.suggestedFilename()).toBe('prihlaska.pdf');
    problems.assertClean();
  });

  test('rodič zruší odeslanou přihlášku v detailu', async ({ page, problems, request }) => {
    const org = await api.seedOrganizerReadyToOpen(request);
    const camp = await api.seedOpenCamp(request, org);
    const application = await api.seedSubmittedApplication(request, camp);

    await useSession(page, application.parent);
    await page.goto('/parent/applications');
    await waitForAppReady(page);
    await applicationRow(page, application.applicationId).locator('a[data-open-detail]').click();
    await waitForAppReady(page);
    await page.locator('[data-cancel-application]').click();
    const dialog = page.getByRole('dialog', { name: 'Zrušení přihlášky' });
    await expect(dialog).toContainText('Opravdu chcete zrušit tuto přihlášku? Tuto akci nelze vrátit zpět.');
    await dialog.getByRole('button', { name: 'Ano, zrušit' }).click();
    await expect(toast(page, 'Přihláška byla zrušena.')).toBeVisible();
    await expect(page.locator('[data-cancel-application]')).toHaveCount(0);
    await expect(page.locator('[data-timeline-item]').filter({ hasText: 'Přihláška byla zrušena' })).toBeVisible();
    const detail = await (await api.call(request, 'GET', `/api/applications/${application.applicationId}`, { session: application.parent })).json();
    expect(detail.status).toBe('Cancelled');
    problems.assertClean();
  });
});
