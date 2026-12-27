import { expect, type APIRequestContext, type APIResponse } from '@playwright/test';
import { apiVerifyEmail, bearer, type Session } from './auth';
import { E2E, uniqueEmail } from './env';
import { countMailsWithSubject, VERIFICATION_SUBJECT } from './mailpit';

// Typované seed helpery nad REST API (src/Tabormat.Api/Controllers, DTO v src/Tabormat.Shared/DTOs).
// Enumy DTO jdou po drátě jako jména (JsonStringEnumConverter na typu enumu ve Shared, D-085) v requestech i odpovědích;
// číslo server v requestu ještě přečte, v odpovědi už nepřijde. Výjimka: bitová množina TierFlags zůstává číslo.
// Všechno, co seed vytvoří (účty, e-maily, tábory, kódy), nese prefix e2e-.

export const UserRole = { Organizer: 'Organizer', Parent: 'Parent' } as const;
export const Gender = { Female: 'Female', Male: 'Male', Other: 'Other' } as const;
export const Relationship = { Mother: 'Mother', Father: 'Father', Guardian: 'Guardian', Other: 'Other' } as const;
export const DocumentType = { Jine: 'Jine', ZdravotniPosudek: 'ZdravotniPosudek' } as const;
export const EventType = { Camp: 'Camp', Training: 'Training', Other: 'Other' } as const;

/** Krátký unikátní suffix pro názvy (tábory, kódy, děti). */
export function uid(): string {
  return `${Date.now().toString(36)}${Math.floor(Math.random() * 1e6).toString(36)}`;
}

/** Unikátní název s povinným prefixem e2e-. */
export function e2eName(label: string): string {
  return `e2e-${label} ${uid()}`;
}

type Method = 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';

interface CallOptions {
  session?: Session;
  data?: unknown;
  multipart?: Record<string, string | { name: string; mimeType: string; buffer: Buffer }>;
  /** Očekávaný status (výchozí 2xx). */
  expectStatus?: number;
  maxRedirects?: number;
}

/** Volání API s kontrolou statusu; při chybě vypíše tělo odpovědi do zprávy assertu. */
export async function call(
  request: APIRequestContext,
  method: Method,
  path: string,
  options: CallOptions = {},
): Promise<APIResponse> {
  const url = path.startsWith('http') ? path : `${E2E.apiUrl}${path}`;
  const res = await request.fetch(url, {
    method,
    headers: options.session ? bearer(options.session) : undefined,
    data: options.data,
    multipart: options.multipart,
    maxRedirects: options.maxRedirects,
  });
  const ok = options.expectStatus !== undefined ? res.status() === options.expectStatus : res.ok();
  if (!ok) {
    const body = await res.text().catch(() => '');
    expect(ok, `${method} ${path} → HTTP ${res.status()} ${body.slice(0, 600)}`).toBe(true);
  }
  return res;
}

async function json<T>(res: APIResponse): Promise<T> {
  return (await res.json()) as T;
}

// ---------------------------------------------------------------------------------------------------------------
// Účty

export interface OrganizerAccount extends Session {
  organizerId: string;
  organizationName: string;
}

/**
 * Kolikátý e-mail s ověřovacím kódem má adresát po registraci dostat. Vygenerovaný e-mail je nový, takže první;
 * explicitní e-mail (zvolený specem) už mohl dostat kód ze starší registrace (Mailpit přežije obnovu databáze), a ten by
 * se přečetl místo nového.
 */
async function expectedCodeEmails(request: APIRequestContext, email: string, explicit: boolean): Promise<number> {
  return explicit ? (await countMailsWithSubject(request, email, VERIFICATION_SUBJECT)) + 1 : 1;
}

/**
 * Registrace pořadatele přes API (včetně fakturačních údajů a GDPR souhlasů) a ověření e-mailu kódem z Mailpitu,
 * které přihlásí (D-059). Výchozí e-mail, název organizace i heslo jsou vygenerované (`e2e-` prefix); spec je může
 * přebít v `overrides` (`email`, `organizationName`, `password`) a kód se čte pro ten e-mail.
 */
