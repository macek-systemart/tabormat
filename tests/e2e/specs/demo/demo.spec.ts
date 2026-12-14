import type { APIRequestContext, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession, type Session } from '../../support/auth';
import { newContextLikeProject } from '../../support/contexts';
import { E2E } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { watchForProblems } from '../../support/problems';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { allowSandboxFrameNotice } from '../../support/sandboxFrame';
import { toast } from '../../support/ui';

// Veřejné demo (fáze 6, Demo__Enabled): projekt `demo` proti druhé instanci stacku (služba tabormat-demo, E2E.demoUrl) s daty DemoSeederu.
// Účty, hesla a texty jsou ty, které demo zveřejňuje (DemoAccounts, DemoData, DemoTexts, DemoUploadSniff). Registrace je v demu zavřená a stack
// se mezi běhy se stejným otiskem nemaže, proto testy mění jen to, co po sobě vrátí: přihláška, kterou schvalují, je pokaždé nová (dítě
// s unikátním jménem) a na konci se zruší; seedovaná data jen čtou. Testy jdou po sobě v jednom workeru (sdílená instance), selhání jednoho
// ostatní nepřeskočí.

const PASSWORD = 'tabormat-demo';
const ORGANIZER = 'poradatel@tabormat.test';
/** Rodič se schválenou a zaplacenou přihláškou (DemoAccounts). */
const PARENT_PAID = 'rodic1@tabormat.test';
/** Rodič s přihláškou k doplnění (DemoAccounts): Ondřej na letním táboře se zamítnutým posudkem. */
const PARENT_COMPLETION = 'rodic4@tabormat.test';
const ORGANIZATION = 'Táborníci z Vysočiny, z.s.';
const SUMMER_CAMP = 'Letní tábor „Lesní moudrost“';
const FULL_TRIP = 'Víkendová výprava do srubu';
/** Akce zdarma bez rodného čísla a povinných dokumentů (DemoData): na ni test přihlašuje vlastní dítě. */
const OPEN_DAY = 'Den otevřených dveří v klubovně';
const BANNER = 'Demo — data se každou noc mažou';
const ROBOTS = 'noindex, nofollow';
/** DemoTexts.Accounts: hláška nad zamčenými formuláři účtu i odpověď API. */
const ACCOUNTS_REFUSED = 'V ukázce se účty nezakládají ani nemění, použijte ukázkový účet.';
/** DemoUploadSniff.RejectedMessage. */
const UPLOAD_REFUSED = 'V ukázce lze nahrát jen PDF, JPG nebo PNG do 2 MB.';

test.describe.configure({ mode: 'default' });

const demoApi = (path: string) => `${E2E.demoUrl}${path}`;

/** Přihlášení ukázkového účtu přes API dema (api.call bere absolutní adresu, apiLogin míří na hlavní instanci). */
async function demoLogin(request: APIRequestContext, email: string): Promise<Session> {
  const res = await request.post(demoApi('/api/auth/login'), { data: { email, password: PASSWORD } });
  expect(res.status(), `přihlášení ${email} do dema`).toBe(200);
  const body = (await res.json()) as Record<string, string | null>;
  return {
    email,
    password: PASSWORD,
    token: body.token!,
    refreshToken: body.refreshToken!,
    userId: body.userId!,
    role: body.role as Session['role'],
    organizerId: body.organizerId ?? undefined,
  };
}

async function getJson<T>(request: APIRequestContext, session: Session, path: string): Promise<T> {
  return (await (await api.call(request, 'GET', demoApi(path), { session })).json()) as T;
}

interface DemoMailItem {
  id: string;
  subject: string;
  recipients: string;
  createdAt: string;
}

interface DemoMailPage {
  items: DemoMailItem[];
}

