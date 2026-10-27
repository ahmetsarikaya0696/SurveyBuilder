/** Real-browser MVC -> Blazor -> central report flow, using the development-only sample. */
import assert from 'node:assert/strict';
import {spawn} from 'node:child_process';
import {mkdir} from 'node:fs/promises';
import {fileURLToPath, pathToFileURL} from 'node:url';
const {chromium}=await import(process.env.PLAYWRIGHT_MODULE ? pathToFileURL(process.env.PLAYWRIGHT_MODULE).href : 'playwright');
const root=fileURLToPath(new URL('../',import.meta.url));
const server=spawn(process.env.DOTNET_BINARY??'dotnet',['dotnet/samples/Survey.SampleHost/bin/Debug/net8.0/Survey.SampleHost.dll'],{cwd:root,env:{...process.env,ASPNETCORE_ENVIRONMENT:'Development',WASM_SAMPLE_ROOT:fileURLToPath(new URL('../artifacts/wasm/wwwroot/',import.meta.url))},stdio:['ignore','pipe','pipe']});
let logs='';for(const stream of [server.stdout,server.stderr])stream.on('data',data=>{logs=(logs+data).slice(-10000);});
let browser,page;
try{
  const deadline=Date.now()+30000;
  while(true){
    try{if((await fetch('http://127.0.0.1:5091/sample/sign-in',{redirect:'manual'})).status===302)break;}catch{}
    if(server.exitCode!==null||Date.now()>deadline)throw new Error('Sample did not start: '+logs);
    await new Promise(resolve=>setTimeout(resolve,200));
  }
  browser=await chromium.launch({headless:true});
  const context=await browser.newContext();
  page=await context.newPage();page.setDefaultTimeout(20000);
  await page.goto('http://127.0.0.1:5091/sample/sign-in');
  await page.goto('http://127.0.0.1:5091/survey-builder/edit');
  // Keyboard-accessible alternative to dragging components.
  await page.locator('#add-question').focus();await page.keyboard.press('Enter');
  await page.getByText('Soru eklendi. Seçili soruyu düzenle düğmesiyle ayarlarını değiştirebilirsiniz.',{exact:true}).waitFor();
  await page.keyboard.press('Enter');
  await page.getByRole('textbox',{name:/^Soru metni/}).fill('Klavye ile eklenen soru');
  await page.getByRole('button',{name:'Kaydet',exact:true}).click();
  await page.getByRole('textbox',{name:/^Soru metni/}).waitFor({state:'hidden'});
  await page.setViewportSize({width:390,height:844});
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true,'Editor must fit a mobile viewport');
  await page.locator('#template').selectOption('feedback');
  await page.locator('#apply-template').click();
  await page.getByText('Şablon yüklendi; kaydederek yeni anket oluşturabilirsiniz.',{exact:true}).waitFor();
  await page.locator('#title').fill('Tarayıcı anketi');
  await page.locator('#publish').click();
  await page.getByText('İşlem tamamlandı.',{exact:true}).waitFor();
  const surveyId=new URL(page.url()).pathname.split('/').at(-1);
  assert.match(surveyId,/^[0-9a-f-]{36}$/);
  const published=await (await page.request.get(`http://127.0.0.1:5091/sample/api/surveys/${surveyId}`)).json();
  await page.reload();assert.equal(await page.locator('#save').isDisabled(),true);
  await page.goto(`http://127.0.0.1:5091/respond/${surveyId}`);
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true,'Form must fit a mobile viewport');
  await page.getByRole('radio',{name:'Hayır',exact:true}).check();
  await page.getByRole('button',{name:'Gönder',exact:true}).click();
  await page.getByText('Zorunlu alanları ve cevaplarınızı kontrol edin.',{exact:true}).waitFor();
  await page.getByLabel('Hayır — açıklama',{exact:false}).fill('Daha hızlı hizmet bekliyorum.');
  await page.getByRole('button',{name:'Gönder',exact:true}).click();
  await page.getByText('Cevabınız kaydedildi.',{exact:true}).waitFor();
  assert.equal(await page.getByRole('button',{name:'Gönder',exact:true}).isDisabled(),true);
  // Reload and submit the same answers: one receipt and one stored response.
  await page.reload();
  await page.getByRole('radio',{name:'Hayır',exact:true}).check();
  await page.getByLabel('Hayır — açıklama',{exact:false}).fill('Daha hızlı hizmet bekliyorum.');
  await page.getByRole('button',{name:'Gönder',exact:true}).click();
  await page.getByText('Cevabınız kaydedildi.',{exact:true}).waitFor();
  await page.goto(`http://127.0.0.1:5091/survey-builder/report/${surveyId}/${published.id}`);
  await page.getByText('Toplam cevap: 1',{exact:true}).waitFor();
  const other=await browser.newContext();const y=await other.newPage();
  await y.goto('http://127.0.0.1:5092/sample/sign-in');
  assert.equal((await y.request.get(`http://127.0.0.1:5092/sample/api/surveys/${surveyId}`)).status(),404);
  await y.goto('http://127.0.0.1:5092/survey-builder');assert.equal(await y.getByText('Tarayıcı anketi',{exact:true}).count(),0);
  await other.close();
  // Run the separately packed/published WebAssembly consumer against the host's cookie BFF.
  const browserBearerRequests=[];
  page.on('request',request=>{if(request.headers().authorization || new URL(request.url()).port==='5090')browserBearerRequests.push(request.url());});
  await page.goto(`http://127.0.0.1:5091/wasm/#${surveyId}`);
  await page.getByRole('radio',{name:'Hayır',exact:true}).check();
  await page.getByLabel('Hayır — açıklama',{exact:false}).fill('Daha hızlı hizmet bekliyorum.');
  await page.getByRole('button',{name:'Gönder',exact:true}).click();
  await page.getByText('Cevabınız kaydedildi.',{exact:true}).waitFor();
  assert.deepEqual(browserBearerRequests,[],'WASM must never send a central bearer token or call the central API');
  // Publish a new version, retaining the old report and response.
  await page.goto(`http://127.0.0.1:5091/survey-builder/edit/${surveyId}`);
  await page.locator('#revision').click();await page.getByText('İşlem tamamlandı.',{exact:true}).waitFor();
  await page.locator('#publish').click();await page.getByText('İşlem tamamlandı.',{exact:true}).waitFor();
  const next=await (await page.request.get(`http://127.0.0.1:5091/sample/api/surveys/${surveyId}`)).json();
  assert.notEqual(next.id,published.id);
  await page.goto(`http://127.0.0.1:5091/survey-builder/report/${surveyId}/${published.id}`);
  await page.getByText('Toplam cevap: 1',{exact:true}).waitFor();
  console.log('PASS browser: MVC template/publish, Blazor validation/correction, reload/idempotency, report, X/Y and version history');
}catch(error){
  await mkdir(new URL('../artifacts/browser/',import.meta.url),{recursive:true});
  if(page)await page.screenshot({path:fileURLToPath(new URL('../artifacts/browser/failure.png',import.meta.url)),fullPage:true}).catch(()=>{});
  console.error(logs);throw error;
}finally{
  if(browser)await browser.close();
  server.kill('SIGTERM');
  const timer=setTimeout(()=>server.kill('SIGKILL'),10000);timer.unref();
}
