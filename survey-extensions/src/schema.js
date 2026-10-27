const forbiddenKeys = new Set(['__proto__', 'prototype', 'constructor']);

function requireKey(value) {
  if (typeof value !== 'string' || !/^[a-zA-Z][a-zA-Z0-9_]*$/.test(value) || forbiddenKeys.has(value)) {
    throw new TypeError('Keys must be safe, stable identifiers starting with a letter.');
  }
}

/**
 * Builds a standard Form.io container; no custom renderer registration is required.
 * Answers use { selection: string | Record<string, boolean>, comment: string }.
 * Version 0.1 deliberately supports one shared, always-visible comment field.
 */
export function createChoiceWithComment({
  key, label, choices, multiple = false, required = false,
  commentRequired = false, commentLabel = 'Açıklamanız', maxLength = 2000,
}) {
  requireKey(key);
  if (typeof label !== 'string' || !label.trim()) throw new TypeError('A question label is required.');
  if (!Array.isArray(choices) || choices.length < 2) throw new TypeError('At least two choices are required.');
  if (!Number.isSafeInteger(maxLength) || maxLength < 1 || maxLength > 10000) {
    throw new RangeError('Comment maxLength must be between 1 and 10000.');
  }
  const seen = new Set();
  const values = choices.map(choice => {
    requireKey(choice.value);
    if (seen.has(choice.value)) throw new TypeError('Choice values must be unique.');
    if (typeof choice.label !== 'string' || !choice.label.trim()) throw new TypeError('Choice labels are required.');
    seen.add(choice.value);
    return { label: choice.label, value: choice.value };
  });
  return {
    type: 'container', key, label, input: true, tree: true, hideLabel: false,
    components: [
      {
        type: multiple ? 'selectboxes' : 'radio', key: 'selection', label,
        input: true, values, validate: { required },
      },
      {
        type: 'textarea', key: 'comment', label: commentLabel, input: true,
        rows: 3, editor: '', validate: { required: commentRequired, maxLength },
      },
    ],
  };
}

/** Returns fresh options so one builder cannot mutate another builder's palette. */
export function createSurveyBuilderOptions() {
  const choice = createChoiceWithComment({
    key: 'choiceWithComment', label: 'Seçim ve açıklama',
    choices: [{ label: 'Evet', value: 'yes' }, { label: 'Hayır', value: 'no' }],
  });
  const hiddenTabs = ['display','data','validation','api','conditional','logic','layout'].map(key => ({ key, ignore: true }));
  return {
    language: 'tr',
    noDefaultSubmitButton: true,
    i18n: { tr: {
      Submit: 'Gönder', Cancel: 'İptal', Save: 'Kaydet', Remove: 'Sil',
      'Drag and Drop a form component': 'Bir soru sürükleyip bırakın',
      required: '{{field}} zorunludur.',
      'Text Field':'Kısa metin','Text Area':'Uzun metin',Radio:'Tek seçim','Select Boxes':'Çoklu seçim',
      Container:'Soru grubu',component:'sorusu',showPreview:'Önizlemeyi göster',hidePreview:'Önizlemeyi gizle',searchFields:'Soru ara',Search:'Ara',Label:'Etiket',Value:'Değer',Preview:'Önizleme',Help:'Yardım',Close:'Kapat',Edit:'Düzenle',
      'Add Another':'Yeni seçenek','Add Another Row':'Yeni seçenek','Remove Row':'Seçeneği sil',
      'Edit {{component}} Component':'{{component}} sorusunu düzenle',
      'Are you sure you want to remove this component?':'Bu soruyu silmek istiyor musunuz?',
      'Yes':'Evet','No':'Hayır','Copy':'Kopyala','Paste':'Yapıştır',
      'Move':'Taşı','Remove Component':'Soruyu sil','Edit Component':'Soruyu düzenle',
      'Click to set Value':'Değer seçin','No choices to choose from':'Seçenek bulunamadı',
      minLength:'{{field}} en az {{length}} karakter olmalıdır.',
      maxLength:'{{field}} en fazla {{length}} karakter olmalıdır.',
      pattern:'{{field}} biçimini kontrol edin.',
      invalid:'{{field}} geçerli değil.',
      min:'{{field}} en az {{min}} olmalıdır.',max:'{{field}} en fazla {{max}} olmalıdır.',
      invalid_number:'{{field}} geçerli bir sayı olmalıdır.',
      'Drop components here':'Soruları buraya bırakın',
    } },
    builder: {
      basic: false, advanced: false, data: false, layout: false, premium: false, resource: false,
      survey: {
        title: 'Anket soruları', weight: 0, default: true,
        components: {
          textfield: true, textarea: true, radio: true, selectboxes: true,
          choiceWithOptionComments: {
            title: 'Şık başına açıklama', key: 'choiceWithOptionComments', icon: 'comments',
            schema: createChoiceWithOptionComments({key:'optionComments',label:'Seçim ve şık açıklamaları',choices:[{label:'Evet',value:'yes'},{label:'Hayır',value:'no',commentRequired:true}]}),
          },
          choiceWithComment: {
            title: 'Seçim ve açıklama', key: 'choiceWithComment', icon: 'comment', schema: choice,
          },
        },
      },
    },
    editForm: Object.fromEntries(['textfield', 'textarea', 'radio', 'selectboxes', 'container']
      .map(type => [type, [...structuredClone(hiddenTabs), {key:'survey',label:'Soru ayarları',weight:0,components:surveyEditFields(type)}]])),
  };
}