export async function registerOrganizer(
  request: APIRequestContext,
  overrides: Partial<Record<string, unknown>> = {},
): Promise<OrganizerAccount> {
  const email = (overrides.email as string | undefined) ?? uniqueEmail('organizer');
  const organizationName = (overrides.organizationName as string | undefined) ?? e2eName('Pořadatel');
  const password = (overrides.password as string | undefined) ?? E2E.password;
  const codeEmails = await expectedCodeEmails(request, email, overrides.email !== undefined);
  await call(request, 'POST', '/api/auth/register', {
    data: {
      email,
      password,
      role: UserRole.Organizer,
      organizationName,
      contactEmail: email,
      contactPhone: '777123456',
      billingName: `${organizationName} z.s.`,
      ico: '12345678',
      street: 'Testovací 42',
      city: 'Praha',
      postalCode: '11000',
      country: 'CZ',
      bankAccount: '123456789/0100',
      ...overrides,
    },
    // Stejná odpověď pro nový i existující e-mail (D-059); co se stalo, říká až e-mail.
    expectStatus: 202,
  });
  const session = await apiVerifyEmail(request, email, password, codeEmails);
  expect(session.organizerId, 'ověření e-mailu pořadatele vrací organizerId').toBeTruthy();
  return { ...session, organizerId: session.organizerId!, organizationName };
}

/**
 * Registrace rodiče přes API a ověření e-mailu kódem z Mailpitu, které přihlásí (D-059). Výchozí e-mail a heslo jsou
 * vygenerované (`e2e-` prefix); spec je může zadat explicitně.
 */
export async function registerParent(request: APIRequestContext, account: { email?: string; password?: string } = {}): Promise<Session> {
  const email = account.email ?? uniqueEmail('parent');
  const password = account.password ?? E2E.password;
  const codeEmails = await expectedCodeEmails(request, email, account.email !== undefined);
  await call(request, 'POST', '/api/auth/register', {
    data: { email, password, role: UserRole.Parent },
    expectStatus: 202,
  });
  return apiVerifyEmail(request, email, password, codeEmails);
}

// ---------------------------------------------------------------------------------------------------------------
// Pořadatel: zásady OÚ

/**
 * Zjevně smyšlené právní texty e2e (Tabormat žádné výchozí znění nedodává): zásady mají aspoň 100 znaků, texty souhlasů aspoň 10.
 */
export const E2E_LEGAL = {
  privacyPolicy:
    'Ukázkový text zásad ochrany osobních údajů (e2e). Slouží jen pro testy Tabormatu a není právní vzor. ' +
    'Skutečná organizace sem vloží vlastní zásady ochrany osobních údajů.',
  dataProcessing: 'Ukázkový text souhlasu se zpracováním osobních údajů (e2e) – není právní vzor.',
  privacyPolicyConsent: 'Ukázkový text potvrzení zásad ochrany osobních údajů (e2e) – není právní vzor.',
  selfDeparture: 'Ukázkový text souhlasu se samostatným odjezdem dítěte (e2e) – není právní vzor.',
} as const;

/**
 * Veřejné zásady instance (GET /api/legal/privacy-policy) ukazují jen uložené zásady organizace instance; obě odpovědi 404 nesou
 * jeden z těchto textů (Tabormat.Shared.InstancePrivacyPolicy), podle kterého stránka pozná, co ukázat.
 */
export const INSTANCE_POLICY_ERRORS = {
  notPublished: 'Organizace zatím zásady ochrany osobních údajů nezveřejnila.',
  notSetUp: 'Instance ještě není nastavená.',
} as const;

export async function setPrivacyPolicy(request: APIRequestContext, org: OrganizerAccount, content: string = E2E_LEGAL.privacyPolicy) {
  await call(request, 'PUT', `/api/organizers/${org.organizerId}/privacy-policy`, { session: org, data: { content } });
}

/** What `GET /api/camps/{id}/privacy-policy` returns: the policy and the organizer's consent texts a parent confirms, with their versions. */
export interface CampPrivacyInfo {
  organizerPrivacyPolicyVersion: number;
  dataProcessingVersion: number;
  privacyPolicyConsentTextVersion: number;
  consentFingerprint: string;
  definitions: { key: string }[];
}