/** Rodič přihlásí na den otevřených dveří nové dítě a přihlášku odešle (jako průvodce, přes API dema). */
async function submitOpenDayApplication(request: APIRequestContext, parent: Session) {
  const camps = await getJson<{ items: Array<{ id: string; name: string }> }>(request, parent, '/api/camps?page=1&pageSize=50');
  const campId = camps.items.find((c) => c.name === OPEN_DAY)?.id;
  expect(campId, `akce „${OPEN_DAY}“ ze seedu dema`).toBeTruthy();
  const child = api.newChild();
  const created = await api.call(request, 'POST', demoApi(`/api/camps/${campId}/applications`), { session: parent, expectStatus: 201 });
  const applicationId = ((await created.json()) as { applicationId: string }).applicationId;
  const insurers = await getJson<Array<{ id: string }>>(request, parent, '/api/health-insurance-companies');
  await api.call(request, 'PUT', demoApi(`/api/applications/${applicationId}/child`), {
    session: parent,
    data: {
      firstName: child.firstName,
      lastName: child.lastName,
      dateOfBirth: child.dateOfBirth.toISOString(),
      gender: api.Gender.Male,
      nationality: 'CZ',
      healthInsuranceCompanyId: insurers[0].id,
    },
  });
  await api.call(request, 'PUT', demoApi(`/api/applications/${applicationId}/guardians`), {
    session: parent,
    data: {
      primaryGuardian: {
        firstName: 'Martin',
        lastName: 'Král',
        relationship: api.Relationship.Father,
        email: parent.email,
        phone: '606230330',
        address: 'U Pivovaru 15, 588 13 Polná',
      },
    },
  });
  const privacy = (await (await api.call(request, 'GET', demoApi(`/api/camps/${campId}/privacy-policy`))).json()) as api.CampPrivacyInfo;
  await api.call(request, 'PUT', demoApi(`/api/applications/${applicationId}/consents`), {
    session: parent,
    data: {
      dataProcessingConsent: true,
      campTermsConsent: true,
      organizerPrivacyPolicyConsent: true,
      ...api.consentVersions(privacy),
    },
  });
  await api.call(request, 'POST', demoApi(`/api/applications/${applicationId}/submit`), { session: parent });
  return { campId: campId!, applicationId, child };
}

/** E-mail ukázky s daným předmětem, jehož obsah zmiňuje `needle` (dítě testu), jak ho vidí `session`; čeká na dispatcher outboxu. */
async function waitForDemoMail(request: APIRequestContext, session: Session, subject: string, needle: string): Promise<DemoMailItem> {
  let found: DemoMailItem | undefined;
  await expect
    .poll(
      async () => {
        const page = await getJson<DemoMailPage>(request, session, '/api/demo/emails?page=1&pageSize=20');
        for (const item of page.items.filter((i) => i.subject === subject)) {
          const detail = await getJson<{ html: string | null; text: string | null }>(request, session, `/api/demo/emails/${item.id}`);
          if (`${detail.html ?? ''}${detail.text ?? ''}`.includes(needle)) {
            found = item;
            return true;
          }
        }
        return false;
      },
      { message: `e-mail „${subject}“ o ${needle} v Odeslané poště ukázky`, timeout: 30_000 },
    )
    .toBe(true);
  return found!;
}

async function openAs(page: Page, session: Session, path: string) {
  await useSession(page, session);
  await page.goto(path);
  await waitForAppReady(page);
}

test('přihlášení: pruh dema, meta robots a ukázkové účty; „Vyplnit“ jen vyplní a pořadatel uvidí přehled se seedem', async ({ page, problems }) => {
  await page.goto('/auth/login');
  await waitForAppReady(page);

  await test.step('pruh a meta robots už na přihlášení', async () => {
    await expect(page.locator('[data-demo-banner]')).toContainText(BANNER);
    await expect(page.locator('meta[name="robots"]')).toHaveAttribute('content', ROBOTS);
  });

  const accounts = page.locator('[data-demo-accounts]');
  await test.step('karta ukázkových účtů: tři účty s e-mailem a veřejným heslem', async () => {
    await expect(accounts.getByRole('heading', { name: 'Ukázkové účty' })).toBeVisible();
    await expect(accounts.locator('[data-demo-email]')).toHaveText([ORGANIZER, PARENT_PAID, PARENT_COMPLETION]);
    await expect(accounts.locator('[data-demo-password]')).toHaveText([PASSWORD, PASSWORD, PASSWORD]);
    expect(await seriousA11yViolations(page), 'axe: přihlášení dema').toEqual([]);
    await expectNoHorizontalOverflow(page, 'přihlášení dema');
  });

  await test.step('„Vyplnit“ doplní formulář, nic neodešle a na laptopu přivede „Přihlásit se“ do zorného pole', async () => {
    await page.setViewportSize({ width: 1366, height: 768 }); // tlačítko je tu pod kartou účtů, pod okrajem obrazovky
    await accounts.getByRole('button', { name: 'Vyplnit účet Pořadatel (Táborníci z Vysočiny)' }).click();
    await expect(page.getByLabel(/^E-mail/)).toHaveValue(ORGANIZER);
    await expect(page.getByLabel(/^Heslo/)).toHaveValue(PASSWORD);
    await expect(page).toHaveURL(/\/auth\/login$/);
    const signIn = page.getByRole('button', { name: 'Přihlásit se' });
    await expect(signIn).toBeFocused();
    await expect(signIn).toBeInViewport();
  });

  await test.step('přihlášení pořadatele: přehled organizace ze seedu, pruh i v aplikaci', async () => {
    await page.getByRole('button', { name: 'Přihlásit se' }).click();
    await expect(page).toHaveURL(/\/organizer\/dashboard$/);
    await waitForAppReady(page);
    await expect(page.locator('[data-demo-banner]')).toContainText(BANNER);
    await expect(page.locator('header')).toContainText(ORGANIZATION);
    await expect(page.locator('main')).toContainText(FULL_TRIP);
    await expect(page.locator('main')).toContainText('Neuhrazené faktury');
  });

  problems.assertClean();
});

