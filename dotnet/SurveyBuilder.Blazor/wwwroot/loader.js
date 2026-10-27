import {createSurveyInterop} from './interop.js';
let loading, api;
async function load(){
  if(api)return api;
  if(!loading)loading=new Promise((resolve,reject)=>{
    const styles=['bootstrap.min.css','bootstrap-icons.min.css','formio.full.min.css'].map(file=>{const link=document.createElement('link');link.rel='stylesheet';link.href=new URL('./'+file,import.meta.url).href;document.head.append(link);return link;});
    if(globalThis.Formio){resolve();return;}
    const script=document.createElement('script');script.src=new URL('./formio.full.min.js',import.meta.url).href;
    script.onload=resolve;script.onerror=()=>{script.remove();styles.forEach(link=>link.remove());loading=null;reject(new Error('Anket bileşeni yüklenemedi.'));};document.head.append(script);
  });
  await loading;return api??=createSurveyInterop(globalThis.Formio);
}
const hosts=new Map();
export async function mount(host,schema){
  if(hosts.has(host))throw new Error('Anket zaten yükleniyor.');
  const record={disposed:false,pending:null};hosts.set(host,record);
  record.pending=(async()=>{
    const interop=await load();
    if(record.disposed)return false;
    const mounted=await interop.mountRenderer(host,schema);
    if(record.disposed)await interop.dispose(host);
    return mounted&&!record.disposed;
  })();
  try{return await record.pending;}catch(error){if(hosts.get(host)===record)hosts.delete(host);throw error;}
}
export async function answers(host){return (await load()).getAnswers(host);}
export async function dispose(host){
  const record=hosts.get(host);if(!record)return;
  record.disposed=true;
  try{await record.pending;}catch{}finally{
    if(api)await api.dispose(host);
    if(hosts.get(host)===record)hosts.delete(host);
  }
}
