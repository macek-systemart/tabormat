// Reads web/src/data/support.json, the one source of truth for the ways to support the project, and derives everything
// that shows them: the Podpořit and Hosting pages of the web, the block in README.md and .github/FUNDING.yml.
// An empty value hides its channel. No dependencies: tools/gen-support.mjs runs it with plain Node.
//
// Keys of FUNDING.yml follow GitHub's documentation ("Displaying a sponsor button in your repository"): one account per
// platform, github and custom take a list, at most four custom links, a link containing a colon is quoted.

export const SITE = 'https://tabormat.cz';
export const REPO = 'https://github.com/macek-systemart/tabormat';
export const SUPPORT_PAGE = `${SITE}/podporit/`;
export const HOSTING_PAGE = `${SITE}/hosting/`;
export const RENDER_DEPLOY_URL = `https://render.com/deploy?repo=${REPO}`;
export const GENERATED_NOTE = 'Vygenerováno nástrojem tools/gen-support.mjs z web/src/data/support.json, ručně neupravovat.';

const ACCOUNT = /^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$/;
const THANKS_DEV = /^u\/gh\/[A-Za-z0-9][A-Za-z0-9-]{0,38}$/;
const TEMPLATE_CODE = /^[A-Za-z0-9_-]{1,64}$/;
const EMAIL = /^[A-Za-z0-9._%+-]+@([A-Za-z0-9-]+\.)+[A-Za-z]{2,}$/;
// Czech account number: optional prefix, number, bank code (e.g. 19-2000145399/0800).
const CZ_ACCOUNT = /^([0-9]{1,6}-)?[0-9]{2,10}\/[0-9]{4}$/;
// SPD (qr-platba.cz): the message may not contain '*'; plain ASCII keeps the QR code valid for every bank.
const SPD_MESSAGE = /^[\x20-\x29\x2B-\x7E]{0,60}$/;

/** Hosting, mail and domain providers that can carry a partner link (affiliates in support.json). */
export const AFFILIATES = ['hostinger', 'contabo', 'active24', 'websupport', 'wedos', 'zoho'];

const SHAPE = {
  github: 'account',
  liberapay: 'account',
  ko_fi: 'account',
  buy_me_a_coffee: 'account',
  thanks_dev: 'thanks_dev',
  paypal: 'paypal',
  stripe_payment_link: 'stripe',
  bank_transfer: { account: 'cz_account', iban: 'iban', message: 'spd_message' },
  railway: { template_code: 'template_code', referral_url: 'https_url' },
  affiliates: Object.fromEntries(AFFILIATES.map((key) => [key, 'https_url'])),
  services_email: 'email',
};

function httpsUrl(value, hosts) {
  let url;
  try {
    url = new URL(value);
  } catch {
    return false;
  }
  if (url.protocol !== 'https:' || url.username || url.password) return false;
  return !hosts || hosts.includes(url.hostname);
}

/** IBAN check digits (ISO 13616, mod 97). */
export function isIban(value) {
  if (!/^[A-Z]{2}[0-9]{2}[A-Z0-9]{11,30}$/.test(value)) return false;
  const digits = (value.slice(4) + value.slice(0, 4)).replace(/[A-Z]/g, (c) => String(c.charCodeAt(0) - 55));
  let rest = 0;
  for (const d of digits) rest = (rest * 10 + Number(d)) % 97;
  return rest === 1;
}

const CHECKS = {
  account: (v) => ACCOUNT.test(v),
  thanks_dev: (v) => THANKS_DEV.test(v),
  paypal: (v) => httpsUrl(v, ['paypal.me', 'www.paypal.me', 'paypal.com', 'www.paypal.com']),
  stripe: (v) => httpsUrl(v, ['buy.stripe.com']),
  cz_account: (v) => CZ_ACCOUNT.test(v),
  iban: (v) => isIban(v),
  spd_message: (v) => SPD_MESSAGE.test(v),
  template_code: (v) => TEMPLATE_CODE.test(v),
  https_url: (v) => httpsUrl(v),
  email: (v) => EMAIL.test(v),
};

