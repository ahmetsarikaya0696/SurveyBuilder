const forbiddenKeys = new Set(['__proto__', 'prototype', 'constructor']);

function requireKey(value) {
  if (typeof value !== 'string' || !/^[a-zA-Z][a-zA-Z0-9_]*$/.test(value) || forbiddenKeys.has(value)) {
    throw new TypeError('Keys must be safe, stable identifiers starting with a letter.');
  }
}

/**
 * Builds a standard Form.io container; no custom renderer registration is required.
 * Answers use { selection: string | Record<string, boolean>, comment: string }.
 * Version 0.1 deliberately supports one shared, always-visible comment field.
 */
export function createChoiceWithComment({
  key, label, choices, multiple = false, required = false,
  commentRequired = false, commentLabel = 'Açıklamanız', maxLength = 2000,
}) {
  requireKey(key);
  if (typeof label !== 'string' || !label.trim()) throw new TypeError('A question label is required.');
  if (!Array.isArray(choices) || choices.length < 2) throw new TypeError('At least two choices are required.');
  if (!Number.isSafeInteger(maxLength) || maxLength < 1 || maxLength > 10000) {
    throw new RangeError('Comment maxLength must be between 1 and 10000.');
  }
  const seen = new Set();
  const values = choices.map(choice => {
    requireKey(choice.value);
    if (seen.has(choice.value)) throw new TypeError('Choice values must be unique.');
    if (typeof choice.label !== 'string' || !choice.label.trim()) throw new TypeError('Choice labels are required.');
    seen.add(choice.value);
    return { label: choice.label, value: choice.value };
  });
  return {
    type: 'container', key, label, input: true, tree: true, hideLabel: false,
    components: [
      {
        type: multiple ? 'selectboxes' : 'radio', key: 'selection', label,
        input: true, values, validate: { required },
      },
      {
        type: 'textarea', key: 'comment', label: commentLabel, input: true,
        rows: 3, editor: '', validate: { required: commentRequired, maxLength },
      },
    ],
  };
}

/** Returns fresh options so one builder cannot mutate another builder's palette. */
export function createSurveyBuilderOptions() {
  const choice = createChoiceWithComment({
    key: 'choiceWithComment', label: 'Seçim ve açıklama',
    choices: [{ label: 'Evet', value: 'yes' }, { label: 'Hayır', value: 'no' }],
  });
  const hiddenTabs = ['api', 'logic', 'layout'].map(key => ({ key, ignore: true }));
  return {
    language: 'tr',
    noDefaultSubmitButton: true,
    i18n: { tr: {
      Submit: 'Gönder', Cancel: 'İptal', Save: 'Kaydet', Remove: 'Sil',
      'Drag and Drop a form component': 'Bir soru sürükleyip bırakın',
      required: '{{field}} zorunludur.',
    } },
    builder: {
      basic: false, advanced: false, data: false, layout: false, premium: false, resource: false,
      survey: {
        title: 'Anket soruları', weight: 0, default: true,
        components: {
          textfield: true, textarea: true, radio: true, selectboxes: true,
          choiceWithComment: {
            title: 'Seçim ve açıklama', key: 'choiceWithComment', icon: 'comment', schema: choice,
          },
        },
      },
    },
    editForm: Object.fromEntries(['textfield', 'textarea', 'radio', 'selectboxes', 'container']
      .map(type => [type, structuredClone(hiddenTabs)])),
  };
}