/** Only the active consents and the exact versions shown to the test parent. */
export function consentAnswers(privacy: CampPrivacyInfo) {
  const keys = new Set(privacy.definitions.map(d => d.key));
  return {
    dataProcessingConsent: keys.delete('dataProcessing'),
    organizerPrivacyPolicyConsent: keys.delete('privacyPolicy'),
    campTermsConsent: keys.delete('terms'),
    customAnswers: Object.fromEntries([...keys].map(key => [key, true])),
    consentFingerprint: privacy.consentFingerprint,
    organizerPrivacyPolicyVersion: privacy.organizerPrivacyPolicyVersion,
    dataProcessingVersion: privacy.dataProcessingVersion,
    privacyPolicyConsentTextVersion: privacy.privacyPolicyConsentTextVersion,
  };
}

/** Texty souhlasů pořadatele (výchozí smyšlené E2E_LEGAL); bez nich nejde otevřít registraci. */
export async function setConsentTexts(
  request: APIRequestContext,
  org: OrganizerAccount,
  texts: { dataProcessingText?: string; privacyPolicyConsentText?: string; selfDepartureText?: string } = {},
) {
  await call(request, 'PUT', `/api/organizers/${org.organizerId}/consent-texts`, {
    session: org,
    data: {
      dataProcessingText: texts.dataProcessingText ?? E2E_LEGAL.dataProcessing,
      privacyPolicyConsentText: texts.privacyPolicyConsentText ?? E2E_LEGAL.privacyPolicyConsent,
      selfDepartureText: texts.selfDepartureText ?? E2E_LEGAL.selfDeparture,
    },
  });
}

/** Částka tak, jak ji UI vypisuje v Kč (cs-CZ, bez desetinných míst: „1 290“). */
export function czk(amount: number): string {
  return new Intl.NumberFormat('cs-CZ', { maximumFractionDigits: 0 }).format(amount);
}

/** Pořadatel, který smí otevřít registraci: zásady OÚ a texty souhlasů. */
export async function seedOrganizerReadyToOpen(request: APIRequestContext): Promise<OrganizerAccount> {
  const org = await registerOrganizer(request);
  await setPrivacyPolicy(request, org);
  await setConsentTexts(request, org);
  return org;
}

// ---------------------------------------------------------------------------------------------------------------
// Tábory

export interface CampSeed {
  campId: string;
  name: string;
  startDate: Date;
  endDate: Date;
  price: number;
}

function daysFromNow(days: number): Date {
  const d = new Date();
  d.setUTCHours(8, 0, 0, 0);
  d.setUTCDate(d.getUTCDate() + days);
  return d;
}

export async function createCamp(
  request: APIRequestContext,
  org: OrganizerAccount,
  overrides: Record<string, unknown> = {},
): Promise<CampSeed> {
  const name = (overrides.name as string) ?? e2eName('Tábor');
  const startDate = daysFromNow(60);
  const endDate = daysFromNow(67);
  const price = (overrides.price as number) ?? 4500;
  const res = await call(request, 'POST', '/api/camps', {
    session: org,
    data: {
      name,
      eventType: EventType.Camp,
      startDate: startDate.toISOString(),
      endDate: endDate.toISOString(),
      // Vysoká kapacita: rozpracované přihlášky (i z obrazovkových testů průvodce) se počítají do kapacity.
      capacity: 1000,
      price,
      currency: 'CZK',
      description: 'Automaticky vytvořený tábor pro e2e testy.',
      location: 'Sázava, Středočeský kraj',
      minAge: 6,
      maxAge: 15,
      requireBirthNumber: true,
      showCapacity: true,
      termsEnabled: true,
      termsText: 'Podmínky e2e tábora: dítě musí mít s sebou kartičku pojišťovny.',
      ...overrides,
    },
    expectStatus: 201,
  });
  const body = await json<{ campId: string }>(res);
  return { campId: body.campId, name, startDate, endDate, price };
}

export async function openRegistration(request: APIRequestContext, org: OrganizerAccount, campId: string) {
  const res = await call(request, 'PATCH', `/api/camps/${campId}/registration`, { session: org, data: { isOpen: true } });
  expect((await json<{ isRegistrationOpen: boolean }>(res)).isRegistrationOpen).toBe(true);
}

