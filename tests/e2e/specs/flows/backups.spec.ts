import { readFile } from 'node:fs/promises';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { execSql } from '../../support/db';
import { E2E } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { scaled } from '../../support/timeouts';

// Zálohy instance (fáze 6): vlastník stáhne celou instanci jako ZIP. Stránka varuje, stažení chce heslo a zaškrtnutí „Rozumím“, odkaz
// je jednorázový a soubor stahuje prohlížeč sám (skutečný pg_dump 17 z image proti postgres:17 stacku). Záloha je jedna naráz, proto
// jeden test s vlastním pořadatelem (`e2e-`), který stahuje.

test.describe('zálohy instance', () => {
  test('špatné heslo je hláška, správné stáhne ZIP s databází, soubory a klíči a audit to ukáže', async ({ page, problems, request }) => {
    // Dump celé databáze stacku (všechna data e2e běhu) trvá déle než běžná akce stránky.
    test.setTimeout(scaled(180_000));
    const org = await api.registerOrganizer(request);

    await useSession(page, org);
    await page.goto('/organizer/backups');
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: 'Zálohy' })).toBeVisible();
    await expect(page.locator('[data-backups-warning]')).toContainText('rodných čísel');
    const form = page.locator('[data-backup-download]');
    const password = form.getByLabel(/^Vaše heslo/);
    const understood = form.getByRole('checkbox', { name: /^Rozumím/ });
    const download = form.getByRole('button', { name: 'Stáhnout celou zálohu' });

    await test.step('tlačítko chce heslo i zaškrtnutí; stránka je přístupná a bez vodorovného posuvu', async () => {
      await expect(download).toBeDisabled();
      await password.fill('Spatne-Heslo-123!');
      await expect(download).toBeDisabled();
      await understood.check();
      await expect(download).toBeEnabled();
      expect(await seriousA11yViolations(page), 'axe-core: zálohy').toEqual([]);
      await expectNoHorizontalOverflow(page, 'zálohy');
    });

    await test.step('špatné heslo: hláška serveru, nic se nestáhne', async () => {
      problems.allowStatus('/api/backups/download-link', 400); // záměrně špatné heslo
      await download.click();
      await expect(page.locator('[data-backup-error]').getByText('Heslo je nesprávné.', { exact: true })).toBeVisible();
      await expect(page.locator('[data-backup-started]')).toHaveCount(0);
    });

    await test.step('správné heslo: prohlížeč stáhne ZIP s manifestem, dumpem databáze a klíči', async () => {
      await password.fill(E2E.password);
      const [file] = await Promise.all([page.waitForEvent('download', { timeout: scaled(150_000) }), download.click()]);
      expect(file.suggestedFilename()).toMatch(/^tabormat-zaloha-\d{8}-\d{6}\.zip$/);
      const body = await readFile(await file.path());
      expect(body.subarray(0, 4).equals(Buffer.from([0x50, 0x4b, 0x03, 0x04])), 'soubor je ZIP').toBe(true);
      const text = body.toString('latin1');
      for (const name of ['manifest.json', 'database.dump', 'secrets.json']) {
        expect(text.includes(name), `ZIP obsahuje ${name}`).toBe(true);
      }
      // Dump je v ZIPu bez komprese, takže je v něm vidět hlavička formátu custom ze skutečného pg_dump.
      expect(text.includes('PGDMP'), 'dump databáze z pg_dump').toBe(true);
      await expect(page.locator('[data-backup-started]')).toBeVisible();
      await expect(password, 'další stažení chce heslo znovu').toHaveValue('');
      await expect(download).toBeDisabled();
    });

    await test.step('audit zapsal špatné heslo, odkaz i dokončené stažení a stránka je ukáže', async () => {
      // Audit patří instanci (stránka ukazuje akce všech), proto se záznamy tohoto pořadatele ověří v databázi a na stránce jen jejich řádky.
      const recorded = (action: string) =>
        execSql('SELECT 1 FROM "InstanceAuditEntries" WHERE "UserId" = $1 AND "Action" = $2', [org.userId, action]);
      await expect.poll(() => recorded('backup.downloaded'), { message: 'dokončené stažení je v auditu' }).toBe(1);
      expect(await recorded('backup.link'), 'odkaz je v auditu').toBe(1);
      expect(await recorded('backup.wrong-password'), 'špatné heslo je v auditu').toBe(1);
      await page.reload();
      await waitForAppReady(page);
      const audit = page.locator('[data-backup-audit-list]');
      await expect(audit.locator('[data-audit-action="backup.downloaded"]').first()).toContainText('Záloha stažena');
      await expect(audit.locator('[data-audit-action="backup.link"]').first()).toContainText('Odkaz ke stažení zálohy');
      await expect(audit.locator('[data-audit-action="backup.wrong-password"]').first()).toContainText('Špatné heslo u zálohy');
      // Řádek auditu řekne, kdo akci udělal (e-mail účtu); akce tohoto pořadatele jsou mezi posledními.
      await expect(audit.locator('[data-audit-actor]').filter({ hasText: org.email }).first()).toBeVisible();
    });

    problems.assertClean();
  });
});
