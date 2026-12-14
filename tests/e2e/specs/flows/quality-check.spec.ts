import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { horizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';

// Samotest kontroly přístupnosti (support/quality.ts, D-111): axe nevstupuje do rámů se sandboxem (nevisí), ale samotný rám
// kontroluje, takže rám bez titulku kontrola hlásí.

test('kontrola přístupnosti: rám se sandboxem bez titulku hlásí, s titulkem ne, a kontrola nevisí', async ({ page }) => {
  const markup = (title: string) =>
    `<!doctype html><html lang="cs"><head><title>Zkouška</title></head><body><main><h1>Zkouška</h1>` +
    `<iframe sandbox ${title} srcdoc="&lt;p&gt;Obsah rámu&lt;/p&gt;"></iframe></main></body></html>`;

  await page.setContent(markup(''));
  const withoutTitle = await seriousA11yViolations(page);
  expect(withoutTitle.join('\n'), 'rám bez titulku je porušení').toContain('frame-title');

  await page.setContent(markup('title="Náhled podpisu"'));
  expect(await seriousA11yViolations(page), 'rám s titulkem je čistý').toEqual([]);
});

// Samotest kontroly přetečení (support/quality.ts, B-041): do skutečné obrazovky AppShellu se vloží prvky, které musí
// (a nesmí) shodit matici obrazovek. Bez něj by kontrola mohla tiše přestat cokoli hlásit.

test('kontrola přetečení: hlásí obsah oříznutý kartou a širokou hlavičku, ne posuvnou oblast ani výpustku', async ({ page, world, problems }) => {
  await useSession(page, await world.session('organizer'));
  await page.goto('/organizer/dashboard');
  await waitForAppReady(page);
  expect((await horizontalOverflow(page)).offenders, 'výchozí obrazovka je čistá').toEqual([]);

  const inject = (html: string) =>
    page.evaluate((markup) => {
      document.getElementById('selftest')?.remove();
      const host = document.createElement('div');
      host.id = 'selftest';
      host.innerHTML = markup;
      document.querySelector('[data-app-scroll]')!.prepend(host);
    }, html);

  await test.step('tabulka v kartě s overflow-hidden: stránka nepřeteče, ale pravý sloupec je pryč', async () => {
    await inject('<div id="selftest-card" style="overflow: hidden"><table style="width: 3000px"><tr><td>Akce</td></tr></table></div>');
    const overflow = await horizontalOverflow(page);
    expect(overflow.scrollWidth).toBeGreaterThan(overflow.viewportWidth + 1);
    expect(overflow.offenders.join(', ')).toContain('oříznutý v div#selftest-card');
  });

  await test.step('stejná tabulka v posuvné oblasti (overflow-x-auto) a useknutý text s výpustkou jsou záměr', async () => {
    await inject(
      '<div style="overflow-x: auto"><table style="width: 3000px"><tr><td>Akce</td></tr></table></div>' +
        `<p class="truncate" style="width: 120px">${'Velmi dlouhý název tábora '.repeat(10)}</p>`,
    );
    expect((await horizontalOverflow(page)).offenders).toEqual([]);
  });

  await test.step('široký prvek v hlavičce AppShellu (mimo scroller)', async () => {
    await page.evaluate(() => {
      document.getElementById('selftest')?.remove();
      const wide = document.createElement('span');
      wide.id = 'selftest-header';
      wide.style.cssText = 'display: inline-block; width: 3000px; flex-shrink: 0';
      wide.textContent = 'široký';
      document.querySelector('[data-app-scroll]')!.closest('main')!.querySelector(':scope > header')!.append(wide);
    });
    const overflow = await horizontalOverflow(page);
    expect(overflow.scrollWidth).toBeGreaterThan(overflow.viewportWidth + 1);
    expect(overflow.offenders.join(', ')).toContain('header');
  });

  problems.assertClean();
});