export interface RequiredDocument {
  id: string;
  name: string;
  allowedFileTypes: string[];
  /** true = bez nahraného dokumentu server přihlášku neodešle; false = lze doplnit až po odeslání. */
  submissionRequired: boolean;
}

export async function addRequiredDocument(
  request: APIRequestContext,
  org: OrganizerAccount,
  campId: string,
  name = 'Potvrzení o bezinfekčnosti',
  submissionRequired = true,
): Promise<RequiredDocument> {
  const res = await call(request, 'POST', `/api/camps/${campId}/required-documents`, {
    session: org,
    data: { name, description: 'Podepsané prohlášení rodiče.', documentType: DocumentType.Jine, submissionRequired, allowedFileTypes: ['pdf', 'jpg', 'png'] },
    expectStatus: 201,
  });
  return json<RequiredDocument>(res);
}

export interface CustomField {
  id: string;
  label: string;
  fieldType: string;
  isSensitive?: boolean;
  options?: Array<{ id: string; value: string; label: string }>;
}

export async function addCustomField(
  request: APIRequestContext,
  org: OrganizerAccount,
  campId: string,
  field: { fieldType: string; label: string; isRequired?: boolean; options?: Array<{ value: string; label: string }> },
): Promise<CustomField> {
  const res = await call(request, 'POST', `/api/camps/${campId}/custom-fields`, {
    session: org,
    data: {
      fieldType: field.fieldType,
      label: field.label,
      isRequired: field.isRequired ?? true,
      sortOrder: 0,
      options: field.options?.map((o, i) => ({ ...o, sortOrder: i })),
    },
    expectStatus: 201,
  });
  return json<CustomField>(res);
}

export interface OpenCamp extends CampSeed {
  requiredDocument: RequiredDocument;
  tshirtField: CustomField;
}

/** Otevřený tábor s povinným dokumentem a vlastním polem (výběr velikosti trička). */
export async function seedOpenCamp(request: APIRequestContext, org: OrganizerAccount, overrides: Record<string, unknown> = {}): Promise<OpenCamp> {
  const camp = await createCamp(request, org, overrides);
  const requiredDocument = await addRequiredDocument(request, org, camp.campId);
  const tshirtField = await addCustomField(request, org, camp.campId, {
    fieldType: 'Select',
    label: 'Velikost trička',
    options: [
      { value: 'S', label: 'S' },
      { value: 'M', label: 'M' },
      { value: 'L', label: 'L' },
    ],
  });
  await openRegistration(request, org, camp.campId);
  return { ...camp, requiredDocument, tshirtField };
}

// ---------------------------------------------------------------------------------------------------------------
// Přihlášky

/**
 * Platné rodné číslo pro datum narození (10 číslic, dělitelné 11). U dívek se k měsíci přičítá 50.
 * Server při RequireBirthNumber=true a státním občanství CZ bere datum narození z rodného čísla.
 */
export function birthNumber(dob: Date, gender: 'male' | 'female' = 'male'): string {
  const yy = String(dob.getUTCFullYear() % 100).padStart(2, '0');
  const mm = String(dob.getUTCMonth() + 1 + (gender === 'female' ? 50 : 0)).padStart(2, '0');
  const dd = String(dob.getUTCDate()).padStart(2, '0');
  const base = Number(`${yy}${mm}${dd}`) * 10000;
  const offset = (11 - (base % 11)) % 11;
  // Náhodný násobek 11 → různá rodná čísla pro různé děti.
  const suffix = offset + 11 * Math.floor(Math.random() * 900);
  return `${yy}${mm}${dd}/${String(suffix).padStart(4, '0')}`;
}

export interface ChildSeed {
  firstName: string;
  lastName: string;
  dateOfBirth: Date;
  birthNumber: string;
}

/** Dítě s unikátním příjmením (e2e prefix nejde do jména kvůli validaci; unikátnost zajišťuje suffix). */
export function newChild(): ChildSeed {
  const dob = new Date(Date.UTC(2015, 5, 15));
  const suffix = Array.from({ length: 6 }, () => String.fromCharCode(97 + Math.floor(Math.random() * 26))).join('');
  return {
    firstName: 'Tomáš',
    lastName: `Novák${suffix.charAt(0).toUpperCase()}${suffix.slice(1)}`,
    dateOfBirth: dob,
    birthNumber: birthNumber(dob),
  };
}

