import { randomUUID } from 'node:crypto';
import { e2eName } from '../../support/api';
import { useSession, type Session } from '../../support/auth';
import { E2E } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { callMcpTool, connectViaApi, disconnectApps } from '../../support/oauth';
import { waitForAppReady } from '../../support/ready';
import { openMenuLink, toast } from '../../support/ui';

// Záložka AI asistent (D-108, D-119) pro každou roli: položka menu, adresa serveru (stejná, jakou API oznamuje v metadatech),
// kopírování, návod, ukázkové pokyny podle role a co AI neuvidí, a seznam „Poslední akce AI“ (B-359, D-120): volání nástroje, který zapisuje,
// je v něm s aplikací, nástrojem slovy uživatele a výsledkem. Připojení a odpojení aplikace zkouší flows/ai-connection, vzhled v seznamu
// s připojenými aplikacemi a akcemi (mobil, tmavé téma) specs/ai-assistant-screens.

test.use({ permissions: ['clipboard-read', 'clipboard-write'] });

const ROLES = [
  { role: 'parent', home: '/parent/camps', prompts: ['missing', 'arrival', 'payments'] },
  { role: 'organizer', home: '/organizer/dashboard', prompts: ['mail', 'deadlines', 'reply', 'waiting', 'reminders'] },
] as const;

for (const { role, home, prompts } of ROLES) {
  test(`záložka AI asistent: menu, adresa serveru, návod a pokyny (${role})`, async ({ page, request, world, problems }) => {
    await useSession(page, await world.session(role));
    await page.goto(home);
    await waitForAppReady(page);

    await openMenuLink(page, 'AI asistent');
    await expect(page).toHaveURL(/\/ai-asistent$/);
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('AI asistent');
    await expect(page.getByRole('navigation', { name: 'Hlavní navigace' }).getByRole('link', { name: 'AI asistent' })).toHaveAttribute('aria-current', 'page');

    // Adresa serveru je ta, kterou API oznamuje jako chráněný zdroj: návod nikdy neodkáže na adresu, kterou server nepoznává.
    const metadata = await request.get(`${E2E.apiUrl}/.well-known/oauth-protected-resource`);
    expect(metadata.status()).toBe(200);
    const resource = ((await metadata.json()) as { resource: string }).resource;
    await expect(page.locator('[data-mcp-url] [data-copy-text]')).toHaveText(resource);
    // Návod je první a adresu serveru má na konci (UX review M4): kroky, které ji potřebují, odkazují „níže“.
    await expect(page.locator('[data-connect-guide] [data-mcp-address]')).toBeVisible();
    await page.locator('[data-mcp-url] [data-copy-button]').click();
    await expect(toast(page, 'Adresa zkopírována do schránky', 'success')).toBeVisible();
    expect(await page.evaluate(() => navigator.clipboard.readText()), 'do schránky se zkopírovala adresa serveru').toBe(resource);

    // Claude: odkaz otevírá jeho dialog vlastního konektoru s touto adresou (neotvírá se, je to cizí web).
    const link = page.locator('[data-add-to-claude]');
    await expect(link).toHaveAttribute(
      'href',
      `https://claude.ai/customize/connectors?modal=add-custom-connector&connectorName=Tabormat&connectorUrl=${encodeURIComponent(resource)}`,
    );
    await expect(link).toHaveAttribute('target', '_blank');
    await expect(link).toHaveAttribute('rel', 'noopener noreferrer');

    // ChatGPT: výhrada je vidět; Claude Code: příkaz s adresou a kopírováním.
    await page.locator('[data-connect-app="chatgpt"]').click();
    await expect(page.locator('[data-chatgpt-caveat]')).toContainText('ChatGPT připojí vlastní konektor jen v některých tarifech a v režimu vývojáře.');
    await expect(page.locator('[data-chatgpt-caveat]')).toContainText('Aktuální podmínky najdete v nápovědě ChatGPT.');
    await page.locator('[data-connect-app="claude-code"]').click();
    const command = `claude mcp add --transport http tabormat ${resource}`;
    await expect(page.locator('[data-claude-code-command] [data-copy-text]')).toHaveText(command);
    await page.locator('[data-claude-code-command] [data-copy-button]').click();
    expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(command);

    // Ukázkové pokyny jsou podle role a kopírují se tak, jak jsou napsané.
    await expect(page.locator('[data-sample-prompt]')).toHaveCount(prompts.length);
    const keys = await page.locator('[data-sample-prompt]').evaluateAll((items) => items.map((i) => i.getAttribute('data-sample-prompt')));
    expect(keys).toEqual([...prompts]);
    const first = page.locator('[data-sample-prompt]').first();
    const text = (await first.locator('[data-copy-text]').innerText()).trim();
    await first.locator('[data-copy-button]').click();
    await expect(toast(page, 'Pokyn zkopírován do schránky', 'success')).toBeVisible();
    expect((await page.evaluate(() => navigator.clipboard.readText())).trim()).toBe(text);
    await expect(page.locator('[data-prompt-safeguards]')).toContainText('Čtení i zápis');
    // UX review B-417: jen to, co drží server; koncept odpovědi a náhled hromadných akcí má jen pořadatel.
    await expect(page.locator('[data-prompt-safeguard-reply]')).toHaveCount(role === 'organizer' ? 1 : 0);
    await expect(page.locator('[data-prompt-safeguard-preview]')).toHaveCount(role === 'organizer' ? 1 : 0);
    if (role === 'organizer') {
      await expect(page.locator('[data-prompt-safeguard-reply]')).toContainText('jen uloží jako koncept');
      await expect(page.locator('[data-prompt-safeguard-preview]')).toContainText('provede jen to, co v náhledu bylo');
    }
    await expect(page.locator('[data-prompt-safeguard-texts]')).toHaveCount(role === 'organizer' ? 1 : 0);

    // Co AI neuvidí (o zásadách platformy už stránka nemluví: platforma žádné zásady nemá, zásady jsou organizace instance).
    await expect(page.locator('[data-never-seen]')).toContainText('rodná čísla');
    await expect(page.locator('[data-privacy-link]')).toHaveCount(0);
    problems.assertClean();
  });
}

