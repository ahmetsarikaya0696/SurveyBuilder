import test from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {JSDOM} from 'jsdom';
import {createChoiceWithOptionComments,getSurveyTemplates} from '../../src/schema.js';
import {toSurveyContract} from '../../src/contract.js';

test('native renderer matches conditional single and multiple choice comments',async()=>{
 const dom=new JSDOM('<div></div>',{url:'http://localhost/',runScripts:'outside-only',pretendToBeVisual:true});
 try{
  dom.window.eval(readFileSync(new URL('../../node_modules/@formio/js/dist/formio.full.min.js',import.meta.url),'utf8'));
  for(const multiple of [false,true]){
   const question=createChoiceWithOptionComments({key:'service',label:'Hizmet',multiple,choices:[{label:'Evet',value:'yes'},{label:'Hayır',value:'no',commentRequired:true}]});
   const form=await dom.window.Formio.createForm(dom.window.document.querySelector('div'),{display:'form',components:[question]});
   await form.setSubmission({data:{service:{selection:multiple?{yes:true,no:false}:'yes',yesComment:'İyi'}}});
   form.checkConditions(form.submission.data);
   assert.equal(form.getComponent('service.noComment').visible,false);
   await form.setSubmission({data:{service:{selection:multiple?{yes:false,no:true}:'no',noComment:'Gerekçe'}}});
   form.checkConditions(form.submission.data);
   assert.equal(form.getComponent('service.noComment').visible,true);
   assert.equal(form.getComponent('service.yesComment').visible,false);
   assert.deepEqual(toSurveyContract({display:'form',components:[question]}).components[0],question);
   form.destroy();
  }
 }finally{dom.window.close();}
});
test('template instances are independent',()=>{const a=getSurveyTemplates();a[0].schema.components[0].label='Changed';assert.notEqual(getSurveyTemplates()[0].schema.components[0].label,'Changed');});
