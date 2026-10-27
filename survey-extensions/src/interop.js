import { createSurveyBuilderOptions } from './schema.js';

/**
 * Owns Form.io instances by host element. Call dispose before removing a host.
 * Transport/authentication remain with MVC or Blazor; this adapter never sends answers.
 */
export function createSurveyInterop(formio) {
  const instances = new Map();

  async function mount(element, schema, kind) {
    if (!element) throw new TypeError('A host element is required.');
    if (instances.has(element)) throw new Error('Host is already mounted; dispose it first.');
    const record = { disposed: false, kind, pending: null };
    instances.set(element, record);
    // Defer creation until the reservation is visible, including to dispose().
    record.pending = Promise.resolve().then(() => kind === 'builder'
      ? formio.builder(element, structuredClone(schema), createSurveyBuilderOptions())
      : formio.createForm(element, structuredClone(schema), { language: 'tr', i18n: createSurveyBuilderOptions().i18n }));
    try {
      const instance = await record.pending;
      if (record.disposed) return false;
      if (kind === 'renderer') {
        instance.nosubmit = true;
        const Observer = element.ownerDocument?.defaultView?.MutationObserver;
        if (Observer) {
          record.observer = new Observer(() => linkFieldErrors(element));
          record.observer.observe(element, {subtree:true,childList:true,attributes:true,attributeFilter:['aria-invalid']});
        }
      }
      return true;
    } catch (error) {
      if (instances.get(element) === record) instances.delete(element);
      throw error;
    }
  }

  async function resolve(element, kind) {
    const record = instances.get(element);
    if (!record || record.disposed || record.kind !== kind) throw new Error(`Host is not an active ${kind}.`);
    const instance = await record.pending;
    if (record.disposed) throw new Error('Host was disposed during initialization.');
    return instance;
  }

  return {
    mountBuilder: (element, schema = { display: 'form', components: [] }) => mount(element, schema, 'builder'),
    mountRenderer: (element, schema) => mount(element, schema, 'renderer'),
    async editQuestion(element, key) {
      const instance = await resolve(element, 'builder');
      const component = instance.webform.getComponent(key);
      if (!component) throw new Error('Soru bulunamadı.');
      instance.editComponent(component.component, component.parent);
      await instance.editForm.ready;
    },
    async getSchema(element) {
      return structuredClone((await resolve(element, 'builder')).schema);
    },
    async setAnswers(element, data) {
      await (await resolve(element, 'renderer')).setSubmission({ data: structuredClone(data) });
    },
    async getAnswers(element) {
      const instance = await resolve(element, 'renderer');
      // Render field-level messages and their native ARIA relationships; the API still validates every answer.
      instance.checkValidity?.(instance.submission.data, true);
      linkFieldErrors(element);
      return structuredClone(instance.submission.data);
    },
    async dispose(element) {
      const record = instances.get(element);
      if (!record || record.disposed) return;
      record.disposed = true;
      record.observer?.disconnect();
      try {
        let instance;
        try { instance = await record.pending; }
        catch { return; } // Failed creation has no instance to destroy; mount reports the error.
        await instance.destroy();
      } finally {
        if (instances.get(element) === record) instances.delete(element);
      }
    },
  };
}

let defaultInterop;
function interop() {
  if (!globalThis.Formio) throw new Error('Load the pinned Form.io browser bundle before importing the adapter.');
  return defaultInterop ??= createSurveyInterop(globalThis.Formio);
}

// Module exports can be invoked directly through Blazor IJSObjectReference.
export const mountBuilder = (element, schema) => interop().mountBuilder(element, schema);
export const mountRenderer = (element, schema) => interop().mountRenderer(element, schema);
export const getSchema = element => interop().getSchema(element);
export const setAnswers = (element, data) => interop().setAnswers(element, data);
export const getAnswers = element => interop().getAnswers(element);
export const dispose = element => interop().dispose(element);

/** Preserve host descriptions while linking Form.io's visible errors to their inputs. */
function linkFieldErrors(host){
 for(const input of host.querySelectorAll?.('input,textarea,select')??[]){
  const previous=new Set((input.dataset.surveyErrorIds??'').split(' ').filter(Boolean));
  const descriptions=(input.getAttribute('aria-describedby')??'').split(' ').filter(id=>id&&!previous.has(id));
  const errors=input.getAttribute('aria-invalid')==='true'
   ? [...(input.closest('.formio-component')?.querySelectorAll('[ref="messageContainer"] .error')??[])] : [];
  const ids=errors.map((error,index)=>error.id||(error.id=input.id+'-survey-error-'+index));
  input.dataset.surveyErrorIds=ids.join(' ');
  const value=[...new Set([...descriptions,...ids])].join(' ');
  if(value)input.setAttribute('aria-describedby',value);else input.removeAttribute('aria-describedby');
 }
}
