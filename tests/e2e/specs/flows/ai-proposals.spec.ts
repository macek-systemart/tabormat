import type { APIRequestContext, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { callMcpTool, connectViaApi, disconnectApps } from '../../support/oauth';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { allowSandboxFrameNotice } from '../../support/sandboxFrame';
import { toast } from '../../support/ui';

// Návrhy od AI asistenta (D-123, D-127, W7): nástroj `propose_*` uloží návrh a NIC nezmění. Pořadatel ho vidí na kartě „Návrh AI asistenta“ (rozdíl proti současnému stavu, u HTML náhled
// tak, jak ho přečte příjemce, v rámu se sandboxem bez skriptů), a teprve „Použít“ změnu provede službou, kterou volá aplikace. Každý test má vlastního pořadatele a akci a po sobě odpojí AI
// aplikaci. Neplatný návrh se odmítne hned (nástroj), ne až při kliknutí.

const proposalCard = (page: Page, kind: string) => page.locator(`[data-proposal][data-proposal-kind="${kind}"]`);

async function seed(request: APIRequestContext) {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  return { org, camp };
}

async function connectedClient(request: APIRequestContext, org: api.OrganizerAccount, clientName: string): Promise<string> {
  const { tokens } = await connectViaApi(request, org, clientName, 'Write');
  return tokens.access_token;
}

async function campOf(request: APIRequestContext, org: api.OrganizerAccount, campId: string) {
  return (await (await api.call(request, 'GET', `/api/Camps/${campId}`, { session: org })).json()) as {
    eventType: string;
    showCapacity: boolean;
    requireBirthNumber: boolean;
    termsEnabled: boolean;
    description: string | null;
    maxAge: number | null;
    location: string | null;
  };
}

test.describe('návrhy od AI asistenta', () => {
  test.beforeEach(({ problems }) => allowSandboxFrameNotice(problems));

  test('informace pro rodiče: karta ukáže náhled v rámu bez skriptů, nic se nezmění, „Použít“ text uloží', async ({ page, request, problems }) => {
    const { org, camp } = await seed(request);
    const clientName = api.e2eName('Claude').slice(0, 60);
    const marker = api.uid();
    const parentInfo = async () => ((await (await api.call(request, 'GET', `/api/Camps/${camp.campId}/parent-info`, { session: org })).json()) as { html?: string | null }).html ?? '';
    try {
      const token = await connectedClient(request, org, clientName);
      const called = await callMcpTool(request, token, 'propose_event_parent_info', { campId: camp.campId, html: `<p>Co s sebou: pláštěnku ${marker}</p>` });
      expect(called, 'nástroj uložil návrh').toEqual({ status: 200, isError: false });
      expect(await parentInfo(), 'návrh nic nezměnil').not.toContain(marker);

      await useSession(page, org);
      await page.goto(`/organizer/camps/${camp.campId}?tab=parent-info`);
      await waitForAppReady(page);
      const card = proposalCard(page, 'camp_parent_info');
      await expect(card).toBeVisible();

      // Náhled je HTML tak, jak ho přečte rodič, v rámu `sandbox` bez `allow-scripts`; rám má název (axe).
      const frame = card.locator('[data-proposal-frame]');
      await expect(frame).toHaveCount(1);
      expect((await frame.getAttribute('sandbox')) ?? '', 'náhled je v rámu bez skriptů').not.toContain('allow-scripts');
      await expect(frame).toHaveAttribute('title', /návrh AI/i);
      await expect(card.frameLocator('[data-proposal-frame]').locator('body')).toContainText(marker);
      expect(await seriousA11yViolations(page), 'axe-core: záložka s kartou návrhu').toEqual([]);
      await expectNoHorizontalOverflow(page, 'záložka s kartou návrhu');
      expect(await parentInfo(), 'zobrazení návrhu nic nezměnilo').not.toContain(marker);

      await card.locator('[data-proposal-apply]').click();
      await expect(toast(page, 'Návrh je použitý.', 'success')).toBeVisible();
      await expect(proposalCard(page, 'camp_parent_info')).toHaveCount(0);
      expect(await parentInfo(), 'po „Použít“ je text uložený').toContain(marker);
      problems.assertClean();
    } finally {
      await disconnectApps(request, org, [clientName]);
    }
  });

  test('změna akce s typem, přepínači a vymazáním: do kliknutí se nic nemění, „Použít“ provede jen to, co návrh nastavuje', async ({ page, request, problems }) => {
    const { org, camp } = await seed(request);
    const clientName = api.e2eName('Claude').slice(0, 60);
    try {
      const before = await campOf(request, org, camp.campId);
      expect(before).toMatchObject({ eventType: 'Camp', showCapacity: true, requireBirthNumber: true, termsEnabled: true, maxAge: 15 });
      expect(before.description, 'seed akce má popis').toBeTruthy();

      const token = await connectedClient(request, org, clientName);
      const called = await callMcpTool(request, token, 'propose_event_change', {
        campId: camp.campId,
        eventType: 'Training',
        showCapacity: false,
        requireBirthNumber: false,
        clear: ['description', 'maxAge'],
      });
      expect(called, 'nástroj uložil návrh').toEqual({ status: 200, isError: false });
      expect(await campOf(request, org, camp.campId), 'návrh nic nezměnil').toEqual(before);

      await useSession(page, org);
      await page.goto(`/organizer/camps/${camp.campId}`);
      await waitForAppReady(page);
      const card = proposalCard(page, 'camp_update');
      await expect(card).toBeVisible();
      await expect(card.locator('[data-proposal-field="eventType"]')).toContainText('Soustředění');
      await expect(card.locator('[data-proposal-field="showCapacity"] [data-proposal-value="before"]')).toHaveText('ano');
      await expect(card.locator('[data-proposal-field="showCapacity"] [data-proposal-value="after"]')).toHaveText('ne');
      await expect(card.locator('[data-proposal-field="requireBirthNumber"] [data-proposal-value="after"]')).toHaveText('ne');
      await expect(card.locator('[data-proposal-field="description"] [data-proposal-empty-value]'), 'vymazání je na kartě „Prázdné“').toBeVisible();
      await expect(card.locator('[data-proposal-field="maxAge"] [data-proposal-empty-value]')).toBeVisible();
      expect(await seriousA11yViolations(page), 'axe-core: přehled akce s kartou návrhu změny').toEqual([]);
      await expectNoHorizontalOverflow(page, 'přehled akce s kartou návrhu změny');

      await card.locator('[data-proposal-apply]').click();
      await expect(toast(page, 'Návrh je použitý.', 'success')).toBeVisible();
      const after = await campOf(request, org, camp.campId);
      expect(after).toMatchObject({ eventType: 'Training', showCapacity: false, requireBirthNumber: false, maxAge: null });
      expect(after.description ?? '', 'popis je vymazaný').toBe('');
      expect(after.termsEnabled, 'co návrh nenastavoval, zůstalo').toBe(true);
      expect(after.location, 'místo zůstalo').toBe(before.location);
      problems.assertClean();
    } finally {
      await disconnectApps(request, org, [clientName]);
    }
  });

  test('neplatný návrh nástroj odmítne hned: nevznikne karta a nic se nezmění', async ({ page, request, problems }) => {
    const { org, camp } = await seed(request);
    const clientName = api.e2eName('Claude').slice(0, 60);
    try {
      const before = await campOf(request, org, camp.campId);
      const token = await connectedClient(request, org, clientName);

      const bothSetAndCleared = await callMcpTool(request, token, 'propose_event_change', { campId: camp.campId, description: 'Nový popis.', clear: ['description'] });
      const required = await callMcpTool(request, token, 'propose_event_change', { campId: camp.campId, clear: ['name'] });

      expect(bothSetAndCleared, 'hodnota je buď zadaná, nebo vymazaná').toEqual({ status: 200, isError: true });
      expect(required, 'název akce vymazat nejde').toEqual({ status: 200, isError: true });
      await useSession(page, org);
      await page.goto(`/organizer/camps/${camp.campId}`);
      await waitForAppReady(page);
      await expect(proposalCard(page, 'camp_update')).toHaveCount(0);
      expect(await campOf(request, org, camp.campId)).toEqual(before);
      problems.assertClean();
    } finally {
      await disconnectApps(request, org, [clientName]);
    }
  });
});
