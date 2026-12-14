import type { APIRequestContext } from '@playwright/test';
import type { ParamKey, Role } from '../routes';
import * as api from './api';
import { apiLogin, type Session } from './auth';
import { E2E } from './env';
import { deliverToInbox, newInboxSender, seedAiReplyDraft } from './inbox';

/**
 * Sdílená data jednoho workeru (seed jednou na worker, viz support/fixtures.ts):
 * pořadatel s otevřeným táborem (povinný dokument + vlastní pole), rodič s jednou odeslanou přihláškou a jedna
 * zpráva ve schránce pořadatele s konceptem odpovědi od AI asistenta (`params.EmailId`).
 * Jen pro čtení — testy, které data mění (stavy, faktury, hromadné akce), si seedují vlastní.
 * Pořadatel a rodič se registrují přes API a e-mail ověří kódem z Mailpitu (D-059, `api.registerOrganizer` /
 * `api.registerParent`), takže se pak přihlašují běžně (obnova session níže).
 */
export interface World {
  organizer: api.OrganizerAccount;
  parent: Session;
  camp: api.OpenCamp;
  application: api.ApplicationSeed;
  params: Record<ParamKey, string>;
  /** Platná session pro roli (JWT žije 60 min → po 40 min se worker přihlásí znovu). */
  session(role: Exclude<Role, 'anonymous'>): Promise<Session>;
}

const TOKEN_MAX_AGE_MS = 40 * 60 * 1000;

export async function createWorld(request: APIRequestContext): Promise<World> {
  // Seed zakládá účty a tábory — proti veřejnému demu smí běžet jen read-only smoke (specs/demo-smoke.spec.ts).
  if (!E2E.isLocal) throw new Error(`seed dat (world) běží jen proti lokálnímu e2e stacku, ne proti cíli ${E2E.target}`);
  const organizer = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, organizer);
  const application = await api.seedSubmittedApplication(request, camp);
  const parent = application.parent;
  // Zpráva ve schránce pořadatele (D-101): detail `/organizer/inbox/{EmailId}` potřebuje existující zprávu; doručí se SMTP a počká se na zpracování.
  const inboxEmailId = await deliverToInbox(request, organizer, {
    from: newInboxSender(),
    subject: `e2e-${api.uid()} Dotaz ve schrance`,
    body: 'Dobry den, ptam se na tabor.',
  });
  // Koncept od AI asistenta (D-120) u téže zprávy: matice obrazovek tak projde i detail zprávy s boxem „Koncept od AI asistenta“ (axe, přetečení, světlé i tmavé téma).
  await seedAiReplyDraft(organizer, inboxEmailId, 'Claude', 'Dobry den, na tabor se prihlasuje od 6 let. Tesime se na vas.');

  const sessions: Record<Exclude<Role, 'anonymous'>, { session: Session; at: number }> = {
    organizer: { session: organizer, at: Date.now() },
    parent: { session: parent, at: Date.now() },
  };

  return {
    organizer,
    parent,
    camp,
    application,
    params: { CampId: camp.campId, ApplicationId: application.applicationId, OrganizerId: organizer.organizerId, EmailId: inboxEmailId },
    async session(role) {
      const entry = sessions[role];
      if (Date.now() - entry.at > TOKEN_MAX_AGE_MS) {
        const fresh = await apiLogin(request, entry.session.email, entry.session.password);
        sessions[role] = { session: { ...entry.session, ...fresh }, at: Date.now() };
      }
      return sessions[role].session;
    },
  };
}
