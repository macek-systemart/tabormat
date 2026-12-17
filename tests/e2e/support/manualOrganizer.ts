import { expect, type APIRequestContext, type Page } from '@playwright/test';
import { call, consentVersions, type CampPrivacyInfo } from './api';
import { useSession, type Session } from './auth';
import { E2E } from './env';
import { DEMO, openDemo } from './manual';
import { waitForAppReady } from './ready';

// Scénáře návodu pro pořadatele (specs/manual/poradatel-*.spec.ts). Id dema jsou po každém seedu jiná, proto se akce i přihlášky hledají podle jmen.
// Ukázková organizace se jen čte; co scénář musí změnit, mění ve vlastní zkušební organizaci (`trialOrganizer`), kterou nikdo jiný nevidí.

/** Akce ukázkové organizace (DemoData). */
export const EVENTS = {
  summer: 'Letní tábor „Lesní moudrost“',
  trip: 'Víkendová výprava do srubu',
  past: 'Víkendové soustředění oddílu',
  prepared: 'Letní tábor pro starší (příprava)',
} as const;

const ORGANIZATION = { organizationName: 'Táborníci z Vysočiny, z.s.', shortName: 'Táborníci' };

const demoUrl = (path: string) => `${E2E.demoUrl}${path}`;
/** Hlavní instance stacku: jen ona stahuje poštu ze schránky pořadatele (support/inbox.ts). */
export const mainUrl = (path: string) => `${E2E.apiUrl}${path}`;

export interface OrganizerDemo {
  request: APIRequestContext;
  session: Session;
  /** Otevře cestu a počká na dokreslení. */
  open(path: string): Promise<void>;
  /** Cesta k akci podle názvu: `/organizer/camps/{id}` + `suffix`. */
  camp(name: string, suffix?: string): Promise<string>;
  /** Cesta k přihlášce dítěte na akci + `suffix`. */
  application(campName: string, childLastName: string, suffix?: string): Promise<string>;
}

async function getJson<T>(request: APIRequestContext, session: Session, path: string): Promise<T> {
  return (await (await call(request, 'GET', demoUrl(path), { session })).json()) as T;
}

function organizerDemo(page: Page, request: APIRequestContext, session: Session): OrganizerDemo {
  return {
    request,
    session,
    async open(path) {
      await page.goto(demoUrl(path));
      await waitForAppReady(page);
    },
    async camp(name, suffix = '') {
      const { items } = await getJson<{ items: Array<{ id: string; name: string }> }>(
        request,
        session,
        `/api/organizers/${session.organizerId}/camps?page=1&pageSize=50`,
      );
      const camp = items.find((c) => c.name === name);
      expect(camp, `akce „${name}“`).toBeTruthy();
      return `/organizer/camps/${camp!.id}${suffix}`;
    },
    async application(campName, childLastName, suffix = '') {
      const { items } = await getJson<{ items: Array<{ applicationId: string; campId: string; campName: string; childLastName: string }> }>(
        request,
        session,
        `/api/organizers/${session.organizerId}/applications?page=1&pageSize=100`,
      );
      const application = items.find((a) => a.campName === campName && a.childLastName === childLastName);
      expect(application, `přihláška ${childLastName} na „${campName}“`).toBeTruthy();
      return `/organizer/camps/${application!.campId}/participants/${application!.applicationId}${suffix}`;
    },
  };
}

/** Pořadatel ukázkové organizace, jen ke čtení. */
export async function sampleOrganizer(page: Page, request: APIRequestContext): Promise<OrganizerDemo> {
  return organizerDemo(page, request, await openDemo(page, request, DEMO.organizer, '/organizer/camps'));
}

export interface TrialOrganizer extends OrganizerDemo {
  /** Přihlášení rodiče zkušební organizace (`rodic1` až `rodic4` z ukázky). */
  parent(local: string): Promise<Session>;
}

/** Vlastní zkušební organizace: letní tábor ukázky se čtyřmi přihláškami, který scénář smí měnit. */
export async function trialOrganizer(page: Page, request: APIRequestContext): Promise<TrialOrganizer> {
  const created = await call(request, 'POST', demoUrl('/api/demo/organizers'), { data: ORGANIZATION, expectStatus: 201 });
  const { session, password, parentEmail } = (await created.json()) as { session: Session; password: string; parentEmail: string };
  await useSession(page, session);
  return {
    ...organizerDemo(page, request, session),
    async parent(local) {
      const email = parentEmail.replace('rodic1@', `${local}@`);
      const response = await call(request, 'POST', demoUrl('/api/auth/login'), { data: { email, password } });
      return { ...((await response.json()) as Session), email, password };
    },
  };
}