test('X-Robots-Tag: demo ho posílá na stránce, statickém souboru i API, hlavní instance ne', async ({ request }) => {
  for (const path of ['/', '/css/app.css', '/api/system/features']) {
    const res = await request.get(demoApi(path));
    expect(res.status(), `GET ${path}`).toBe(200);
    expect(res.headers()['x-robots-tag'], `X-Robots-Tag na ${path}`).toBe(ROBOTS);
  }
  const main = await request.get(`${E2E.baseUrl}/`);
  expect(main.headers()['x-robots-tag'], 'instance, která není demo, se vyhledávačům neschovává').toBeUndefined();
});

// Tabormat žádné právní znění nedodává (rozhodnutí z 2026-12-14): demo má jen zjevně smyšlené ukázkové texty zásad a souhlasů (DemoData).
test('zásady a texty souhlasů dema jsou ukázkové texty, žádný právní vzor', async ({ request }) => {
  const instance = (await (await request.get(demoApi('/api/legal/privacy-policy'))).json()) as { content: string };
  expect(instance.content).toMatch(/^Ukázkový text zásad ochrany osobních údajů\./);
  expect(instance.content).toContain('není právní vzor');

  const camps = (await (await request.get(demoApi('/api/camps?page=1&pageSize=50'))).json()) as { items: Array<{ id: string; name: string }> };
  const campId = camps.items.find((c) => c.name === OPEN_DAY)?.id;
  expect(campId, `akce „${OPEN_DAY}“ ze seedu dema`).toBeTruthy();
  const privacy = (await (await request.get(demoApi(`/api/camps/${campId}/privacy-policy`))).json()) as Record<string, string | number | null>;
  for (const key of ['organizerPrivacyPolicyContent', 'dataProcessingText', 'privacyPolicyConsentText']) {
    expect(String(privacy[key]), key).toMatch(/^Ukázkový text .*není právní vzor/s);
  }
});

test('pořadatel: nastavení pošty jen ke čtení s odkazem na Odeslanou poštu, změna hesla zamčená a API ji odmítne', async ({ page, problems, request }) => {
  const org = await demoLogin(request, ORGANIZER);
  allowSandboxFrameNotice(problems); // náhled podpisu e-mailů je rám se sandboxem
  await openAs(page, org, '/organizer/mail-settings');

  await test.step('nastavení pošty: vysvětlení, zamčené formuláře a odkaz na zachycenou poštu', async () => {
    await expect(page.getByRole('heading', { level: 1, name: 'Nastavení pošty' })).toBeVisible();
    const notice = page.locator('[data-demo-notice]');
    await expect(notice).toContainText('V ukázce se nastavení pošty nemění');
    await expect(notice.locator('[data-demo-mail-link]')).toHaveAttribute('href', '/ukazka/posta');
    await expect(page.locator('[data-mailbox-demo]')).toBeVisible();
    // Vlastní SMTP: formulář je vidět (stejně jako mimo demo), ale nic v něm nejde změnit.
    const smtp = page.locator('[data-own-smtp-form]');
    await expect(smtp).toBeVisible();
    const editable = smtp.locator('input:not([type=hidden]):enabled, select:enabled, button:enabled');
    await expect(editable).toHaveCount(0);
    expect(await seriousA11yViolations(page), 'axe: nastavení pošty dema').toEqual([]);
    await expectNoHorizontalOverflow(page, 'nastavení pošty dema');
  });

  await test.step('změna hesla: hláška a zamčený formulář', async () => {
    await page.goto('/auth/change-password');
    await waitForAppReady(page);
    await expect(page.locator('[data-demo-notice]')).toContainText(ACCOUNTS_REFUSED);
    await expect(page.getByRole('button', { name: 'Změnit heslo' })).toBeDisabled();
  });

  await test.step('API změnu hesla v demu odmítne stejnou větou', async () => {
    const res = await api.call(request, 'POST', demoApi('/api/auth/change-password'), {
      session: org,
      data: { currentPassword: PASSWORD, newPassword: 'Jine-Heslo-123!', confirmPassword: 'Jine-Heslo-123!' },
      expectStatus: 403,
    });
    expect(await res.json()).toEqual({ error: ACCOUNTS_REFUSED });
    await demoLogin(request, ORGANIZER); // heslo pořád platí
  });

  problems.assertClean();
});

