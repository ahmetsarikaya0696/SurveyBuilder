import { componentDefaults } from './formio-defaults.js';

const supported = new Set(['textfield', 'textarea', 'radio', 'selectboxes', 'container']);
const preserved = new Set(['type', 'key', 'label', 'input', 'hideLabel']);
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);
const fail = path => { throw new TypeError(`${path}: Bu ayar merkezi anket sözleşmesinde desteklenmiyor.`); };

/**
 * Converts pinned Form.io builder output without silently dropping active rules.
 * This is a client adapter, not a security boundary; the central API validates the result again.
 */
export function toSurveyContract(schema) {
  if (!schema || Array.isArray(schema) || typeof schema !== 'object') fail('$');
  for (const key of Object.keys(schema)) if (!['display', 'components'].includes(key)) fail(`$.${key}`);
  if (schema.display !== 'form' || !Array.isArray(schema.components)) fail('$');
  let count = 0;
  function component(source, path, depth) {
    if (!source || typeof source !== 'object' || Array.isArray(source) || !supported.has(source.type)) fail(path);
    if (++count > 200 || depth > 5) fail(path);
    const defaults = componentDefaults[source.type];
    const output = { input: source.input ?? true };
    if (source.type === 'container') output.tree = source.tree ?? true;
    if (source.type === 'textarea') { output.rows = source.rows ?? 3; output.editor = source.editor ?? ''; }
    for (const [key, value] of Object.entries(source)) {
      if (preserved.has(key)) output[key] = structuredClone(value);
      else if (key === 'inputType' && source.type === 'selectboxes' && value === 'checkbox') continue;
      else if (key === 'conditional' && value?.show === null && !value.when && Object.keys(value).every(k=>['show','when','eq'].includes(k))) continue;
      else if (key === 'conditional' && value?.show === true && typeof value.when === 'string' && typeof value.eq === 'string' && Object.keys(value).every(k=>['show','when','eq'].includes(k))) output.conditional=structuredClone(value);
      else if (key === 'id' && typeof value === 'string') continue; // Form.io editor identity, not the answer key.
      else if (key === 'validate') {
        if (!value || typeof value !== 'object' || Array.isArray(value)) fail(`${path}.validate`);
        const validation = {};
        for (const [rule, argument] of Object.entries(value)) {
          if (rule === 'required' && source.type !== 'container') validation.required = argument;
          else if (['minLength', 'maxLength'].includes(rule) && ['textfield', 'textarea'].includes(source.type)) {
            if (argument !== '' && argument !== null) {
              const number = typeof argument === 'string' && /^\d+$/.test(argument) ? Number(argument) : argument;
              if (!Number.isInteger(number) || number < 0 || number > 10000) fail(`${path}.validate.${rule}`);
              validation[rule] = number;
            }
          } else if (!Object.hasOwn(defaults.validate, rule) || !same(argument, defaults.validate[rule])) fail(`${path}.validate.${rule}`);
        }
        if (source.type !== 'container') output.validate = validation;
      } else if (key === 'components' && source.type === 'container') {
        if (!Array.isArray(value)) fail(`${path}.components`);
        output.components = value.map((child, i) => component(child, `${path}.components[${i}]`, depth + 1));
      } else if (key === 'tree' && source.type === 'container') output.tree = value;
      else if (['rows', 'editor'].includes(key) && source.type === 'textarea') output[key] = value;
      else if (key === 'values' && ['radio', 'selectboxes'].includes(source.type)) {
        if (!Array.isArray(value)) fail(`${path}.values`);
        output.values = value.map((choice, i) => {
          if (!choice || typeof choice !== 'object') fail(`${path}.values[${i}]`);
          for (const field of Object.keys(choice)) {
            if (!['label', 'value'].includes(field) && !(field === 'shortcut' && choice[field] === '')) fail(`${path}.values[${i}].${field}`);
          }
          return { label: choice.label, value: choice.value };
        });
      } else if (!Object.hasOwn(defaults, key) || !same(value, defaults[key])) fail(`${path}.${key}`);
    }
    return output;
  }
  return { display: 'form', components: schema.components.map((item, i) => component(item, `$.components[${i}]`, 0)) };
}