// Připojení se uklízí v `afterEach` (i po pádu testu): účet pořadatele sdílí celý worker a nezrušená připojení by se hromadila ke stropu deseti připojení.
const toDisconnect: Array<{ session: Session; names: string[] }> = [];

test.afterEach(async ({ request }) => {
  for (const { session, names } of toDisconnect.splice(0)) await disconnectApps(request, session, names);
});

test('záložka AI asistent: akce přes nástroj, který zapisuje, je v seznamu Poslední akce AI (organizer)', async ({ page, request, world, problems }) => {
  const session = await world.session('organizer');
  const name = e2eName('Claude');
  toDisconnect.push({ session, names: [name] });
  const { tokens } = await connectViaApi(request, session, name, 'Write');

  // Náhled hromadné změny stavu (dryRun je výchozí): nic se nezmění, volání je přesto v seznamu. Pak volání, které selže: akce, která neexistuje.
  const preview = await callMcpTool(request, tokens.access_token, 'bulk_update_application_status', {
    campId: randomUUID(),
    applicationIds: [randomUUID()],
    newStatus: 'Approved',
  });
  expect(preview, 'náhled hromadné změny je v pořádku').toEqual({ status: 200, isError: false });
  const failed = await callMcpTool(request, tokens.access_token, 'set_camp_registration_open', { campId: randomUUID(), open: true });
  expect(failed.isError, 'neexistující akci nástroj odmítne').toBe(true);

  await useSession(page, session);
  await page.goto('/ai-asistent');
  await waitForAppReady(page);

  const section = page.locator('[data-recent-actions]');
  await expect(section.getByRole('heading', { level: 2 })).toHaveText('Poslední akce AI');
  const own = section.locator('[data-action]').filter({ hasText: name });
  await expect(own).toHaveCount(2);
  // Nejnovější nahoře: nejdřív selhání, pod ním náhled.
  await expect(own.nth(0).locator('[data-action-name]')).toHaveText('Otevřít nebo zavřít přihlášky');
  await expect(own.nth(0).locator('[data-action-result]')).toHaveText('Nepovedlo se. Zkontrolujte stav v aplikaci.');
  await expect(own.nth(1).locator('[data-action-name]')).toHaveText('Hromadně změnit stav přihlášek');
  await expect(own.nth(1).locator('[data-action-result]')).toHaveText('Jen náhled');
  await expect(own.nth(0).locator('[data-action-client]')).toHaveText(name);
  await expect(own.nth(0).locator('[data-action-time]')).toHaveText(/^\d{2}\.\d{2}\.\d{4} \d{2}:\d{2}$/);
  // Seznam nenese nic z parametrů volání: ani id akce, ani přihlášky.
  expect(await section.innerText()).not.toMatch(/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/);
  problems.assertClean();
});