test('AI asistent: v ukázce je vypnutý, stránka to řekne a OAuth server MCP odpoví 404', async ({ page, problems, request }) => {
  const org = await demoLogin(request, ORGANIZER);
  await openAs(page, org, '/ai-asistent');
  const off = page.locator('[data-mcp-off]');
  await expect(off).toContainText('V ukázce je AI asistent vypnutý.');
  await expect(off.getByRole('link')).toHaveCount(0);
  await expect(page.locator('[data-connect-guide]')).toHaveCount(0);
  expect((await request.get(demoApi('/.well-known/oauth-protected-resource'))).status(), 'MCP je v demu vypnuté').toBe(404);
  problems.assertClean();
});

test('schválení přihlášky: e-mail rodiči je v Odeslané poště ukázky, jiný rodič ho nevidí', async ({ browser, page, problems, request }, testInfo) => {
  const parent = await demoLogin(request, PARENT_COMPLETION);
  const org = await demoLogin(request, ORGANIZER);
  const otherParent = await demoLogin(request, PARENT_PAID);
  const app = await submitOpenDayApplication(request, parent);
  const childName = `${app.child.firstName} ${app.child.lastName}`;
  try {
    await test.step('pořadatel přihlášku schválí v detailu', async () => {
      await openAs(page, org, `/organizer/camps/${app.campId}/participants/${app.applicationId}`);
      await expect(page.getByRole('heading', { level: 1, name: childName })).toBeVisible();
      await page.locator('select').filter({ has: page.locator('option', { hasText: 'Změnit stav...' }) }).selectOption('Approved');
      await page.getByRole('dialog', { name: 'Potvrzení změny stavu' }).getByRole('button', { name: 'Potvrdit' }).click();
      await expect(toast(page, 'Přihláška schválena')).toBeVisible();
    });

    const subject = `Přihláška schválena – ${OPEN_DAY}`;
    const mail = await waitForDemoMail(request, parent, subject, app.child.lastName);

    await test.step('rodič e-mail najde v Odeslané poště a otevře ho', async () => {
      const parentContext = await newContextLikeProject(browser, testInfo);
      try {
        const parentPage = await parentContext.newPage();
        const parentProblems = watchForProblems(parentPage, { appOrigin: E2E.demoUrl });
        allowSandboxFrameNotice(parentProblems);
        await openAs(parentPage, parent, '/ukazka/posta');
        await expect(parentPage.getByRole('heading', { level: 1, name: 'Odeslaná pošta (ukázka)' })).toBeVisible();
        const item = parentPage.locator(`[data-demo-mail-item="${mail.id}"]`);
        await expect(item.locator('[data-demo-mail-subject]')).toHaveText(subject);
        await expect(item.locator('[data-demo-mail-recipients]')).toContainText(PARENT_COMPLETION);
        await item.click();
        await expect(parentPage.locator('[data-demo-mail-detail-subject]')).toHaveText(subject);
        await expect(parentPage.frameLocator('[data-demo-mail-frame]').locator('body')).toContainText(app.child.lastName);
        parentProblems.assertClean();
      } finally {
        await parentContext.close();
      }
    });

    await test.step('pořadatel vidí i e-mail rodiči; seznam a detail jsou přístupné a bez vodorovného posuvu', async () => {
      allowSandboxFrameNotice(problems);
      await page.goto('/ukazka/posta');
      await waitForAppReady(page);
      await page.locator(`[data-demo-mail-item="${mail.id}"]`).click();
      await expect(page.locator('[data-demo-mail-detail-subject]')).toHaveText(subject);
      await expect(page.frameLocator('[data-demo-mail-frame]').locator('body')).toContainText(app.child.lastName);
      expect(await seriousA11yViolations(page), 'axe: Odeslaná pošta ukázky').toEqual([]);
      await expectNoHorizontalOverflow(page, 'Odeslaná pošta ukázky');
      // Seznam se posouvá uvnitř aplikace; skryté popisky položek nesmí natáhnout celou stránku (prázdná plocha pod aplikací, druhý posuvník).
      const height = await page.evaluate(() => ({ scroll: document.documentElement.scrollHeight, viewport: document.documentElement.clientHeight }));
      expect(height.scroll, 'stránka Odeslané pošty se nesmí posouvat pod aplikaci').toBeLessThanOrEqual(height.viewport);
    });

    await test.step('jiný rodič e-mail nevidí: v seznamu jen zprávy na svou adresu, detail 404', async () => {
      const own = await getJson<DemoMailPage>(request, otherParent, '/api/demo/emails?page=1&pageSize=20');
      expect(own.items.length, 'rodič se zaplacenou přihláškou má ze seedu své e-maily').toBeGreaterThan(0);
      expect(own.items.every((i) => i.recipients.includes(PARENT_PAID)), 'jen e-maily na adresu rodiče').toBe(true);
      expect(own.items.map((i) => i.id)).not.toContain(mail.id);
      await api.call(request, 'GET', demoApi(`/api/demo/emails/${mail.id}`), { session: otherParent, expectStatus: 404 });
    });
  } finally {
    // Místo na akci se uvolní, takže opakovaný běh na tomtéž stacku akci nenaplní.
    await api.call(request, 'POST', demoApi(`/api/applications/${app.applicationId}/cancel`), { session: parent });
  }

  problems.assertClean();
});