export async function healthInsurers(request: APIRequestContext, session: Session) {
  const res = await call(request, 'GET', '/api/health-insurance-companies', { session });
  const list = await json<Array<{ id: string; code: string; name: string }>>(res);
  expect(list.length, 'číselník zdravotních pojišťoven').toBeGreaterThan(0);
  return list;
}

export async function createApplication(request: APIRequestContext, parent: Session, campId: string): Promise<string> {
  const res = await call(request, 'POST', `/api/camps/${campId}/applications`, { session: parent, expectStatus: 201 });
  return (await json<{ applicationId: string }>(res)).applicationId;
}

export async function fillApplication(
  request: APIRequestContext,
  parent: Session,
  applicationId: string,
  camp: { campId: string; tshirtField?: CustomField },
  child: ChildSeed,
) {
  const insurers = await healthInsurers(request, parent);
  await call(request, 'PUT', `/api/applications/${applicationId}/child`, {
    session: parent,
    data: {
      firstName: child.firstName,
      lastName: child.lastName,
      dateOfBirth: child.dateOfBirth.toISOString(),
      gender: Gender.Male,
      nationality: 'CZ',
      birthNumber: child.birthNumber,
      healthInsuranceCompanyId: insurers[0].id,
      healthRestrictions: 'Alergie na pyl.',
    },
  });
  await call(request, 'PUT', `/api/applications/${applicationId}/guardians`, {
    session: parent,
    data: {
      primaryGuardian: {
        firstName: 'Jana',
        lastName: 'Nováková',
        relationship: Relationship.Mother,
        email: parent.email,
        phone: '777123456',
        address: 'Testovací 1, Praha',
      },
    },
  });
  const privacy = await json<CampPrivacyInfo>(await call(request, 'GET', `/api/camps/${camp.campId}/privacy-policy`));
  await call(request, 'PUT', `/api/applications/${applicationId}/consents`, {
    session: parent,
    data: {
      ...consentAnswers(privacy),
      parentNote: 'Poznámka z e2e seedu.',
    },
  });
  if (camp.tshirtField) {
    await call(request, 'PUT', `/api/applications/${applicationId}/custom-fields`, {
      session: parent,
      data: { values: [{ customFieldId: camp.tshirtField.id, value: 'M' }] },
    });
  }
}

export async function submitApplication(request: APIRequestContext, parent: Session, applicationId: string) {
  await call(request, 'POST', `/api/applications/${applicationId}/submit`, { session: parent });
}

export interface ApplicationSeed {
  applicationId: string;
  child: ChildSeed;
  parent: Session;
  /** Dokument nahraný před odesláním k povinnému dokumentu tábora (camp.requiredDocument), pokud ho tábor má. */
  uploadedDocumentId?: string;
}

/**
 * Vytvoří, vyplní a odešle přihlášku nového (nebo daného) rodiče na otevřený tábor. Dokument povinný k odeslání
 * (camp.requiredDocument se submissionRequired) se nahraje před odesláním — bez něj server přihlášku odmítne (400).
 */
export async function seedSubmittedApplication(
  request: APIRequestContext,
  camp: { campId: string; tshirtField?: CustomField; requiredDocument?: RequiredDocument },
  parent?: Session,
): Promise<ApplicationSeed> {
  const p = parent ?? (await registerParent(request));
  const child = newChild();
  const applicationId = await createApplication(request, p, camp.campId);
  await fillApplication(request, p, applicationId, camp, child);
  const uploadedDocumentId = camp.requiredDocument?.submissionRequired
    ? await uploadApplicationDocument(request, p, applicationId, camp.requiredDocument.id)
    : undefined;
  await submitApplication(request, p, applicationId);
  return { applicationId, child, parent: p, uploadedDocumentId };
}

export async function uploadApplicationDocument(
  request: APIRequestContext,
  parent: Session,
  applicationId: string,
  requiredDocumentId: string,
  file = { name: 'potvrzeni.pdf', mimeType: 'application/pdf', buffer: minimalPdf('Potvrzeni e2e') },
): Promise<string> {
  const res = await call(request, 'POST', `/api/applications/${applicationId}/documents`, {
    session: parent,
    multipart: { requiredDocumentId, file },
    expectStatus: 201,
  });
  const body = await json<{ id?: string; documentId?: string }>(res);
  return (body.id ?? body.documentId)!;
}

