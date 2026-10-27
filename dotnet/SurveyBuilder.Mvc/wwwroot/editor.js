import {createSurveyInterop} from './interop.js';
import {getSurveyTemplates} from './schema.js';
import {toSurveyContract} from './contract.js';
const root=document.getElementById('survey-editor'), api=createSurveyInterop(window.Formio);
const builder=document.getElementById('builder'), preview=document.getElementById('preview-host');
const message=document.getElementById('message'), title=document.getElementById('title');
const buttons=Object.fromEntries(['save','publish','revision','close','preview'].map(id=>[id,document.getElementById(id)]));
const templates=getSurveyTemplates(), template=document.getElementById('template'), applyTemplate=document.getElementById('apply-template');
for(const item of templates){const option=document.createElement('option');option.value=item.id;option.textContent=item.title;template.append(option);}
const questionType=document.getElementById('question-type'),questionPicker=document.getElementById('question-picker'),addQuestion=document.getElementById('add-question'),editQuestion=document.getElementById('edit-question');
let state=JSON.parse(document.getElementById('initial').value), busy=false;
const latest=()=>state?.versions.at(-1);
function refresh(){
  const draft=!state||latest().status===0;
  buttons.save.disabled=buttons.publish.disabled=busy||!draft;
  buttons.revision.disabled=busy||!state||draft;
  buttons.close.disabled=busy||!state||latest().status!==1;
  buttons.preview.disabled=busy;
  template.disabled=applyTemplate.disabled=busy||!!state;
  title.disabled=!draft||busy;
  questionType.disabled=questionPicker.disabled=addQuestion.disabled=editQuestion.disabled=busy||!draft;
  builder.inert=!draft||busy;
}
async function post(action,body){
  const response=await fetch(root.dataset.base+action,{method:'POST',credentials:'same-origin',headers:{'Content-Type':'application/json','RequestVerificationToken':document.getElementById('csrf').value},body:JSON.stringify(body)});
  if(!response.ok) throw new Error(response.status===409?'Anket başka bir işlemle değişti. Taslağınızı koruyun ve güncel sürümü ayrı sekmede açın.':`İşlem başarısız (HTTP ${response.status}). Alanları ve yetkinizi kontrol edin.`);
  state=await response.json();
  // Save the created identity in the URL so reloading does not create a second survey.
  history.replaceState(null,'',root.dataset.base+'edit/'+state.id);
}
async function save(){await post('save',{id:state?.id??null,versionId:latest()?.id??'00000000-0000-0000-0000-000000000000',revision:state?.revision??'00000000-0000-0000-0000-000000000000',title:title.value,schema:toSurveyContract(await api.getSchema(builder))});}
async function perform(action){
  if(busy)return;busy=true;refresh();message.textContent='İşleniyor…';
  try{
    if(action==='save'||action==='publish') await save();
    if(['publish','close','revision'].includes(action)){
      await post(action,{id:state.id,versionId:latest().id,revision:state.revision});
      if(action==='revision'){await api.dispose(builder);await api.mountBuilder(builder,latest().schema);}
    }
    if(action==='preview'){const schema=toSurveyContract(await api.getSchema(builder));await api.dispose(preview);await api.mountRenderer(preview,schema);}
    message.textContent=action==='preview'?'Önizleme hazır.': 'İşlem tamamlandı.';
  }catch(error){message.textContent=error.message;}finally{busy=false;refresh();}
}
try{
  busy=true;refresh();
  await api.mountBuilder(builder,latest()?.schema??{display:'form',components:[]});
  await refreshQuestions();
  for(const [action,button] of Object.entries(buttons))button.addEventListener('click',()=>perform(action));
}catch(error){message.textContent=error.message;}finally{busy=false;refresh();}

applyTemplate.addEventListener('click',async()=>{
  if(busy||state)return;
  const selected=templates.find(item=>item.id===template.value);if(!selected)return;
  busy=true;refresh();
  try{await api.dispose(builder);await api.mountBuilder(builder,structuredClone(selected.schema));title.value=selected.title;await refreshQuestions();message.textContent='Şablon yüklendi; kaydederek yeni anket oluşturabilirsiniz.';}
  catch(error){message.textContent=error.message;}finally{busy=false;refresh();}
});

async function refreshQuestions(){
 const selected=questionPicker.value,schema=await api.getSchema(builder);questionPicker.replaceChildren();
 function visit(components,prefix=''){
  for(const question of components){
   const path=prefix+question.key,option=document.createElement('option');option.value=path;option.textContent=question.label+' ('+path+')';questionPicker.append(option);
   if(question.components)visit(question.components,path+'.');
  }
 }
 visit(schema.components);if([...questionPicker.options].some(option=>option.value===selected))questionPicker.value=selected;
}
questionPicker.addEventListener('focus',()=>refreshQuestions().catch(error=>{message.textContent=error.message;}));
addQuestion.addEventListener('click',async()=>{
 if(busy||(state&&latest().status!==0))return;busy=true;refresh();
 try{
  const schema=await api.getSchema(builder),keys=new Set(schema.components.map(question=>question.key));let index=1;while(keys.has('question'+index))index++;
  const type=questionType.value,key='question'+index;
  const question={type,key,label:questionType.selectedOptions[0].textContent,input:true,validate:{required:false}};
  if(['radio','selectboxes'].includes(type))question.values=[{label:'Evet',value:'yes'},{label:'Hayır',value:'no'}];
  if(type==='textarea'){question.rows=3;question.editor='';}
  schema.components.push(question);await api.dispose(builder);await api.mountBuilder(builder,schema);await refreshQuestions();questionPicker.value=key;
  message.textContent='Soru eklendi. Seçili soruyu düzenle düğmesiyle ayarlarını değiştirebilirsiniz.';
 }catch(error){message.textContent=error.message;}finally{busy=false;refresh();editQuestion.focus();}
});
editQuestion.addEventListener('click',async()=>{
 if(busy||(state&&latest().status!==0))return;
 try{await refreshQuestions();if(questionPicker.value)await api.editQuestion(builder,questionPicker.value);}
 catch(error){message.textContent=error.message;}
});