test('nahrání: 3 MB PDF k posudku i .docx do dalších souborů demo odmítne česky a nic neuloží', async ({ page, problems, request }) => {
  const parent = await demoLogin(request, PARENT_COMPLETION);
  const mine = await getJson<{ items: Array<{ applicationId: string; campName: string; status: string }> }>(
    request,
    parent,
    '/api/parents/me/applications?page=1&pageSize=50',
  );
  const application = mine.items.find((a) => a.campName === SUMMER_CAMP && a.status === 'PendingCompletion');
  expect(application, 'přihláška k doplnění ze seedu dema').toBeTruthy();
  const documentsBefore = await getJson<unknown[]>(request, parent, `/api/applications/${application!.applicationId}/documents`);

  await openAs(page, parent, `/parent/applications/${application!.applicationId}`);
  await page.getByRole('tablist', { name: 'Záložky' }).getByRole('tab', { name: /Dokumenty/ }).click();
  const tab = page.locator('[data-tab-content="documents"]');

  await test.step('posudek 3 MB: hláška dema u dokumentu', async () => {
    problems.allowStatus(`/api/applications/${application!.applicationId}/documents`, 413); // záměrně soubor nad limit dema
    const upload = tab.locator('[data-upload-required-document-id]').first();
    const big = Buffer.concat([api.minimalPdf('Posudek e2e'), Buffer.alloc(3 * 1024 * 1024, 0x20)]);
    await upload.locator('input[type="file"]').setInputFiles({ name: 'posudek-velky.pdf', mimeType: 'application/pdf', buffer: big });
    await expect(upload.locator('[data-upload-error]')).toHaveText(UPLOAD_REFUSED);
  });

  await test.step('.docx do dalších souborů: hláška dema u formuláře', async () => {
    problems.allowStatus(`/api/applications/${application!.applicationId}/files`, 400); // záměrně typ, který demo nebere
    const files = tab.locator('[data-application-files]');
    await files.locator('[data-add-file]').click();
    await files.locator('[data-add-file-form] input[type="file"]').setInputFiles({
      name: 'rozvrh.docx',
      mimeType: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
      buffer: Buffer.from('PK\u0003\u0004 e2e docx'),
    });
    await expect(files.locator('[data-add-file-form] [data-upload-error]')).toHaveText(UPLOAD_REFUSED);
    await expect(files.locator('[data-file-id]')).toHaveCount(0);
  });

  const documentsAfter = await getJson<unknown[]>(request, parent, `/api/applications/${application!.applicationId}/documents`);
  expect(documentsAfter, 'odmítnutý soubor se neuložil').toHaveLength(documentsBefore.length);
  problems.assertClean();
});