export async function setApplicationStatus(
  request: APIRequestContext,
  org: OrganizerAccount,
  applicationId: string,
  newStatus: 'Approved' | 'Rejected' | 'PendingCompletion' | 'Waitlisted',
  rejectionReason?: string,
) {
  await call(request, 'PATCH', `/api/applications/${applicationId}/status`, {
    session: org,
    data: { newStatus, rejectionReason },
  });
}

export async function generateInvoice(request: APIRequestContext, org: OrganizerAccount, applicationId: string) {
  const res = await call(request, 'POST', `/api/applications/${applicationId}/invoices/generate`, { session: org, data: {} });
  return json<{ invoiceId: string; invoiceNumber: string; amount: number; status: string }>(res);
}

// ---------------------------------------------------------------------------------------------------------------
// Soubory pro upload

/** Minimální validní PDF s jedním řádkem textu. */
export function minimalPdf(text: string): Buffer {
  const content = `BT /F1 18 Tf 50 750 Td (${text}) Tj ET`;
  const objects = [
    '<< /Type /Catalog /Pages 2 0 R >>',
    '<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
    '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>',
    `<< /Length ${content.length} >>\nstream\n${content}\nendstream`,
    '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>',
  ];
  let pdf = '%PDF-1.4\n';
  const offsets: number[] = [];
  objects.forEach((obj, i) => {
    offsets.push(pdf.length);
    pdf += `${i + 1} 0 obj\n${obj}\nendobj\n`;
  });
  const xref = pdf.length;
  pdf += `xref\n0 ${objects.length + 1}\n0000000000 65535 f \n`;
  pdf += offsets.map((o) => `${String(o).padStart(10, '0')} 00000 n \n`).join('');
  pdf += `trailer\n<< /Size ${objects.length + 1} /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF\n`;
  return Buffer.from(pdf, 'latin1');
}

/** 1×1 PNG (pro upload fotky tábora). */
export function tinyPng(): Buffer {
  return Buffer.from(
    'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==',
    'base64',
  );
}

/** Výrobce zařízení v EXIF fotky {@link exifJpeg}; uložený obrázek ho nesmí obsahovat. */
export const EXIF_DEVICE_MARKER = 'TabormatTestCam';

/**
 * JPEG 40×20 (levá polovina červená, pravá modrá) s EXIF jako z telefonu: výrobce {@link EXIF_DEVICE_MARKER},
 * orientace 6 (zobrazit otočené o 90° doprava) a GPS poloha (smyšlená, 49°30′ s. š., 15°15′ v. d.). D-057.
 */
export function exifJpeg(): Buffer {
  return Buffer.from(
    '/9j/4QCwRXhpZgAATU0AKgAAAAgAAwEPAAIAAAAQAAAAaAESAAMAAAABAAYAAIglAAQAAAABAAAAMgAAAAAABAABAAIAAAACTgAAAAACAAUAAAADAAAA' +
      'eAADAAIAAAACRQAAAAAEAAUAAAADAAAAkAAAAABUYWJvcm1hdFRlc3RDYW0AAAAAMQAAAAEAAAAeAAAAAQAAAAAAAAABAAAADwAAAAEAAAAPAAAAAQAA' +
      'AAAAAAAB/+AAEEpGSUYAAQEAAAEAAQAA/9sAQwADAgIDAgIDAwMDBAMDBAUIBQUEBAUKBwcGCAwKDAwLCgsLDQ4SEA0OEQ4LCxAWEBETFBUVFQwPFxgW' +
      'FBgSFBUU/9sAQwEDBAQFBAUJBQUJFA0LDRQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQU/8AAEQgAFAAoAwEi' +
      'AAIRAQMRAf/EAB8AAAEFAQEBAQEBAAAAAAAAAAABAgMEBQYHCAkKC//EALUQAAIBAwMCBAMFBQQEAAABfQECAwAEEQUSITFBBhNRYQcicRQygZGhCCNC' +
      'scEVUtHwJDNicoIJChYXGBkaJSYnKCkqNDU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6g4SFhoeIiYqSk5SVlpeYmZqio6Slpqeo' +
      'qaqys7S1tre4ubrCw8TFxsfIycrS09TV1tfY2drh4uPk5ebn6Onq8fLz9PX29/j5+v/EAB8BAAMBAQEBAQEBAQEAAAAAAAABAgMEBQYHCAkKC//EALUR' +
      'AAIBAgQEAwQHBQQEAAECdwABAgMRBAUhMQYSQVEHYXETIjKBCBRCkaGxwQkjM1LwFWJy0QoWJDThJfEXGBkaJicoKSo1Njc4OTpDREVGR0hJSlNUVVZX' +
      'WFlaY2RlZmdoaWpzdHV2d3h5eoKDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uLj5OXm5+jp6vLz9PX2' +
      '9/j5+v/aAAwDAQACEQMRAD8A+dKKKK/DD/VM4H4q/wDML/7a/wDslcBXf/FX/mF/9tf/AGSuAr/VTwS/5IDLv+4v/p+of5r+L/8AyW+P/wC4f/pmmFFF' +
      'FfuR+OHvtFFFf4cn+xZwPxV/5hf/AG1/9krgKKK/1U8Ev+SAy7/uL/6fqH+a/i//AMlvj/8AuH/6ZphRRRX7kfjh/9k=',
    'base64',
  );
}

