import test from 'node:test';
import assert from 'node:assert/strict';
import { createSurveyInterop } from '../../src/interop.js';

function fixture() {
  const instance = {
    schema: { components: [] }, submission: { data: { answer: 'yes' } }, destroyed: 0,
    async setSubmission(value) { this.submission = value; },
    destroy() { this.destroyed++; },
  };
  const formio = { createForm: async () => instance, builder: async () => instance };
  return { instance, formio, host: {}, api: createSurveyInterop(formio) };
}

test('renderer owns copied answers and disables Form.io transport', async () => {
  const { instance, api, host } = fixture();
  await api.mountRenderer(host, { components: [] });
  assert.equal(instance.nosubmit, true);
  const answer = { answer: 'no' }; await api.setAnswers(host, answer);
  answer.answer = 'mutated';
  const result = await api.getAnswers(host); result.answer = 'also mutated';
  assert.equal(instance.submission.data.answer, 'no');
  await assert.rejects(api.getSchema(host), /builder/);
  await api.dispose(host); await api.dispose(host);
  assert.equal(instance.destroyed, 1);
  await assert.rejects(api.getAnswers(host), /active renderer/);
});

test('builder schema is copied and duplicate mount is rejected', async () => {
  const { api, host, instance } = fixture();
  await api.mountBuilder(host);
  (await api.getSchema(host)).components.push({ type: 'textfield' });
  assert.equal(instance.schema.components.length, 0);
  await assert.rejects(api.mountBuilder(host), /already mounted/);
});

test('disposing during async initialization destroys the late instance once', async () => {
  const { instance, host } = fixture();
  let complete;
  const api = createSurveyInterop({ createForm: () => new Promise(resolve => { complete = resolve; }) });
  const mounting = api.mountRenderer(host, {});
  await Promise.resolve();
  const disposing = api.dispose(host);
  await assert.rejects(api.mountRenderer(host, {}), /already mounted/);
  complete(instance);
  assert.equal(await mounting, false);
  await disposing;
  assert.equal(instance.destroyed, 1);
});

test('creation failure releases host and allows a later retry', async () => {
  const { instance, host } = fixture(); let fail = true;
  const api = createSurveyInterop({ createForm: async () => {
    if (fail) throw new Error('Load failed'); return instance;
  } });
  await assert.rejects(api.mountRenderer(host, {}), /Load failed/);
  fail = false;
  assert.equal(await api.mountRenderer(host, {}), true);
  await api.dispose(host);
});
