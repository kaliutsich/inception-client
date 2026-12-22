import json, urllib.request, urllib.error, urllib.parse
BASE='http://127.0.0.1:18080'
def req(path,method='GET',data=None,headers=None):
    headers=dict(headers or {})
    if data is not None:headers['Content-Type']='application/json';data=json.dumps(data).encode()
    with urllib.request.urlopen(urllib.request.Request(BASE+path,data=data,headers=headers,method=method),timeout=30) as r:return r.read()
def obj(*args,**kwargs):return json.loads(req(*args,**kwargs))
def error(path,status,**kwargs):
    try:req(path,**kwargs)
    except urllib.error.HTTPError as ex:assert ex.code==status,(ex.code,ex.read())
    else:raise AssertionError('Expected HTTP '+str(status))
assert obj('/health')=={'service':'Inception.Client','status':'Healthy'}
html=req('/')
assert all(tab in html for tab in (b'Classification',b'Workers',b'Vacancies',b'Statistics',b'Training'))
classification=html.split(b'<section id="classification"',1)[1].split(b'</section>',1)[0]
training=html.split(b'<section id="training"',1)[1].split(b'</section>',1)[0]
assert b'model-info' not in classification and b'training-rows' not in classification
assert b'drive-rows' in classification and b'trace-rows' in classification
assert training.index(b'model-info')<training.index(b'training-rows') and b'merge-training' in training
assert b'id="token"' not in req('/')
assert b'/api' in req('/app.js')
assert obj('/api/workers')==[]
assert obj('/api/queues/lengths')=={'general':123456,'vacancy':42,'vacancyProbes':12}
assert obj('/api/statistics')=={'general':123456,'vacancy':42,'uniqueHostnames':321,'vacancyProbes':12}
assert all(x in req('/') for x in (b'general-queue-length',b'vacancy-queue-length',b'unique-hostnames',b'statistics-refresh'))
error('/api/workers/start',403,method='POST',data={'crawler':'General'},headers={'Origin':'https://other.example'})
page=obj('/api/vacancies?limit=51')
assert len(page)==51 and page[0]['title']=='Software Architect 1'
assert page[49]['id']=='050' and page[49]['location']=='Warsaw'
next_page=obj('/api/vacancies?limit=51&after=050')
assert [v['id'] for v in next_page]==['051','052','053']
assert obj('/api/vacancies?after=053')==[]
assert 'description' not in page[0] and page[0]['status']=='to process'
assert obj('/api/vacancies/050')['description']=='Architecture and .NET'
assert obj('/api/vacancies/050')['applyUrl']=='https://example.com/apply/50'
error('/api/vacancies/missing',404)
assert obj('/api/vacancies/050/status','POST',{'status':'applied','expectedStatus':'to process'})['status']=='applied'
error('/api/vacancies/050/status',409,method='POST',data={'status':'rejected','expectedStatus':'to process'})
assert [v['id'] for v in obj('/api/vacancies?status=applied&limit=1')]==['050']
assert obj('/api/vacancies?status=applied&after=050')==[]
assert '050' not in [v['id'] for v in obj('/api/vacancies?status=to%20process&limit=101')]
error('/api/vacancies/050/status',400,method='POST',data={'status':'invalid'})
vacancy_html=html.split(b'<section id="vacancies"',1)[1].split(b'</section>',1)[0]
assert b'Title / description' not in vacancy_html and all(x in vacancy_html for x in (b'vacancy-filter',b'vacancy-page-size',b'vacancy-prev',b'vacancy-next'))
assert obj('/api/workers/start','POST',{'crawler':'Vacancy','trace':True})['trace']
assert obj('/api/workers/test/stop','POST')['status']=='Stopping'
assert obj('/api/urls','POST',{'url':'https://example.com','crawler':'General'})['status']=='Queued'
assert obj('/api/trace')[0]['active']==False
assert b'example.com' in req('/api/trace/download?id=worker%2Ffile.jsonl')
assert obj('/api/trace?id=worker%2Ffile.jsonl','DELETE')['deleted']
assert obj('/api/training')==[] and req('/api/training/download?id=batch.json')==b'[]'
# Prove the proxy forwards a live stream rather than waiting for its entire
# upstream body. The mock withholds the final byte until the list request.
with urllib.request.urlopen(BASE+'/api/training/download?id=streamed.json',timeout=10) as response:
    assert response.status==200 and 'streamed.json' in response.headers['Content-Disposition']
    assert response.read(65536)==b'['+b' '*65535
    assert obj('/api/training')==[]
    assert response.read()==b']'

assert obj('/api/training/upload','POST',[{'confirmedClassification':'Architect'}])['count']==1
assert obj('/api/training?id=batch.json','DELETE')['deleted']
assert obj('/api/training/merge','POST',{'ids':['batch-2.json','batch-1.json']})=={'targetId':'batch-2.json','count':3,'mergedFiles':2}
assert obj('/api/model/train','POST')['version']=='mock'
error('/api/model',404)
error('/api/drive/output',409) # no real credentials in CI
print('Client static UI, token-free management, vacancy pagination and Discovery proxy tests passed')

# Extension endpoint: reject arbitrary origins and malformed captures, while a
# real extension-origin request reaches the Drive integration (no credentials in CI).
from uuid import uuid4
path='/api/extension/upload?batchId='+str(uuid4())
headers={'Content-Type':'application/x-ndjson','X-Inception-Extension':'1','Origin':'chrome-extension://'+'a'*32}
valid=json.dumps({'url':'https://example.com/job/1','classification':'Unclassified','confirmedClassification':None,'text':'Visible .NET job description'}).encode()+b'\n'
def extension_error(status,body=valid,extra=None,url=path):
    try:
        urllib.request.urlopen(urllib.request.Request(BASE+url,data=body,headers=dict(headers,**(extra or {})),method='POST'),timeout=30)
    except urllib.error.HTTPError as ex:assert ex.code==status,(ex.code,ex.read())
    else:raise AssertionError('Expected HTTP '+str(status))
extension_error(403,extra={'Origin':'https://untrusted.example'})
extension_error(403,extra={'X-Inception-Extension':''})
extension_error(400,body=b'not JSON\n')
extension_error(400,body=valid.replace(b'Visible .NET job description',b' '))
extension_error(400,url='/api/extension/upload?batchId=invalid')
extension_error(409) # valid payload reaches native Google Drive service
linked=dict(json.loads(valid),applyUrl='https://example.com/apply/1?source=LinkedIn')
extension_error(409,body=json.dumps(linked).encode()+b'\n')
extension_error(400,body=json.dumps(dict(linked,applyUrl='javascript:alert(1)')).encode()+b'\n')
print('Extension upload endpoint validation passed')
