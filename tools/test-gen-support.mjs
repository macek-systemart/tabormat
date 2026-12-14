// Tests of the support configuration (web/src/lib/support.mjs, used by tools/gen-support.mjs and the web).
//   node --test tools/test-gen-support.mjs
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import {
  fundingYml,
  isIban,
  loadSupport,
  readmeDeployBlock,
  readmeSupportBlock,
  replaceBlock,
  spdString,
} from '../web/src/lib/support.mjs';

const committed = JSON.parse(readFileSync(new URL('../web/src/data/support.json', import.meta.url), 'utf8'));
const withValues = (patch) => ({ ...structuredClone(committed), ...patch });
// The example IBAN of ISpdQrCodeService (account 19-2000145399/0800); its check digits are valid.
const IBAN = 'CZ6508000000192000145399';

test('the committed support.json is valid and shows only GitHub Sponsors', () => {
  const support = loadSupport(committed);
  assert.deepEqual(support.donations.map((d) => d.key), ['github']);
  assert.equal(support.bank, null);
  assert.equal(support.railway.templateUrl, '');
  assert.equal(fundingYml(support).split('\n').filter((l) => l && !l.startsWith('#')).join('\n'), 'github: macek-systemart');
});

test('every problem is reported at once and unknown keys are refused', () => {
  const raw = withValues({ github: 'bad name', patreon: 'x', paypal: 'http://paypal.me/x' });
  raw.bank_transfer = { account: '123/0800', iban: 'CZ0000000000000000000000', message: 'Dar*Tabormat' };
  assert.throws(() => loadSupport(raw), (error) => {
    for (const key of ['github', 'patreon', 'paypal', 'bank_transfer.iban', 'bank_transfer.message']) {
      assert.match(error.message, new RegExp(`- ${key.replace('.', '\\.')}:`));
    }
    return true;
  });
});

test('a missing key is an error, so a typo never hides a channel silently', () => {
  const raw = withValues({});
  delete raw.ko_fi;
  assert.throws(() => loadSupport(raw), /ko_fi: chybí/);
});

test('an account number needs its IBAN', () => {
  const raw = withValues({ bank_transfer: { account: '19-2000145399/0800', iban: '', message: '' } });
  assert.throws(() => loadSupport(raw), /bank_transfer\.iban/);
});

test('IBAN check digits', () => {
  assert.equal(isIban(IBAN), true);
  assert.equal(isIban('CZ6508000000192000145398'), false);
  assert.equal(isIban('cz6508000000192000145399'), false);
});

test('SPD string of a donation has the account, the currency and the message, and no amount', () => {
  assert.equal(spdString(IBAN, 'Dar Tabormat'), `SPD*1.0*ACC:${IBAN}*CC:CZK*MSG:Dar Tabormat`);
  assert.equal(spdString(IBAN, ''), `SPD*1.0*ACC:${IBAN}*CC:CZK`);
});

test('filled configuration: FUNDING.yml keys, custom links and README blocks', () => {
  const support = loadSupport(withValues({
    liberapay: 'tabormat',
    thanks_dev: `u/gh/${committed.github}`,
    paypal: 'https://paypal.me/tabormat',
    stripe_payment_link: 'https://buy.stripe.com/test_123',
    bank_transfer: { account: '19-2000145399/0800', iban: IBAN, message: 'Dar Tabormat' },
    railway: { template_code: 'AbC_1-2', referral_url: 'https://railway.com/?referralCode=x' },
  }));
  assert.equal(fundingYml(support), [
    '# Vygenerováno nástrojem tools/gen-support.mjs z web/src/data/support.json, ručně neupravovat.',
    'github: macek-systemart',
    'liberapay: tabormat',
    `thanks_dev: u/gh/${committed.github}`,
    'custom: ["https://tabormat.cz/podporit/", "https://paypal.me/tabormat", "https://buy.stripe.com/test_123"]',
    '',
  ].join('\n'));
  const block = readmeSupportBlock(support);
  assert.match(block, /\[Liberapay\]\(https:\/\/liberapay\.com\/tabormat\)/);
  assert.match(block, /Převodem na účet 19-2000145399\/0800/);
  const deploy = readmeDeployBlock(support);
  assert.match(deploy, /railway\.com\/new\/template\/AbC_1-2\?utm_medium=integration&utm_source=button&utm_campaign=tabormat/);
  assert.match(deploy, /partnerský odkaz/);
  assert.ok(deploy.includes('render.com/deploy?repo=https://github.com/macek-systemart/tabormat'), deploy);
});

test('without any channel there is no FUNDING.yml and no Railway button', () => {
  const support = loadSupport(withValues({ github: '' }));
  assert.equal(fundingYml(support), null);
  assert.doesNotMatch(readmeDeployBlock(support), /railway/i);
});

test('replaceBlock fills only an existing block and keeps the rest of the file', () => {
  const readme = '# T\n\n## Podpora\n<!-- support:start -->\nold\n<!-- support:end -->\n\nend\n';
  assert.equal(replaceBlock(readme, 'support', 'new'), '# T\n\n## Podpora\n<!-- support:start -->\nnew\n<!-- support:end -->\n\nend\n');
  assert.equal(replaceBlock('# T\n', 'support', 'new'), '# T\n');
  assert.equal(replaceBlock('<!-- support:end --> <!-- support:start -->', 'support', 'x'), '<!-- support:end --> <!-- support:start -->');
});
