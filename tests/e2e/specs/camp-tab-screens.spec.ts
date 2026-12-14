import { mkdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { useSession } from '../support/auth';
import { expect, test } from '../support/fixtures';
import { horizontalOverflow, seriousA11yViolations } from '../support/quality';
import { waitForAppReady } from '../support/ready';
import { allowSandboxFrameNotice } from '../support/sandboxFrame';

// Matice záložek detailu akce: `?tab=readiness` („Připravenost“), `?tab=parent-info` („Informace pro rodiče“), `?tab=check-in` („Nástup“), `?tab=changes` („Změny po odeslání“) a `?tab=transport` („Doprava“).
// `/organizer/camps/{CampId}` je v screens.spec.ts jen na výchozí záložce. Ostatní záložky procházejí desktopem ve světlém a mobilem v tmavém tématu
// s kontrolou přístupnosti a přetečení. Pravidla jako v screens.spec.ts: čistá konzole a síť, žádné vážné porušení WCAG 2.1 AA, žádné vodorovné přetečení, nadpis, screenshot.

const ARTIFACTS = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..', 'artifacts', 'e2e');

const TABS = [
  { tab: 'readiness', heading: 'Připravenost' },
  { tab: 'parent-info', heading: 'Informace pro rodiče' },
  { tab: 'check-in', heading: 'Nástup' },
  { tab: 'changes', heading: 'Uzávěrka změn pro rodiče' },
  { tab: 'transport', heading: 'Doprava na akci a zpět' },
] as const;

for (const { tab, heading } of TABS) {
  test(`záložka detailu akce ?tab=${tab} – ${heading} [organizer]`, async ({ page, world, problems }, testInfo) => {
    // Náhled u návrhů a rámy se sandboxem hlásí do konzole pokus o skript, který Chromium zablokuje (viz support/sandboxFrame.ts).
    allowSandboxFrameNotice(problems);
    await useSession(page, await world.session('organizer'));
    await page.goto(`/organizer/camps/${world.params.CampId}?tab=${tab}`);
    await waitForAppReady(page);

    await expect(page.locator(`[data-tab="${tab}"]`).getByRole('heading', { level: 2, name: heading })).toBeVisible();
    await expect.soft(page.getByRole('heading', { level: 1 }).first(), 'obrazovka má viditelný nadpis h1').toBeVisible();

    const a11y = await seriousA11yViolations(page);
    expect.soft(a11y, 'axe-core: porušení WCAG 2.1 A/AA s dopadem serious/critical').toEqual([]);

    const overflow = await horizontalOverflow(page);
    expect
      .soft(
        overflow.scrollWidth,
        `vodorovné přetečení stránky (obsah ${overflow.scrollWidth} px > viewport ${overflow.viewportWidth} px); přesahují: ${overflow.offenders.join(', ')}`,
      )
      .toBeLessThanOrEqual(overflow.viewportWidth + 1);

    const dir = join(ARTIFACTS, testInfo.project.name);
    mkdirSync(dir, { recursive: true });
    await page.screenshot({ path: join(dir, `organizer-camps-CampId-tab-${tab}.png`), fullPage: true });

    problems.assertClean();
  });
}
