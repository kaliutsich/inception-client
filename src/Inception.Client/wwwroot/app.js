'use strict';
const $=id=>document.getElementById(id);
let tab='workers',busy=false;
const transfers=new Map(), transferred=new Set();
let statsBusy=false;
const selectedTraining=new Set(); // insertion order is selection order
let mergeBusy=false,trainingLoadVersion=0;
const transferKey=(kind,id)=>kind+':'+id;
let vacancyPageSize=50;
let vacancyCursors=[''],vacancyNext=null,vacancyFilter='';
const vacancyStatuses=['to process','in progress','applied','rejected'];
const statusLabel=s=>s[0].toUpperCase()+s.slice(1);
function status(message,error=false){$('status').textContent=message;$('status').classList.toggle('error',error);}
async function request(path,{method='GET',body,raw=false}={}){
  const headers={};
  if(body!==undefined){headers['Content-Type']=raw?'application/octet-stream':'application/json';if(!raw)body=JSON.stringify(body);}
  const res=await fetch('/api'+path,{method,headers,body,cache:'no-store'});
  if(!res.ok){let detail='HTTP '+res.status;try{detail=(await res.json()).error||detail;}catch{}throw Error(detail);}
  return res;
}
async function json(path,options){return (await request(path,options)).json();}
const query=(path,id)=>path+'?id='+encodeURIComponent(id);
const size=n=> n==null?'—':n<1024?n+' B':n<1048576?(n/1024).toFixed(1)+' KiB':(n/1048576).toFixed(1)+' MiB';
const date=s=>s?new Date(s).toLocaleString():'—';
function cell(row,text,cls){const td=row.insertCell();td.textContent=text??'—';if(cls)td.className=cls;return td;}
function action(td,title,handler,disabled=false){const b=document.createElement('button');b.type='button';b.textContent=title;b.disabled=disabled;b.addEventListener('click',()=>run(handler));td.append(b);}
function clear(id,rows,cols){const tbody=$(id);tbody.replaceChildren();if(!rows.length){const td=cell(tbody.insertRow(),'No records');td.colSpan=cols;}return tbody;}
async function run(fn){if(busy)return;busy=true;status('Working…');try{const message=await fn();status(message||'Ready.');}catch(e){status(e.message,true);}finally{busy=false;}}
function nativeDownload(td,path,id,name){const b=document.createElement('button');b.type='button';b.textContent='Download';b.addEventListener('click',()=>{const a=document.createElement('a');a.href='/api'+query(path,id);a.download=name;document.body.append(a);a.click();a.remove();});td.append(b);}
async function download(path,id,name){const blob=await (await request(query(path,id))).blob();const url=URL.createObjectURL(blob);const a=document.createElement('a');a.href=url;a.download=name;document.body.append(a);a.click();a.remove();setTimeout(()=>URL.revokeObjectURL(url),2000);}
async function statistics(){
  if(statsBusy)return;statsBusy=true;const button=$('statistics-refresh');button.disabled=true;
  try{const counts=await json('/statistics');$('general-queue-length').textContent=counts.general.toLocaleString();$('vacancy-queue-length').textContent=counts.vacancy.toLocaleString();$('unique-hostnames').textContent=counts.uniqueHostnames.toLocaleString();$('statistics-time').textContent='Updated '+new Date().toLocaleString();}
  catch(e){$('statistics-time').textContent='Refresh failed: '+e.message;}
  finally{statsBusy=false;button.disabled=false;}
}
// Transfers bypass the global UI busy flag. Each file has an independent state,
// including if the user switches tabs or refreshes the list during its transfer.
function transferButton(td,kind,id,title,handler,disabled=false){
  const key=transferKey(kind,id),button=document.createElement('button');button.type='button';button.textContent=title;td.append(button);
  const row=td.parentElement;row.dataset.transferKey=key;
  function pending(){button.disabled=true;button.classList.add('loading');button.textContent='Moving…';button.setAttribute('aria-busy','true');for(const b of td.querySelectorAll('button'))b.disabled=true;}
  if(transfers.has(key))pending();else button.disabled=disabled;
  button.addEventListener('click',async()=>{
    if(transfers.has(key)||transferred.has(key)||disabled)return;
    transfers.set(key,true);pending();
    try{const message=await handler();transferred.add(key);for(const r of document.querySelectorAll('tr[data-transfer-key]'))if(r.dataset.transferKey===key)r.remove();status(message||'Moved.');}
    catch(e){status(e.message,true);}
    finally{transfers.delete(key);if(!transferred.has(key)){for(const r of document.querySelectorAll('tr[data-transfer-key]'))if(r.dataset.transferKey===key){for(const b of r.querySelectorAll('button'))b.disabled=false;const moving=r.querySelector('button.loading');if(moving){moving.classList.remove('loading');moving.removeAttribute('aria-busy');moving.textContent=title;}}}}
  });
}
async function workers(){const rows=await json('/workers');const body=clear('worker-rows',rows,7);for(const w of rows){const row=body.insertRow();cell(row,w.id,'id');cell(row,w.crawler);cell(row,w.trace?'Yes':'No');cell(row,w.status);cell(row,w.processed);cell(row,w.errors);const td=cell(row,'','actions');action(td,'Stop',async()=>{await json('/workers/'+encodeURIComponent(w.id)+'/stop',{method:'POST'});await workers();return 'Stop requested.';},w.status!=='Running');}}
async function trace(){const rows=(await json('/trace')).filter(f=>!transferred.has(transferKey('trace',f.id)));const body=clear('trace-rows',rows,5);for(const f of rows){const row=body.insertRow();cell(row,f.id,'id');cell(row,size(f.bytes));cell(row,date(f.modifiedUtc));cell(row,f.active?'Active':'Closed');const td=cell(row,'','actions');const moving=transfers.has(transferKey('trace',f.id));action(td,'Download',()=>download('/trace/download',f.id,f.name),moving);action(td,'Delete',async()=>{if(!confirm('Delete '+f.id+' permanently?'))return 'Cancelled.';await json(query('/trace',f.id),{method:'DELETE'});await trace();return 'Deleted.';},f.active||moving);transferButton(td,'trace',f.id,'Move to Drive',async()=>{await json('/trace/move',{method:'POST',body:{id:f.id}});return 'Moved to inception/input: '+f.name;},f.active);}}
function updateMergeSelection(){
  const ids=[...selectedTraining];
  $('merge-training').disabled=mergeBusy||ids.length<2;
  $('merge-selection').textContent=ids.length?`${ids.length} selected · Target: ${ids[0]}`:'Select at least two files. The first selected file is the target.';
  for(const checkbox of $('training-rows').querySelectorAll('input[type="checkbox"]')){
    const index=ids.indexOf(checkbox.value);
    checkbox.checked=index>=0;checkbox.disabled=mergeBusy;
    checkbox.closest('td').querySelector('.selection-order').textContent=index<0?'':index===0?'Target':String(index+1);
  }
}
async function training(){
  const version=++trainingLoadVersion,rows=await json('/training');
  if(version!==trainingLoadVersion)return;
  const available=new Set(rows.map(f=>f.id));
  for(const id of selectedTraining)if(!available.has(id))selectedTraining.delete(id);
  const body=clear('training-rows',rows,5);
  for(const f of rows){
    const row=body.insertRow(),select=cell(row,'','training-select');
    const label=document.createElement('label'),checkbox=document.createElement('input'),order=document.createElement('span');
    checkbox.type='checkbox';checkbox.value=f.id;checkbox.setAttribute('aria-label','Select '+f.name);order.className='selection-order muted';
    checkbox.addEventListener('change',()=>{if(checkbox.checked)selectedTraining.add(f.id);else selectedTraining.delete(f.id);updateMergeSelection();});
    label.append(checkbox,order);select.append(label);
    cell(row,f.name,'id');cell(row,size(f.bytes));cell(row,date(f.modifiedUtc));const td=cell(row,'','actions');
    nativeDownload(td,'/training/download',f.id,f.name);
    action(td,'Delete',async()=>{if(!confirm('Delete training batch '+f.name+' and recalculate hostname confirmations?'))return 'Cancelled.';await json(query('/training',f.id),{method:'DELETE'});await training();return 'Deleted. Retrain to update model.';});
  }
  updateMergeSelection();
}
let trainingRefresh=Promise.resolve();
function refreshTrainingAfterMove(){trainingRefresh=trainingRefresh.catch(()=>{}).then(training);return trainingRefresh;}
async function drive(){const rows=(await json('/drive/output')).filter(f=>!transferred.has(transferKey('drive',f.id)));$('drive-status').textContent='';const body=clear('drive-rows',rows,3);for(const f of rows){const row=body.insertRow();cell(row,f.name);cell(row,size(f.bytes));const td=cell(row,'','actions');transferButton(td,'drive',f.id,'Move to training',async()=>{const result=await json('/drive/import',{method:'POST',body:{id:f.id}});refreshTrainingAfterMove().catch(e=>status('Imported; training refresh failed: '+e.message,true));return 'Imported '+result.count+' records, skipped '+result.skipped+': '+f.name;});}}
async function model(){try{const m=await json('/model');$('model-info').textContent=`${m.version} · ${m.features} features · ${m.trainingCount} training / ${m.validationCount} validation · accuracy ${m.validationCount?Number(m.validationAccuracy).toFixed(3):"not measured"} · classes ${(m.labels||[]).join(", ")}`;}catch(e){if(e.message==='HTTP 404')$('model-info').textContent='No active model.';else $('model-info').textContent=e.message;}}
// Crawled URLs and descriptions are untrusted; never inject them as HTML.
function externalLink(parent,url,label){
  if(!url)return false;
  try{const parsed=new URL(url);if(!['http:','https:'].includes(parsed.protocol))return false;
    const a=document.createElement('a');a.href=parsed.href;a.textContent=label;a.target='_blank';a.rel='noopener noreferrer';parent.append(a);return true;
  }catch{return false;}
}
async function vacancies(cursors=vacancyCursors){
  const after=cursors[cursors.length-1];
  const rows=await json('/vacancies?limit='+(vacancyPageSize+1)+'&after='+encodeURIComponent(after)+'&status='+encodeURIComponent(vacancyFilter));
  const visible=rows.slice(0,vacancyPageSize);
  if(!visible.length&&cursors.length>1)return vacancies(cursors.slice(0,-1));
  const body=clear('vacancy-rows',visible,5);
  if(!visible.length)body.rows[0].cells[0].textContent='No vacancies for this status.';
  for(const v of visible){
    const row=body.insertRow(),title=cell(row,'');
    if(!externalLink(title,v.url,v.title||v.url||'Untitled vacancy'))title.textContent=v.title||'Untitled vacancy';
    cell(row,v.company||'—');cell(row,v.location||'—');
    const state=cell(row,''),select=document.createElement('select');
    select.setAttribute('aria-label','Status for '+(v.title||v.id));
    for(const value of vacancyStatuses){const option=document.createElement('option');option.value=value;option.textContent=statusLabel(value);select.append(option);}
    let previous=v.status||'to process';select.value=previous;state.append(select);
    select.addEventListener('change',()=>{
      if(busy){select.value=previous;return;}
      const next=select.value;select.disabled=true;
      run(async()=>{try{await json('/vacancies/'+encodeURIComponent(v.id)+'/status',{method:'POST',body:{status:next,expectedStatus:previous}});previous=next;await vacancies();return 'Vacancy status updated.';}catch(e){select.value=previous;throw e;}finally{select.disabled=false;}});
    });
    const apply=cell(row,'');if(!externalLink(apply,v.applyUrl,'Apply'))externalLink(apply,v.url,'Original vacancy');
    if(v.contactEmail){const email=document.createElement('div');email.className='muted';email.textContent=v.contactEmail;apply.append(email);}
  }
  vacancyCursors=cursors;vacancyNext=rows.length>vacancyPageSize?visible[visible.length-1].id:null;
  $('vacancy-page').textContent=`Page ${cursors.length} · ${visible.length} vacancies`;
  $('vacancy-prev').disabled=cursors.length<=1;$('vacancy-next').disabled=!vacancyNext;
}
async function refresh(){if(tab==='workers')await workers();else if(tab==='vacancies')await vacancies();else if(tab==='statistics')await statistics();else if(tab==='training')await Promise.all([model(),training()]);else{await Promise.all([trace(),drive().catch(e=>{$('drive-status').textContent=e.message;clear('drive-rows',[],3);})]);}return 'Ready.';}
function setTab(name){if(busy)return;tab=name;for(const x of ['workers','classification','training','vacancies','statistics']){$(x).hidden=x!==name;$(x+'-tab').setAttribute('aria-selected',String(x===name));}if(name!=='statistics')run(refresh);}
$('workers-tab').onclick=()=>setTab('workers');$('classification-tab').onclick=()=>setTab('classification');$('training-tab').onclick=()=>setTab('training');$('vacancies-tab').onclick=()=>setTab('vacancies');$('statistics-tab').onclick=()=>setTab('statistics');$('statistics-refresh').onclick=statistics;$('connect').onclick=()=>run(refresh);
$('vacancy-filter').onchange=()=>{const control=$('vacancy-filter');if(busy){control.value=vacancyFilter;return;}const before=vacancyFilter;vacancyFilter=control.value;run(async()=>{try{await vacancies(['']);}catch(e){vacancyFilter=before;control.value=before;throw e;}});};
$('vacancy-page-size').onchange=()=>{const control=$('vacancy-page-size');if(busy){control.value=String(vacancyPageSize);return;}const before=vacancyPageSize;vacancyPageSize=Number(control.value);run(async()=>{try{await vacancies(['']);}catch(e){vacancyPageSize=before;control.value=String(before);throw e;}});};
$('vacancy-prev').onclick=()=>{if(vacancyCursors.length>1)run(()=>vacancies(vacancyCursors.slice(0,-1)));};
$('vacancy-next').onclick=()=>{if(vacancyNext)run(()=>vacancies([...vacancyCursors,vacancyNext]));};
$('start-worker').onsubmit=e=>{e.preventDefault();run(async()=>{await json('/workers/start',{method:'POST',body:{crawler:$('worker-kind').value,trace:$('worker-trace').checked}});await workers();return 'Worker started.';});};
$('seed').onsubmit=e=>{e.preventDefault();run(async()=>{const r=await json('/urls',{method:'POST',body:{url:$('seed-url').value,crawler:$('seed-kind').value,refresh:$('seed-refresh').checked}});return r.status||'Seed added.';});};
$('upload').onsubmit=e=>{e.preventDefault();run(async()=>{const file=$('training-file').files[0];if(!file)throw Error('Choose a file.');if(file.size>128*1024*1024)throw Error('File exceeds 128 MiB.');const r=await json('/training/upload',{method:'POST',body:file,raw:true});$('upload').reset();await training();return 'Imported '+r.count+' records, skipped '+r.skipped+'.';});};
$('merge-training').onclick=()=>run(async()=>{
  const ids=[...selectedTraining];if(ids.length<2)return 'Select at least two files.';
  const button=$('merge-training');mergeBusy=true;button.classList.add('loading');button.textContent='Merging…';updateMergeSelection();
  try{
    const result=await json('/training/merge',{method:'POST',body:{ids}});
    selectedTraining.clear();await training();
    return `Merged ${result.mergedFiles} files (${result.count} records) into ${result.targetId}. Active model unchanged.`;
  }finally{mergeBusy=false;button.classList.remove('loading');button.textContent='Merge selected';updateMergeSelection();}
});
$('drive-refresh').onclick=()=>run(drive);$('train').onclick=()=>run(async()=>{if(!confirm('Train and replace the active model?'))return 'Cancelled.';await json('/model/train',{method:'POST'});await model();return 'Model trained and activated.';});
// Refresh worker state only; no automatic mutations or Drive operations.
setInterval(()=>{if(tab==='workers'&&!busy&&!document.hidden)run(workers);},10000);

run(refresh);
