import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createChoiceWithComment } from '../../src/schema.js';

test('shared .NET contract fixture matches JavaScript schema generation', () => {
  const fixture = JSON.parse(readFileSync(new URL('../../../contracts/choice-comment.schema.json', import.meta.url), 'utf8'));
  assert.deepEqual(fixture, { display: 'form', components: [
    createChoiceWithComment({ key: 'service', label: 'Hizmet?', required: true, commentRequired: true, maxLength: 20,
      choices: [{ label: 'Evet', value: 'yes' }, { label: 'Hayır', value: 'no' }] }),
    createChoiceWithComment({ key: 'features', label: 'Özellikler', multiple: true, required: true,
      choices: [{ label: 'Hız', value: 'speed' }, { label: 'Kalite', value: 'quality' }] }),
  ] });
});