/**
 * Šedá fotka 4032 × 3024 px (rozměr 12MPx fotky z telefonu, D-072) jako nejmenší platný baseline JPEG: jedna složka,
 * Huffmanovy tabulky s jediným jednobitovým kódem a každý blok 8 × 8 jen „rozdíl DC 0“ a „konec bloku“, tedy 2 nulové
 * bity na blok (47 628 bajtů dat). Knihovna na obrázky v e2e není, proto ručně.
 */
export function phonePhotoJpeg(): Buffer {
  const width = 4032;
  const height = 3024;
  const segment = (marker: number, body: number[]) =>
    Buffer.from([0xff, marker, (body.length + 2) >> 8, (body.length + 2) & 0xff, ...body]);
  const oneCodeTable = (tableClass: number) => [tableClass << 4, 1, ...Array<number>(15).fill(0), 0x00];
  const blocks = (width / 8) * (height / 8);
  return Buffer.concat([
    Buffer.from([0xff, 0xd8]), // SOI
    segment(0xdb, [0x00, ...Array<number>(64).fill(1)]), // DQT: tabulka 0, samé jedničky
    segment(0xc0, [8, height >> 8, height & 0xff, width >> 8, width & 0xff, 1, 1, 0x11, 0]), // SOF0: 1 složka
    segment(0xc4, [...oneCodeTable(0), ...oneCodeTable(1)]), // DHT: DC kategorie 0 = „0“, AC konec bloku = „0“
    segment(0xda, [1, 1, 0x00, 0, 63, 0]), // SOS
    Buffer.alloc((blocks * 2) / 8), // každý blok: bit DC + bit konce bloku
    Buffer.from([0xff, 0xd9]), // EOI
  ]);
}

/** Značky segmentů JPEG před obrazovými daty (SOS), např. 0xE1 = APP1 (EXIF / XMP). */
export function jpegMarkers(jpeg: Buffer): number[] {
  const markers: number[] = [];
  let i = 2; // za SOI
  while (i + 4 <= jpeg.length && jpeg[i] === 0xff) {
    const marker = jpeg[i + 1];
    markers.push(marker);
    if (marker === 0xda) break;
    i += 2 + jpeg.readUInt16BE(i + 2);
  }
  return markers;
}

/** Rozměry JPEG z hlavičky snímku (SOF). */
export function jpegSize(jpeg: Buffer): { width: number; height: number } | null {
  let i = 2;
  while (i + 9 <= jpeg.length && jpeg[i] === 0xff) {
    const marker = jpeg[i + 1];
    if (marker >= 0xc0 && marker <= 0xcf && ![0xc4, 0xc8, 0xcc].includes(marker)) {
      return { height: jpeg.readUInt16BE(i + 5), width: jpeg.readUInt16BE(i + 7) };
    }
    i += 2 + jpeg.readUInt16BE(i + 2);
  }
  return null;
}
