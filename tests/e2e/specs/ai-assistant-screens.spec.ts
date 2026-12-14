import { randomUUID } from 'node:crypto';
import { mkdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { e2eName, uid } from '../support/api';
import { useSession, type Session } from '../support/auth';
import { expect, test } from '../support/fixtures';
import { callMcpTool, connectViaApi, disconnectApps } from '../support/oauth';
import { horizontalOverflow, seriousA11yViolations } from '../support/quality';
import { waitForAppReady } from '../support/ready';

// Záložka AI asistent s připojenými aplikacemi a posledními akcemi AI (D-108, D-119, D-120) v obou viewportech matice (desktop-light, mobile-dark;
// desktop světlý, mobil tmavý) pro každou roli, a s dialogem Odpojit: prázdný stav pokrývá specs/screens.spec.ts, tady je seznam (dlouhé jméno,
// použitá a nepoužitá aplikace), akce té s dlouhým jménem a potvrzovací dialog. Připojení se po testu odpojí: účty rolí sdílí celý worker.

const ARTIFACTS = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..', 'artifacts', 'e2e');

// Jméno s dlouhým slovem bez mezer (do 100 znaků, víc API neuloží): musí se zalomit, ne roztáhnout stránku na telefonu.
const longName = () => `e2e-Dlouhé ${uid()} ${'Á'.repeat(60)}`;

// Připojení se uklízí v `afterEach`, ne v `finally` testu: hook běží i po pádu a po vypršení časového limitu (to `finally` neodchytí) a účty rolí sdílí celý
// worker, takže nezrušená připojení by se hromadila až ke stropu deseti připojení na uživatele (`Mcp:MaxGrantsPerUser`) a shodila další testy.
const toDisconnect: Array<{ session: Session; names: string[] }> = [];

test.afterEach(async ({ request }) => {
  for (const { session, names } of toDisconnect.splice(0)) await disconnectApps(request, session, names);
});

for (const role of ['parent', 'organizer'] as const) {
  test(`záložka AI asistent s připojenými aplikacemi a dialog Odpojit (${role})`, async ({ page, request, world, problems }, testInfo) => {
    const session = await world.session(role);
    // Účet role je jeden pro všechny testy workeru: jména jsou jedinečná pro test a tvrdí se jen o vlastních řádcích.
    const names = [e2eName('Claude'), longName()];
    // Zapsáno dřív, než se cokoli připojí: úklid v `afterEach` pak ví, co uklidit, i když test spadne uprostřed připojování.
    toDisconnect.push({ session, names });
    const own = (name: string) => page.locator('[data-grant]').filter({ hasText: name });
    await connectViaApi(request, session, names[0]);
    // Aplikace s dlouhým jménem smí zapisovat a zavolá nástroj pořadatele: rodič dostane odmítnutí podle role, pořadatel náhled.
    // Tak jsou v seznamu „Poslední akce AI“ řádky s dlouhým jménem, jaké se nesmí roztáhnout přes telefon.
    const { tokens } = await connectViaApi(request, session, names[1], 'Write');
    await callMcpTool(request, tokens.access_token, 'bulk_update_application_status', { campId: randomUUID(), applicationIds: [randomUUID()], newStatus: 'Approved' });

    await useSession(page, session);
    await page.goto('/ai-asistent');
    await waitForAppReady(page);
    await expect(own(names[0])).toHaveCount(1);
    await expect(own(names[1])).toHaveCount(1);
    await expect(own(names[0]).locator('[data-grant-last-used]')).toHaveText('zatím nepoužito');
    await expect(own(names[0]).locator('[data-grant-unverified]')).toBeVisible();
    await expect(own(names[0]).locator('[data-grant-valid-until]')).toContainText('Platí do');
    // Dlouhé jméno je v řádku zkrácené na 40 znaků, celé je v `title` (B-401): řádek se hledá podle něj.
    const action = page.locator(`[data-action]:has([data-action-client][title="${names[1]}"])`);
    await expect(action).toHaveCount(1);
    await expect(action.locator('[data-action-name]')).toHaveText('Hromadně změnit stav přihlášek');
    await expect(action.locator('[data-action-result]')).toHaveText(
      role === 'organizer' ? 'Jen náhled' : 'Odmítnuto: váš účet tento nástroj nesmí použít',
    );

    const dir = join(ARTIFACTS, testInfo.project.name);
    mkdirSync(dir, { recursive: true });
    const check = async (where: string) => {
      const a11y = await seriousA11yViolations(page);
      expect.soft(a11y, `axe-core (${where}): porušení WCAG 2.1 A/AA s dopadem serious/critical`).toEqual([]);
      const overflow = await horizontalOverflow(page);
      expect
        .soft(overflow.scrollWidth, `vodorovné přetečení (${where}, ${overflow.scrollWidth} px > ${overflow.viewportWidth} px); přesahují: ${overflow.offenders.join(', ')}`)
        .toBeLessThanOrEqual(overflow.viewportWidth + 1);
    };

    await check('seznam');
    // Dlouhé slovo se zalomí uvnitř svého sloupce, nezajede pod tlačítko Odpojit (to celostránkové přetečení neodhalí).
    const nameBox = await own(names[1]).locator('[data-grant-name]').boundingBox();
    const buttonBox = await own(names[1]).locator('[data-disconnect]').boundingBox();
    expect(nameBox && buttonBox, 'jméno a tlačítko mají rozměry').toBeTruthy();
    const sideBySide = buttonBox!.y < nameBox!.y + nameBox!.height;
    if (sideBySide) expect.soft(nameBox!.x + nameBox!.width, 'jméno aplikace zasahuje pod tlačítko Odpojit').toBeLessThanOrEqual(buttonBox!.x);
    await page.screenshot({ path: join(dir, `ai-assistant-${role}-apps.png`), fullPage: true });
    // Aplikace rolluje uvnitř vlastního kontejneru, takže `fullPage` ukáže jen to, co je vidět: seznam akcí se snímá zvlášť (podklad pro UX review).
    await page.locator('[data-recent-actions]').screenshot({ path: join(dir, `ai-assistant-${role}-actions.png`) });

    await page.getByRole('button', { name: `Odpojit aplikaci ${names[0]}` }).click();
    await expect(page.getByRole('dialog')).toBeVisible();
    await check('dialog Odpojit');
    await page.screenshot({ path: join(dir, `ai-assistant-${role}-disconnect.png`) });

    // Zrušení nic neodpojí.
    await page.getByRole('dialog').locator('[data-cancel]').click();
    await expect(page.getByRole('dialog')).toHaveCount(0);
    await expect(own(names[0])).toHaveCount(1);
    await expect(own(names[1])).toHaveCount(1);

    problems.assertClean();
  });
}
