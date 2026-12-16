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
assert all(tab in req('/') for tab in (b'Classification',b'Workers',b'Vacancies',b'Statistics'))
assert b'id="token"' not in req('/')
assert b'/api' in req('/app.js')
assert obj('/api/workers')==[]
assert obj('/api/queues/lengths')=={'general':123456,'vacancy':42}
assert obj('/api/statistics')=={'general':123456,'vacancy':42,'uniqueHostnames':321}
assert all(x in req('/') for x in (b'general-queue-length',b'vacancy-queue-length',b'unique-hostnames',b'statistics-refresh'))
error('/api/workers/start',403,method='POST',data={'crawler':'General'},headers={'Origin':'https://other.example'})
page=obj('/api/vacancies?limit=51')
assert len(page)==51 and page[0]['title']=='Software Architect 1'
assert page[49]['id']=='050' and page[49]['location']=='Warsaw'
next_page=obj('/api/vacancies?limit=51&after=050')
assert [v['id'] for v in next_page]==['051','052','053']
assert obj('/api/vacancies?after=053')==[]
assert obj('/api/workers/start','POST',{'crawler':'Vacancy','trace':True})['trace']
assert obj('/api/workers/test/stop','POST')['status']=='Stopping'
assert obj('/api/urls','POST',{'url':'https://example.com','crawler':'General'})['status']=='Queued'
assert obj('/api/trace')[0]['active']==False
assert b'example.com' in req('/api/trace/download?id=worker%2Ffile.jsonl')
assert obj('/api/trace?id=worker%2Ffile.jsonl','DELETE')['deleted']
assert obj('/api/training')==[] and req('/api/training/download?id=batch.json')==b'[]'
assert obj('/api/training/upload','POST',[{'confirmedClassification':'Architect'}])['count']==1
assert obj('/api/training?id=batch.json','DELETE')['deleted']
assert obj('/api/model/train','POST')['version']=='mock'
error('/api/model',404)
error('/api/drive/output',409) # no real credentials in CI
print('Client static UI, token-free management, vacancy pagination and Discovery proxy tests passed')
