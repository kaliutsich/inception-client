'use strict';
const $=id=>document.getElementById(id);
let tab='workers',busy=false;
const vacancyPageSize=50;
let vacancyCursors=[''],vacancyNext=null;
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
async function download(path,id,name){const blob=await (await request(query(path,id))).blob();const url=URL.createObjectURL(blob);const a=document.createElement('a');a.href=url;a.download=name;document.body.append(a);a.click();a.remove();setTimeout(()=>URL.revokeObjectURL(url),2000);}
async function queueLengths(){
  try{const counts=await json('/queues/lengths');$('general-queue-length').textContent=counts.general.toLocaleString();$('vacancy-queue-length').textContent=counts.vacancy.toLocaleString();}
  catch(e){$('general-queue-length').textContent='Unavailable';$('vacancy-queue-length').textContent='Unavailable';throw e;}
}
async function workers(){const [rows]=await Promise.all([json('/workers'),queueLengths().catch(()=>{})]);const body=clear('worker-rows',rows,7);for(const w of rows){const row=body.insertRow();cell(row,w.id,'id');cell(row,w.crawler);cell(row,w.trace?'Yes':'No');cell(row,w.status);cell(row,w.processed);cell(row,w.errors);const td=cell(row,'','actions');action(td,'Stop',async()=>{await json('/workers/'+encodeURIComponent(w.id)+'/stop',{method:'POST'});await workers();return 'Stop requested.';},w.status!=='Running');}}
async function trace(){const rows=await json('/trace');const body=clear('trace-rows',rows,5);for(const f of rows){const row=body.insertRow();cell(row,f.id,'id');cell(row,size(f.bytes));cell(row,date(f.modifiedUtc));cell(row,f.active?'Active':'Closed');const td=cell(row,'','actions');action(td,'Download',()=>download('/trace/download',f.id,f.name));action(td,'Move to Drive',async()=>{if(!confirm('Move '+f.id+' to Google Drive?'))return 'Cancelled.';await json('/trace/move',{method:'POST',body:{id:f.id}});await trace();return 'Moved to inception/input.';},f.active);action(td,'Delete',async()=>{if(!confirm('Delete '+f.id+' permanently?'))return 'Cancelled.';await json(query('/trace',f.id),{method:'DELETE'});await trace();return 'Deleted.';},f.active);}}
async function training(){const rows=await json('/training');const body=clear('training-rows',rows,4);for(const f of rows){const row=body.insertRow();cell(row,f.name,'id');cell(row,size(f.bytes));cell(row,date(f.modifiedUtc));const td=cell(row,'','actions');action(td,'Download',()=>download('/training/download',f.id,f.name));action(td,'Delete',async()=>{if(!confirm('Delete training batch '+f.name+' and recalculate hostname confirmations?'))return 'Cancelled.';await json(query('/training',f.id),{method:'DELETE'});await training();return 'Deleted. Retrain to update model.';});}}
async function drive(){const rows=await json('/drive/output');$('drive-status').textContent='';const body=clear('drive-rows',rows,3);for(const f of rows){const row=body.insertRow();cell(row,f.name);cell(row,size(f.bytes));const td=cell(row,'','actions');action(td,'Move to training',async()=>{if(!confirm('Import '+f.name+' and move its Drive source to trash?'))return 'Cancelled.';const result=await json('/drive/import',{method:'POST',body:{id:f.id}});await training();await drive();return 'Imported '+result.count+' records.';});}}
async function model(){try{const m=await json('/model');$('model-info').textContent=`${m.version} · ${m.features} features · ${m.trainingCount} training / ${m.validationCount} validation · accuracy ${Number(m.validationAccuracy).toFixed(3)}`;}catch(e){if(e.message==='HTTP 404')$('model-info').textContent='No active model.';else $('model-info').textContent=e.message;}}
// Crawled URLs and descriptions are untrusted; never inject them as HTML.
function externalLink(parent,url,label){
  if(!url)return false;
  try{const parsed=new URL(url);if(!['http:','https:'].includes(parsed.protocol))return false;
    const a=document.createElement('a');a.href=parsed.href;a.textContent=label;a.target='_blank';a.rel='noopener noreferrer';parent.append(a);return true;
  }catch{return false;}
}
async function vacancies(cursors=vacancyCursors){
  const after=cursors[cursors.length-1];
  const rows=await json('/vacancies?limit='+(vacancyPageSize+1)+'&after='+encodeURIComponent(after));
  const visible=rows.slice(0,vacancyPageSize);const body=clear('vacancy-rows',visible,4);
  if(!visible.length)body.rows[0].cells[0].textContent='No suitable vacancies saved yet.';
  for(const v of visible){
    const row=body.insertRow(),title=cell(row,'');
    if(!externalLink(title,v.url,v.title||v.url||'Untitled vacancy'))title.textContent=v.title||'Untitled vacancy';
    if(v.description){const details=document.createElement('details'),summary=document.createElement('summary'),description=document.createElement('p');summary.textContent='Description';description.textContent=v.description;description.className='vacancy-description';details.append(summary,description);title.append(details);}
    cell(row,v.company);cell(row,v.location);
    const apply=cell(row,'');if(!externalLink(apply,v.applyUrl,'Apply'))externalLink(apply,v.url,'Original vacancy');
    if(v.contactEmail){const email=document.createElement('div');email.className='muted';email.textContent=v.contactEmail;apply.append(email);}
  }
  vacancyCursors=cursors;vacancyNext=rows.length>vacancyPageSize?visible[visible.length-1].id:null;
  $('vacancy-page').textContent=`Page ${cursors.length} · ${visible.length} vacancies`;
  $('vacancy-prev').disabled=cursors.length<=1;$('vacancy-next').disabled=!vacancyNext;
}
async function refresh(){if(tab==='workers')await workers();else if(tab==='vacancies')await vacancies();else{await Promise.all([trace(),training(),model(),drive().catch(e=>{$('drive-status').textContent=e.message;clear('drive-rows',[],3);})]);}return 'Ready.';}
function setTab(name){if(busy)return;tab=name;for(const x of ['workers','classification','vacancies']){$(x).hidden=x!==name;$(x+'-tab').setAttribute('aria-selected',String(x===name));}run(refresh);}
$('workers-tab').onclick=()=>setTab('workers');$('classification-tab').onclick=()=>setTab('classification');$('vacancies-tab').onclick=()=>setTab('vacancies');$('connect').onclick=()=>run(refresh);
$('vacancy-prev').onclick=()=>{if(vacancyCursors.length>1)run(()=>vacancies(vacancyCursors.slice(0,-1)));};
$('vacancy-next').onclick=()=>{if(vacancyNext)run(()=>vacancies([...vacancyCursors,vacancyNext]));};
$('start-worker').onsubmit=e=>{e.preventDefault();run(async()=>{await json('/workers/start',{method:'POST',body:{crawler:$('worker-kind').value,trace:$('worker-trace').checked}});await workers();return 'Worker started.';});};
$('seed').onsubmit=e=>{e.preventDefault();run(async()=>{const r=await json('/urls',{method:'POST',body:{url:$('seed-url').value,crawler:$('seed-kind').value,refresh:$('seed-refresh').checked}});await queueLengths().catch(()=>{});return r.status||'Seed added.';});};
$('upload').onsubmit=e=>{e.preventDefault();run(async()=>{const file=$('training-file').files[0];if(!file)throw Error('Choose a file.');if(file.size>128*1024*1024)throw Error('File exceeds 128 MiB.');const r=await json('/training/upload',{method:'POST',body:file,raw:true});$('upload').reset();await training();return 'Imported '+r.count+' records.';});};
$('drive-refresh').onclick=()=>run(drive);$('train').onclick=()=>run(async()=>{if(!confirm('Train and replace the active model?'))return 'Cancelled.';await json('/model/train',{method:'POST'});await model();return 'Model trained and activated.';});
// Refresh worker state only; no automatic mutations or Drive operations.
setInterval(()=>{if(tab==='workers'&&!busy&&!document.hidden)run(workers);},10000);

run(refresh);
