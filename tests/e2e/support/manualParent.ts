import { expect, type APIRequestContext, type Page } from '@playwright/test';
import { call } from './api';
import { useSession, type Session } from './auth';
import { E2E } from './env';
import { openDemo } from './manual';
import { trialOrganizer } from './manualOrganizer';
import { waitForAppReady } from './ready';

// Scénáře návodu pro rodiče (specs/manual/rodic-*.spec.ts). Rodič ukázkové organizace jen čte; co scénář odesílá nebo mění, dělá ve vlastní zkušební
// organizaci, na akci, která se neptá na rodné číslo, pojišťovnu ani zdraví.

const demoUrl = (path: string) => `${E2E.demoUrl}${path}`;
const day = (days: number) => new Date(Date.now() + days * 864e5).toISOString().slice(0, 10);

export interface ParentDemo {
  organizer: Session;
  parent: Session;
  campId: string;
  /** Otevře stránku dema jako rodič. */
  open(path: string): Promise<void>;
}

/** Zkušební organizace s výpravou: doprava, vlastní otázky a dva dokumenty; první je s `documentRequired` povinný už k odeslání. */
export async function parentDemo(page: Page, request: APIRequestContext, { documentRequired = false } = {}): Promise<ParentDemo> {
  const { session: organizer, parent: parentOf } = await trialOrganizer(page, request);
  const parent = await parentOf('rodic1');
  const created = await call(request, 'POST', demoUrl('/api/camps'), {
    session: organizer,
    data: {
      name: 'Výprava do skal',
      eventType: 'Camp',
      startDate: day(90),
      endDate: day(94),
      capacity: 24,
      price: 2400,
      description: 'Pět dní mezi skalami: lezení s instruktorem, noční hra a vaření na ohni. Spíme v turistické ubytovně.',
      location: 'Turistická ubytovna U Skály, Vysočina',
      minAge: 7,
      maxAge: 15,
      showCapacity: true,
      termsEnabled: true,
      termsText: 'Ukázkové podmínky, nejsou právní vzor. Do 30 dnů před začátkem vracíme celou cenu, později polovinu.',
      fieldSettings: { 'child.birthNumber': 'Hidden', 'child.insurance': 'Hidden', 'child.healthRestrictions': 'Hidden' },
      customFields: [
        {
          fieldType: 'Select',
          label: 'Velikost trička',
          sortOrder: 0,
          options: ['128', '140', '152'].map((size, sortOrder) => ({ value: size, label: size, sortOrder })),
        },
        { fieldType: 'ShortText', label: 'S kým chce být dítě na pokoji?', sortOrder: 1, editableAfterSubmit: true },
      ],
    },
    expectStatus: 201,
  });
  const { campId } = (await created.json()) as { campId: string };
  const camp = (path: string) => demoUrl(`/api/camps/${campId}/${path}`);
  for (const document of [
    { name: 'Podepsaný řád výpravy', description: 'Řád najdete v podmínkách. Podepíše ho rodič i dítě.', submissionRequired: documentRequired },
    { name: 'Kopie členského průkazu', description: 'Jen pro členy oddílu.', submissionRequired: false },
  ]) {
    await call(request, 'POST', camp('required-documents'), {
      session: organizer,
      data: { ...document, documentType: 'Jine', allowedFileTypes: ['pdf', 'jpg', 'png'] },
      expectStatus: 201,
    });
  }
  for (const option of [
    { direction: 'Outbound', name: 'Společný vlak', place: 'Jihlava, hlavní nádraží', time: '08:15:00' },
    { direction: 'Return', name: 'Společný vlak', place: 'Jihlava, hlavní nádraží', time: '16:40:00' },
  ]) {
    await call(request, 'POST', camp('transport-options'), { session: organizer, data: option, expectStatus: 201 });
  }
  await call(request, 'PATCH', camp('registration'), { session: organizer, data: { isOpen: true } });
  await useSession(page, parent);
  return {
    organizer,
    parent,
    campId,
    async open(path) {
      await page.goto(demoUrl(path));
      await waitForAppReady(page);
    },
  };
}

/** Otevře jako rodič ukázkové organizace jeho přihlášku na akci `campName`. */
export async function openSampleApplication(page: Page, request: APIRequestContext, email: string, campName: string, query = ''): Promise<void> {
  const session = await openDemo(page, request, email, '/parent/applications');
  const response = await call(request, 'GET', demoUrl('/api/parents/me/applications?page=1&pageSize=50'), { session });
  const { items } = (await response.json()) as { items: Array<{ applicationId: string; campName: string }> };
  const application = items.find((a) => a.campName === campName);
  expect(application, `přihláška ${email} na „${campName}“`).toBeTruthy();
  await page.goto(demoUrl(`/parent/applications/${application!.applicationId}${query}`));
  await waitForAppReady(page);
}
