// Tests of the check of the user manual (tools/manual.mjs).
//   node --test tools/test-manual.mjs
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { changed, check, routesOf, screensOf } from './manual.mjs';

const CHAPTER = 'web/src/content/docs/dokumentace/akce.mdx';
const manual = (patch = {}) => {
  const chapter = { path: CHAPTER, screens: ['/camps'], shots: ['akce'] };
  return {
    routes: ['/camps', '/design-tokens'],
    exceptions: { '/design-tokens': 'jen vývoj' },
    pages: [chapter],
    chapters: [chapter],
    files: ['akce'],
    scenarios: ['akce'],
    razor: [
      { path: 'src/Tabormat.Frontend/Pages/Camps.razor', text: '@page "/camps"\n<CampList />' },
      { path: 'src/Tabormat.Frontend/Components/CampList.razor', text: '<CampCard Camp="c" />' },
      { path: 'src/Tabormat.Frontend/Components/CampCard.razor', text: '<div></div>' },
      { path: 'src/Tabormat.Frontend/Components/CampCardFooter.razor', text: '<div></div>' },
    ],
    ...patch,
  };
};

test('reads the screens of the front matter', () => {
  assert.deepEqual(screensOf('---\ntitle: Akce\nobrazovky:\n  - /camps\n  - "/camps/{CampId:guid}"\nsidebar:\n  order: 1\n---\n- /text'), [
    '/camps',
    '/camps/{CampId:guid}',
  ]);
  assert.deepEqual(screensOf('---\ntitle: Akce\n---\nobrazovky:\n  - /camps'), []);
});

test('a complete manual passes', () => assert.deepEqual(check(manual()), []));

test('a screen without a chapter, a screenshot without a file or a scenario and an unused file fail', () => {
  assert.match(check(manual({ routes: ['/camps', '/design-tokens', '/new'] })).join(), /\/new nemá kapitolu/);
  assert.match(check(manual({ files: [] })).join(), /chybí obrázek/);
  assert.match(check(manual({ scenarios: [] })).join(), /nemá scénář/);
  assert.match(check(manual({ files: ['akce', 'old'] })).join(), /old\.webp nikde/);
  assert.match(check(manual({ scenarios: ['akce', 'akce'] })).join(), /víc scénářů/);
  assert.match(check(manual({ routes: ['/camps'] })).join(), /není v tests/);
  assert.match(check(manual({ exceptions: { '/design-tokens': ' ' } })).join(), /nemá důvod/);
});

test('a component belongs to the pages that use it, also indirectly and only by its whole name', () => {
  const { razor } = manual();
  assert.deepEqual(routesOf('src/Tabormat.Frontend/Components/CampCard.razor', razor), ['/camps']);
  assert.deepEqual(routesOf('src/Tabormat.Frontend/Components/CampCardFooter.razor', razor), []);
});

test('a changed screen needs its chapter or screenshot', () => {
  const component = 'src/Tabormat.Frontend/Components/CampCard.razor';
  assert.equal(changed(manual(), [component]).length, 1);
  assert.deepEqual(changed(manual(), [component, CHAPTER]), []);
  assert.deepEqual(changed(manual(), [component, 'web/src/assets/screenshots/akce.webp']), []);
  assert.deepEqual(changed(manual(), ['src/Tabormat.Api/Program.cs']), []);
});
