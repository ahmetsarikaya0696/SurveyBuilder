import test from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {JSDOM} from 'jsdom';
import {toSurveyContract} from '../../src/contract.js';
import {createSurveyInterop} from '../../src/interop.js';
import {getSurveyTemplates} from '../../src/schema.js';
import {componentDefaults} from '../../src/formio-defaults.js';

const fixture = JSON.parse(readFileSync(new URL('../../../contracts/choice-comment.schema.json', import.meta.url), 'utf8'));
test('normalizes real pinned builder output preserving answer contract', async () => {
  const dom = new JSDOM('<div id="builder"></div>',{url:'http://localhost/',runScripts:'outside-only',pretendToBeVisual:true});
  try {
    dom.window.eval(readFileSync(new URL('../../node_modules/@formio/js/dist/formio.full.min.js',import.meta.url),'utf8'));
    for(const [type, defaults] of Object.entries(componentDefaults)) assert.deepEqual(JSON.parse(JSON.stringify(dom.window.Formio.Components.components[type].schema())),defaults);
    const api=createSurveyInterop(dom.window.Formio), host=dom.window.document.getElementById('builder');
    await api.mountBuilder(host,fixture);
    const normalized=toSurveyContract(await api.getSchema(host));
    // Renderer-added validation.required=false is semantically explicit but optional in the source.
    for (const question of normalized.components) for(const field of question.components) if(field.validate?.required === false) delete field.validate.required;
    const expected=structuredClone(fixture);
    for (const question of expected.components) for(const field of question.components) if(field.validate?.required === false) delete field.validate.required;
    assert.deepEqual(normalized,expected);
    await api.dispose(host);
  } finally {dom.window.close();}
});
test('rejects active code and unsupported validation with precise path',()=>{
  for(const [key,value] of [['calculateValue','alert(1)'],['hidden',true],['unknown',false]]) {
    const schema=structuredClone(fixture);schema.components[0][key]=value;
    assert.throws(()=>toSurveyContract(schema),new RegExp(key));
  }
  const schema=structuredClone(fixture);schema.components[0].components[1].validate.pattern='.*';
  assert.throws(()=>toSurveyContract(schema),/validate.pattern/);
});

test('conditional templates survive the actual builder normalization',async()=>{
 const dom=new JSDOM('<div id="builder"></div>',{url:'http://localhost/',runScripts:'outside-only',pretendToBeVisual:true});
 try{
  dom.window.eval(readFileSync(new URL('../../node_modules/@formio/js/dist/formio.full.min.js',import.meta.url),'utf8'));
  const api=createSurveyInterop(dom.window.Formio),host=dom.window.document.getElementById('builder');
  for(const template of getSurveyTemplates()){
   await api.mountBuilder(host,template.schema);
   const result=toSurveyContract(await api.getSchema(host));
   assert.equal(result.components[0].key,template.schema.components[0].key);
   if(template.id==='feedback')assert.deepEqual(result.components[0].components[2].conditional,{show:true,when:'service.selection',eq:'no'});
   await api.dispose(host);
  }
 }finally{dom.window.close();}
});
