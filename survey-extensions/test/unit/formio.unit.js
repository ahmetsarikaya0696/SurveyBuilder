import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { JSDOM } from 'jsdom';
import { createChoiceWithComment } from '../../src/schema.js';
import { createSurveyInterop } from '../../src/interop.js';

// Exercise the pinned browser distribution, not a mock of Form.io's schema handling.
test('Form.io 5.7 renders both choice modes and round-trips answers', async () => {
  const dom = new JSDOM('<!doctype html><body></body>', {
    url: 'http://localhost/', runScripts: 'outside-only', pretendToBeVisual: true,
  });
  try {
    dom.window.eval(readFileSync(new URL('../../node_modules/@formio/js/dist/formio.full.min.js', import.meta.url), 'utf8'));
    const api = createSurveyInterop(dom.window.Formio);
    const builderHost = dom.window.document.createElement('div');
    dom.window.document.body.append(builderHost);
    await api.mountBuilder(builderHost, { display: 'form', components: [] });
    assert.ok(builderHost.textContent.includes('Anket soruları'));
    assert.ok(builderHost.textContent.includes('Seçim ve açıklama'));
    assert.deepEqual((await api.getSchema(builderHost)).components, []);
    await api.dispose(builderHost);
    for (const multiple of [false, true]) {
      const host = dom.window.document.createElement('div');
      dom.window.document.body.append(host);
      const schema = { display: 'form', components: [createChoiceWithComment({
        key: 'service', label: 'Hizmet?', multiple,
        choices: [{ label: 'Evet', value: 'yes' }, { label: 'Hayır', value: 'no' }],
      })] };
      await api.mountRenderer(host, schema);
      assert.equal(host.querySelectorAll(multiple ? 'input[type=checkbox]' : 'input[type=radio]').length, 2);
      assert.equal(host.querySelectorAll('textarea').length, 1);
      const data = { service: { selection: multiple ? { yes: true, no: false } : 'yes', comment: 'İyi hizmet.' } };
      await api.setAnswers(host, data);
      assert.deepEqual(await api.getAnswers(host), data);
      await api.dispose(host);
    }
  } finally { dom.window.close(); }
});