const HINTS = {
  account: 'uživatelské jméno (písmena, číslice, . _ -)',
  thanks_dev: 'tvar u/gh/UŽIVATEL',
  paypal: 'odkaz https://paypal.me/…',
  stripe: 'odkaz https://buy.stripe.com/…',
  cz_account: 'číslo účtu ve tvaru [předčíslí-]číslo/kód banky',
  iban: 'platný IBAN bez mezer',
  spd_message: 'nejvýš 60 znaků ASCII bez hvězdičky (bez diakritiky)',
  template_code: 'kód šablony z adresy railway.com/new/template/KÓD',
  https_url: 'celá adresa https://…',
  email: 'e-mailová adresa',
};

function validate(shape, value, path, errors) {
  if (typeof shape === 'string') {
    if (typeof value !== 'string') errors.push(`${path}: má být text`);
    else if (value.trim() !== value) errors.push(`${path}: bez mezer na začátku a na konci`);
    else if (value !== '' && !CHECKS[shape](value)) errors.push(`${path}: očekávám ${HINTS[shape]}`);
    return;
  }
  if (value === null || typeof value !== 'object' || Array.isArray(value)) {
    errors.push(`${path}: má být objekt`);
    return;
  }
  for (const key of Object.keys(value)) {
    if (key.startsWith('$')) continue;
    if (!(key in shape)) errors.push(`${path ? `${path}.` : ''}${key}: neznámý klíč`);
  }
  for (const [key, inner] of Object.entries(shape)) {
    const child = `${path ? `${path}.` : ''}${key}`;
    if (!(key in value)) errors.push(`${child}: chybí (prázdná hodnota kanál skryje)`);
    else validate(inner, value[key], child, errors);
  }
}

/** Builds the SPD string of a donation without an amount (qr-platba.cz: only ACC is mandatory). */
export function spdString(iban, message) {
  return `SPD*1.0*ACC:${iban}*CC:CZK${message ? `*MSG:${message}` : ''}`;
}

/**
 * Validates the parsed support.json and returns what the pages and files show. Throws an Error listing every problem,
 * so a mistake stops the build of the web and the generator instead of hiding a channel.
 */
export function loadSupport(raw) {
  const errors = [];
  validate(SHAPE, raw, '', errors);
  const bank = raw?.bank_transfer;
  if (bank && typeof bank === 'object' && bank.account && !bank.iban) {
    errors.push('bank_transfer.iban: k číslu účtu patří IBAN (QR platba ho potřebuje)');
  }
  if (errors.length) throw new Error(`Neplatný web/src/data/support.json:\n- ${errors.join('\n- ')}`);

  const donations = [];
  if (raw.github)
    donations.push({ key: 'github', label: 'GitHub Sponsors', url: `https://github.com/sponsors/${raw.github}`,
      note: 'Z darů z osobních účtů GitHub nestrhává žádný poplatek.' });
  if (raw.liberapay)
    donations.push({ key: 'liberapay', label: 'Liberapay', url: `https://liberapay.com/${raw.liberapay}`,
      note: 'Pravidelné dary. Liberapay si nic nebere, poplatek účtuje jen platební procesor.' });
  if (raw.ko_fi)
    donations.push({ key: 'ko_fi', label: 'Ko-fi', url: `https://ko-fi.com/${raw.ko_fi}`, note: 'Jednorázový dar.' });
  if (raw.buy_me_a_coffee)
    donations.push({ key: 'buy_me_a_coffee', label: 'Buy Me a Coffee', url: `https://buymeacoffee.com/${raw.buy_me_a_coffee}`,
      note: 'Jednorázový dar.' });
  if (raw.thanks_dev)
    donations.push({ key: 'thanks_dev', label: 'thanks.dev', url: `https://thanks.dev/${raw.thanks_dev}`,
      note: 'Podpora přes thanks.dev.' });
  if (raw.paypal) donations.push({ key: 'paypal', label: 'PayPal', url: raw.paypal, note: 'Jednorázový dar přes PayPal.' });
  if (raw.stripe_payment_link)
    donations.push({ key: 'stripe_payment_link', label: 'Platba kartou', url: raw.stripe_payment_link,
      note: 'Jednorázový dar kartou přes platební bránu Stripe.' });

  const bankTransfer = bank.iban
    ? { account: bank.account, iban: bank.iban, message: bank.message, spd: spdString(bank.iban, bank.message) }
    : null;

  return {
    raw,
    donations,
    bank: bankTransfer,
    railway: {
      templateUrl: raw.railway.template_code
        ? `https://railway.com/new/template/${raw.railway.template_code}?utm_medium=integration&utm_source=button&utm_campaign=tabormat`
        : '',
      referralUrl: raw.railway.referral_url,
    },
    affiliates: { ...raw.affiliates },
    servicesEmail: raw.services_email,
  };
}

