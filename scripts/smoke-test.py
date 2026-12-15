import json, urllib.request, urllib.error, urllib.parse
BASE='http://127.0.0.1:18080'
def req(path,method='GET',data=None,auth=True):
    headers={'Authorization':'Bearer ci-token'} if auth else {}
    if data is not None:headers['Content-Type']='application/json';data=json.dumps(data).encode()
    with urllib.request.urlopen(urllib.request.Request(BASE+path,data=data,headers=headers,method=method),timeout=30) as r:return r.read()
def obj(*args,**kwargs):return json.loads(req(*args,**kwargs))
def error(path,status,**kwargs):
    try:req(path,**kwargs)
    except urllib.error.HTTPError as ex:assert ex.code==status,(ex.code,ex.read())
    else:raise AssertionError('Expected HTTP '+str(status))
assert obj('/health',auth=False)=={'service':'Inception.Client','status':'Healthy'}
assert b'Classification' in req('/',auth=False) and b'Workers' in req('/',auth=False)
assert b'/api' in req('/app.js',auth=False)
error('/api/workers',401,auth=False)
assert obj('/api/workers')==[]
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
print('Client static UI, authorization and Discovery proxy tests passed')
