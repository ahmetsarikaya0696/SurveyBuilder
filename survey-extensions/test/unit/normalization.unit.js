import test from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {JSDOM} from 'jsdom';
import {toSurveyContract} from '../../src/contract.js';
import {createSurveyInterop} from '../../src/interop.js';
import {getSurveyTemplates,createSurveyBuilderOptions} from '../../src/schema.js';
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

test('Turkish property editor exposes only supported settings and emits a valid condition',async()=>{
 const dom=new JSDOM('<div></div>',{url:'http://localhost/',runScripts:'outside-only',pretendToBeVisual:true});
 try{
  dom.window.eval(readFileSync(new URL('../../node_modules/@formio/js/dist/formio.full.min.js',import.meta.url),'utf8'));
  const Formio=dom.window.Formio,options=createSurveyBuilderOptions();
  const editSchema=Formio.Components.components.textarea.editForm(options.editForm.textarea);
  const tabs=editSchema.components.find(c=>c.key==='tabs').components;
  assert.deepEqual(Array.from(tabs,t=>t.key),['survey']);
  assert.equal(tabs[0].label,'Soru ayarları');
  const form=await Formio.createForm(dom.window.document.querySelector('div'),editSchema);
  await form.setSubmission({data:{type:'textarea',key:'reason',label:'Açıklama',input:true,validate:{required:true},conditional:{when:'service.selection',eq:'no'}}});
  form.checkData(form.submission.data,{noValidate:true});
  const source=JSON.parse(JSON.stringify(form.submission.data));
  assert.equal(source.conditional.show,true);
  assert.deepEqual(toSurveyContract({display:'form',components:[source]}).components[0].conditional,{show:true,when:'service.selection',eq:'no'});
  form.destroy();
 }finally{dom.window.close();}
});

test('renderer links required-field errors to labeled inputs and clears stale links',async()=>{
 const dom=new JSDOM('<main></main>',{url:'http://localhost/',runScripts:'outside-only',pretendToBeVisual:true});
 try{
  dom.window.eval(readFileSync(new URL('../../node_modules/@formio/js/dist/formio.full.min.js',import.meta.url),'utf8'));
  const api=createSurveyInterop(dom.window.Formio),host=dom.window.document.querySelector('main');
  for(const type of ['textfield','radio','selectboxes']){
  const field={type,key:'answer',label:'Yanıt',input:true,validate:{required:true}};
  if(type!=='textfield')field.values=[{label:'Evet',value:'yes'}];
  await api.mountRenderer(host,{display:'form',components:[field]});
  await api.getAnswers(host);
  const input=host.querySelector('input');
  assert.ok(host.querySelector('label[for="'+input.id+'"]'));
  if(type==='textfield')assert.equal(input.getAttribute('aria-invalid'),'true');
  const errorId=input.getAttribute('aria-describedby');assert.ok(errorId);
  assert.match(dom.window.document.getElementById(errorId).textContent,/zorunludur/);
  await api.setAnswers(host,{answer:type==='textfield'?'Geçerli':type==='radio'?'yes':{yes:true}});await api.getAnswers(host);
  assert.equal(input.hasAttribute('aria-describedby'),false);
  await api.dispose(host);
  }
 }finally{dom.window.close();}
});