const yamlQuote = (s) => `"${s.replace(/\\/g, '\\\\').replace(/"/g, '\\"')}"`;

/** .github/FUNDING.yml, or null when no channel is set (the file is then removed). */
export function fundingYml(support) {
  const { raw } = support;
  const lines = [];
  for (const key of ['github', 'liberapay', 'ko_fi', 'buy_me_a_coffee', 'thanks_dev']) {
    if (raw[key]) lines.push(`${key}: ${raw[key]}`);
  }
  const custom = [];
  if (support.bank) custom.push(SUPPORT_PAGE);
  if (raw.paypal) custom.push(raw.paypal);
  if (raw.stripe_payment_link) custom.push(raw.stripe_payment_link);
  if (custom.length) lines.push(`custom: [${custom.map(yamlQuote).join(', ')}]`);
  if (!lines.length) return null;
  return `# ${GENERATED_NOTE}\n${lines.join('\n')}\n`;
}

/** The text between <!-- support:start --> and <!-- support:end --> in README.md. */
export function readmeSupportBlock(support) {
  const items = support.donations.map((d) => `- [${d.label}](${d.url})`);
  if (support.bank) items.push(`- Převodem na účet ${support.bank.account || support.bank.iban} (QR platba na [webu](${SUPPORT_PAGE}))`);
  const lines = [`<!-- ${GENERATED_NOTE} -->`];
  if (items.length) {
    lines.push('Tabormat je zdarma a bez placených funkcí. Vývoj můžete podpořit dobrovolným darem bez protiplnění:', '', ...items, '');
  } else {
    lines.push('Tabormat je zdarma a bez placených funkcí.', '');
  }
  lines.push(`Všechny možnosti podpory: [tabormat.cz/podporit](${SUPPORT_PAGE}) · kde Tabormat provozovat: [tabormat.cz/hosting](${HOSTING_PAGE})`);
  return lines.join('\n');
}

/** The text between <!-- deploy:start --> and <!-- deploy:end --> in README.md: the deploy buttons. */
export function readmeDeployBlock(support) {
  const lines = [`<!-- ${GENERATED_NOTE} -->`];
  if (support.railway.templateUrl) {
    lines.push(`[![Deploy on Railway](https://railway.com/button.svg)](${support.railway.templateUrl})`);
  }
  lines.push(`[![Deploy to Render](https://render.com/images/deploy-to-render-button.svg)](${RENDER_DEPLOY_URL})`);
  if (support.railway.templateUrl) {
    lines.push('', 'Railway vyplácí autorovi šablony podíl z útraty za služby, které z ní vzniknou (partnerský odkaz).');
  }
  return lines.join('\n');
}

/**
 * Replaces the text between `<!-- NAME:start -->` and `<!-- NAME:end -->`. Returns the text unchanged when the markers are
 * missing (README.md has no such block yet).
 */
export function replaceBlock(text, name, content) {
  const start = `<!-- ${name}:start -->`;
  const end = `<!-- ${name}:end -->`;
  const from = text.indexOf(start);
  const to = text.indexOf(end, from + start.length);
  if (from < 0 || to < 0) return text;
  return `${text.slice(0, from + start.length)}\n${content}\n${text.slice(to)}`;
}