/** Zruší výběr pole, aby na obrázku nebyl jeho zelený rámeček. */
export async function blur(page: Page): Promise<void> {
  await page.evaluate(() => (document.activeElement as HTMLElement | null)?.blur());
}

/** Přepíše texty stránky i náhledu e-mailu v ní: co je v každém běhu jiné nebo patří jen stacku, na obrázek nesmí. */
export async function rewriteTexts(page: Page, pattern: RegExp, replacement: string): Promise<void> {
  await page.evaluate(
    (change) => {
      const frames = [...document.querySelectorAll('iframe')].map((frame) => frame.contentDocument?.body);
      for (const root of [document.body, ...frames]) {
        if (!root) continue;
        const texts = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
        while (texts.nextNode()) {
          const text = texts.currentNode.nodeValue ?? '';
          const changed = text.replace(change.pattern, change.replacement);
          if (changed !== text) texts.currentNode.nodeValue = changed;
        }
      }
    },
    { pattern, replacement },
  );
}

/** Účty zkušební organizace mají v adrese náhodné slovo (`zkouska-<slovo>-rodic1@`); na obrázku je bez něj, aby další běh dal stejný obrázek. */
export const hideTrialWord = (page: Page): Promise<void> => rewriteTexts(page, /zkouska-[^-@]+-/g, '');

/** Malá akce s čekací listinou, která se neptá na rodné číslo, pojišťovnu ani zdraví. Vznikne v demu, s `url = mainUrl` v hlavní instanci stacku. */
export async function openSmallCamp(request: APIRequestContext, organizer: Session, name: string, capacity: number, url = demoUrl): Promise<string> {
  const day = (days: number) => new Date(Date.now() + days * 864e5).toISOString().slice(0, 10);
  const created = await call(request, 'POST', url('/api/camps'), {
    session: organizer,
    data: {
      name,
      eventType: 'Camp',
      startDate: day(90),
      endDate: day(92),
      capacity,
      price: 1800,
      location: 'Srub U Rybníka, Havlíčkobrodsko',
      minAge: 8,
      maxAge: 15,
      allowWaitlist: true,
      fieldSettings: { 'child.birthNumber': 'Hidden', 'child.insurance': 'Hidden', 'child.healthRestrictions': 'Hidden' },
    },
    expectStatus: 201,
  });
  const { campId } = (await created.json()) as { campId: string };
  await call(request, 'PATCH', url(`/api/camps/${campId}/registration`), { session: organizer, data: { isOpen: true } });
  return campId;
}

/** Rodič odešle na akci z `openSmallCamp` přihlášku dítěte (`url` stejné jako u akce). */
export async function sendApplication(
  request: APIRequestContext,
  parent: Session,
  campId: string,
  child: { firstName: string; lastName: string },
  guardian: { firstName: string; lastName: string },
  url = demoUrl,
): Promise<string> {
  const created = await call(request, 'POST', url(`/api/camps/${campId}/applications`), { session: parent, expectStatus: 201 });
  const { applicationId } = (await created.json()) as { applicationId: string };
  const application = (path: string) => url(`/api/applications/${applicationId}/${path}`);
  await call(request, 'PUT', application('child'), {
    session: parent,
    data: { ...child, dateOfBirth: `${new Date().getFullYear() - 9}-03-07`, gender: 'Female', nationality: 'CZ' },
  });
  await call(request, 'PUT', application('guardians'), {
    session: parent,
    data: { primaryGuardian: { ...guardian, relationship: 'Guardian', email: parent.email, phone: '+420 000 240 340', address: 'Hradní 2, 588 56 Telč' } },
  });
  const privacy = (await (await call(request, 'GET', url(`/api/camps/${campId}/privacy-policy`))).json()) as CampPrivacyInfo;
  await call(request, 'PUT', application('consents'), {
    session: parent,
    data: { dataProcessingConsent: true, campTermsConsent: true, organizerPrivacyPolicyConsent: true, ...consentVersions(privacy) },
  });
  await call(request, 'POST', application('submit'), { session: parent });
  return applicationId;
}