/** Choice-local comments use native Form.io equality rules; only selected options request text. */
export function createChoiceWithOptionComments({key,label,choices,multiple=false,required=false,maxLength=2000}) {
  const question=createChoiceWithComment({key,label,choices,multiple,required,maxLength});
  question.components=question.components.slice(0,1);
  for(const choice of choices) question.components.push({
    type:'textarea',key:choice.value+'Comment',label:choice.label+' — açıklama',input:true,
    rows:3,editor:'',validate:{required:choice.commentRequired===true,maxLength},
    conditional:{show:true,when:key+'.selection',eq:choice.value},
  });
  return question;
}

/** Fresh copies prevent changes to a draft from mutating the built-in template catalog. */
export function getSurveyTemplates(){
  return [
    {id:'feedback',title:'Hizmet geri bildirimi',schema:{display:'form',components:[createChoiceWithOptionComments({
      key:'service',label:'Hizmetten memnun musunuz?',required:true,
      choices:[{label:'Evet',value:'yes'},{label:'Hayır',value:'no',commentRequired:true}],
    })]}},
    {id:'event',title:'Etkinlik değerlendirmesi',schema:{display:'form',components:[createChoiceWithComment({
      key:'event',label:'Etkinliği nasıl buldunuz?',required:true,
      choices:[{label:'İyi',value:'good'},{label:'Geliştirilmeli',value:'improve'}],
    })]}},
  ];
}

/** Narrow Turkish property editor: only properties accepted by the central contract are exposed. */
function surveyEditFields(type){
 const text=(key,label)=>({type:'textfield',key,label,input:true});
 const fields=[{...text('label','Soru metni'),autofocus:true,validate:{required:true,maxLength:200}},
  {...text('key','Cevap anahtarı'),description:'Harf ile başlayan sabit anahtar. Kaynak anahtarı değişirse bağlı koşulları da güncelleyin.',validate:{required:true,pattern:'^[A-Za-z][A-Za-z0-9_]*$'}}];
 if(type==='container')return fields;
 fields.push({type:'checkbox',key:'validate.required',label:'Cevap zorunlu',input:true});
 if(['textfield','textarea'].includes(type))fields.push(
  {type:'number',key:'validate.minLength',label:'En az karakter',input:true,validate:{min:0,max:10000}},
  {type:'number',key:'validate.maxLength',label:'En fazla karakter',input:true,validate:{min:0,max:10000}});
 if(['radio','selectboxes'].includes(type))fields.push({type:'datagrid',key:'values',label:'Seçenekler',input:true,addAnother:'Yeni seçenek',components:[
  {...text('label','Seçenek metni'),validate:{required:true}},
  {...text('value','Sabit değer'),validate:{required:true,pattern:'^[A-Za-z][A-Za-z0-9_]*$'}},
 ]});
 fields.push({...text('conditional.when','Koşul kaynağı (isteğe bağlı)'),description:'Daha önceki koşulsuz seçim sorusunun tam anahtarı; örnek: service.selection. Boşsa soru her zaman görünür.'},
  {...text('conditional.eq','Gösterecek seçenek değeri'),description:'Kaynak sorunun sabit seçenek değeri; örnek: no.'},
  {type:'hidden',key:'conditional.show',input:true,calculateValue:({data})=>data.conditional?.when?true:null});
 return fields;
}
