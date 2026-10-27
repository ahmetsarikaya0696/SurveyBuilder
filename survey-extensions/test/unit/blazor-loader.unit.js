import test from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync,writeFileSync,mkdtempSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {pathToFileURL} from 'node:url';
import {JSDOM} from 'jsdom';

test('Blazor loader cancels a disposed host while runtime script is loading and permits reuse',async()=>{
  const directory=mkdtempSync(join(tmpdir(),'survey-loader-'));
  const dom=new JSDOM('<div id="host"></div>');
  const previousDocument=globalThis.document,previousFormio=globalThis.Formio;
  try{
    globalThis.document=dom.window.document;delete globalThis.Formio;
    const source=readFileSync(new URL('../../../dotnet/SurveyBuilder.Blazor/wwwroot/loader.js',import.meta.url),'utf8')
      .replace("'./interop.js'",JSON.stringify(new URL('../../src/interop.js',import.meta.url).href));
    const file=join(directory,'loader.mjs');writeFileSync(file,source);
    const loader=await import(pathToFileURL(file).href);
    const host=document.getElementById('host');
    const pending=loader.mount(host,{display:'form',components:[]});
    const disposal=loader.dispose(host);
    let creations=0,destroyed=0;
    globalThis.Formio={createForm:async()=>{creations++;return {destroy:async()=>{destroyed++;},submission:{data:{}}};}};
    document.querySelector('script').dispatchEvent(new dom.window.Event('load'));
    assert.equal(await pending,false);await disposal;assert.equal(creations,0);
    assert.equal(await loader.mount(host,{display:'form',components:[]}),true);
    await loader.dispose(host);assert.equal(creations,1);assert.equal(destroyed,1);
    assert.equal(document.querySelectorAll('link').length,3);
  }finally{
    globalThis.document=previousDocument;
    if(previousFormio===undefined)delete globalThis.Formio;else globalThis.Formio=previousFormio;
    dom.window.close();rmSync(directory,{recursive:true,force:true});
  }
});
