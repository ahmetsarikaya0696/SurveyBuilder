import test from 'node:test';
import assert from 'node:assert/strict';
import { createChoiceWithComment, createSurveyBuilderOptions } from '../../src/schema.js';

const question = () => ({ key: 'service', label: 'Hizmet?', choices: [
  { label: 'İyi', value: 'good' }, { label: 'Kötü', value: 'bad' },
] });

test('single and multiple choice preserve stable keys and required comment constraints', () => {
  for (const multiple of [false, true]) {
    const schema = createChoiceWithComment({ ...question(), multiple, required: true, commentRequired: true, maxLength: 500 });
    assert.equal(schema.components[0].type, multiple ? 'selectboxes' : 'radio');
    assert.deepEqual(schema.components[1].validate, { required: true, maxLength: 500 });
    assert.equal(schema.components[0].validate.required, true);
    assert.equal(schema.key, 'service');
  }
});

test('rejects ambiguous and unsafe answer keys', () => {
  for (const key of ['__proto__', 'constructor', 'a.b', '']) {
    assert.throws(() => createChoiceWithComment({ ...question(), key }));
    const input = question(); input.choices[0].value = key;
    assert.throws(() => createChoiceWithComment(input));
  }
  const input = question(); input.choices[1].value = 'good';
  assert.throws(() => createChoiceWithComment(input), /unique/);
});

test('validates question shape and bounded comment length', () => {
  for (const maxLength of [0, -1, 1.5, 10001, NaN]) {
    assert.throws(() => createChoiceWithComment({ ...question(), maxLength }));
  }
  assert.throws(() => createChoiceWithComment({ ...question(), choices: [] }));
  assert.throws(() => createChoiceWithComment({ ...question(), label: ' ' }));
});

test('schema and builder options do not share mutable data', () => {
  const input = question(); const schema = createChoiceWithComment(input);
  input.choices[0].label = 'Changed';
  assert.equal(schema.components[0].values[0].label, 'İyi');
  const first = createSurveyBuilderOptions();
  first.builder.survey.components.choiceWithComment.schema.components.length = 0;
  first.editForm.radio[0].ignore = false;
  const second = createSurveyBuilderOptions();
  assert.equal(second.builder.survey.components.choiceWithComment.schema.components.length, 2);
  assert.equal(first.editForm.textarea[0].ignore, true);
  assert.equal(second.editForm.radio[0].ignore, true);
});
