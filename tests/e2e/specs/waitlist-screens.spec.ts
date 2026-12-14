import { mkdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import type { Page, TestInfo } from '@playwright/test';
import * as api from '../support/api';
import { useSession } from '../support/auth';
import { expect, test } from '../support/fixtures';
import { scaled } from '../support/timeouts';
import { horizontalOverflow, seriousA11yViolations } from '../support/quality';
import { waitForAppReady } from '../support/ready';

// Obrazovky čekací listiny (W3, D-128, D-129) v obou viewportech matice (desktop-light, mobile-dark): plný tábor s jedním místem, třemi
// přihláškami (první drží místo, další dva čekají) a čtvrtým rodičem, který se teprve hlásí. Celý tok (nabídka mimo pořadí, přijetí, odmítnutí)
// pokrývá flows/waitlist. Na každé obrazovce: čistá konzole a síť, žádné vážné porušení WCAG 2.1 AA, žádné vodorovné přetečení,
// screenshot do artifacts/e2e/<projekt>/waitlist-<obrazovka>.png (gitignored).

const ARTIFACTS = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..', 'artifacts', 'e2e');

/** Kvalita obrazovky: WCAG a přetečení jako soft aserce (jedna chyba nezakryje další), pak screenshot celé stránky. */
async function checkScreen(page: Page, testInfo: TestInfo, key: string) {
  const a11y = await seriousA11yViolations(page);
  expect.soft(a11y, `${key}: axe-core, porušení WCAG 2.1 A/AA s dopadem serious/critical`).toEqual([]);

  const overflow = await horizontalOverflow(page);
  expect
    .soft(
      overflow.scrollWidth,
      `${key}: vodorovné přetečení stránky (obsah ${overflow.scrollWidth} px > viewport ${overflow.viewportWidth} px); přesahují: ${overflow.offenders.join(', ')}`,
    )
    .toBeLessThanOrEqual(overflow.viewportWidth + 1);

  const dir = join(ARTIFACTS, testInfo.project.name);
  mkdirSync(dir, { recursive: true });
  await page.screenshot({ path: join(dir, `waitlist-${key}.png`), fullPage: true });
}

async function open(page: Page, path: string) {
  await page.goto(path);
  await waitForAppReady(page);
}

test('čekací listina: obrazovky pořadatele a rodičů na plném táboře', async ({ page, request, problems }, testInfo) => {
  // Jedenáct obrazovek, na každé axe a snímek celé stránky: sám trvá asi 25 s, ale při plné bráně (čtyři pracovníci, souběžné testy jiných větví) 1,5 až 1,8 min,
  // tedy přes výchozích 60 s a těsně pod 120 s: limit 180 s (stejně jako e-mailový podpis).
  test.setTimeout(scaled(180_000));
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org, { capacity: 1, waitlistOfferDays: 5 });
  const first = await api.seedSubmittedApplication(request, camp);
  const second = await api.seedSubmittedApplication(request, camp);
  const third = await api.seedSubmittedApplication(request, camp);
  const visitor = await api.registerParent(request);

  await test.step('rodič: detail plné akce nabízí přihlášku jako náhradník', async () => {
    await useSession(page, visitor);
    await open(page, `/parent/camps/${camp.campId}`);
    await expect(page.locator('[data-apply-link]')).toContainText('přihlásit jako náhradník');
    await expect(page.locator('[data-camp-waitlist-note]')).toBeVisible();
    await checkScreen(page, testInfo, 'parent-camp-full');
  });

  await test.step('rodič: průvodce na plné akci říká, že přihláška půjde na čekací listinu', async () => {
    await open(page, `/parent/camps/${camp.campId}/apply`);
    await expect(page.locator('[data-waitlist-notice]')).toBeVisible();
    await checkScreen(page, testInfo, 'parent-wizard-notice');
  });

  await test.step('rodič: detail přihlášky náhradníka ukazuje pořadí a že místo nedrží', async () => {
    await useSession(page, second.parent);
    await open(page, `/parent/applications/${second.applicationId}`);
    await expect(page.locator('[data-application-header]')).toContainText('Náhradník — pořadí 1');
    await expect(page.locator('[data-next-step="waitlist"]')).toBeVisible();
    await checkScreen(page, testInfo, 'parent-waiting');
  });

  await test.step('pořadatel: záložka Náhradníci bez volného místa nic nenabízí', async () => {
    await useSession(page, org);
    await open(page, `/organizer/camps/${camp.campId}?tab=waitlist`);
    await expect(page.locator('[data-waitlist-row]')).toHaveCount(2);
    await expect(page.locator(`[data-offer-place="${second.applicationId}"]`)).toBeDisabled();
    await checkScreen(page, testInfo, 'organizer-no-free-place');
  });

  await test.step('pořadatel: detail přihlášky náhradníka odkazuje na záložku Náhradníci', async () => {
    await open(page, `/organizer/camps/${camp.campId}/participants/${second.applicationId}`);
    await expect(page.locator('[data-waitlist-link]')).toBeVisible();
    await checkScreen(page, testInfo, 'organizer-application');
  });

  // Místo se uvolní: pořadatel zamítne první přihlášku.
  await api.setApplicationStatus(request, org, first.applicationId, 'Rejected', 'e2e: uvolnění místa');

  await test.step('pořadatel: přehled hlásí volné místo a čekající náhradníky', async () => {
    await open(page, '/organizer/dashboard');
    await expect(page.locator('a[data-dashboard-link="waitlist"]')).toContainText('Volné místo');
    await checkScreen(page, testInfo, 'organizer-dashboard');
  });

  await test.step('pořadatel: záložka Náhradníci s volným místem a potvrzení nabídky mimo pořadí', async () => {
    await open(page, `/organizer/camps/${camp.campId}?tab=waitlist`);
    await expect(page.locator('[data-waitlist-free-places]')).toHaveText('1 z 1');
    await expect(page.locator(`[data-offer-place="${third.applicationId}"]`)).toBeEnabled();
    await checkScreen(page, testInfo, 'organizer-free-place');

    await page.locator(`[data-offer-place="${third.applicationId}"]`).click();
    const dialog = page.getByRole('dialog', { name: 'Nabídnout místo?' });
    await expect(dialog).toContainText('mimo pořadí');
    await checkScreen(page, testInfo, 'organizer-offer-dialog');
    await dialog.locator('[data-confirm]').click();
    await expect(page.locator(`[data-waitlist-row="${third.applicationId}"] [data-waitlist-offer]`)).toContainText('Čeká na odpověď');
    await checkScreen(page, testInfo, 'organizer-offered');
  });

  await test.step('rodič: otevřená nabídka místa a potvrzení odmítnutí', async () => {
    await useSession(page, third.parent);
    await open(page, `/parent/applications/${third.applicationId}`);
    await expect(page.locator('[data-next-step="waitlist-offer"]')).toBeVisible();
    await expect(page.locator('[data-offer-accept]')).toBeVisible();
    await checkScreen(page, testInfo, 'parent-offer');

    await page.locator('[data-offer-decline]').click();
    await expect(page.getByRole('dialog', { name: 'Odmítnout nabízené místo?' })).toBeVisible();
    await checkScreen(page, testInfo, 'parent-decline-dialog');
    await page.getByRole('dialog', { name: 'Odmítnout nabízené místo?' }).getByRole('button', { name: 'Zpět' }).click();
    await expect(page.getByRole('dialog')).toHaveCount(0);
  });

  problems.assertClean();
});
