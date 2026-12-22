from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
from threading import Event
from urllib.parse import urlparse, parse_qs
class Handler(BaseHTTPRequestHandler):
    MAX_BODY = 128 * 1024 * 1024
    statuses = {}
    stream_release = Event()

    def read_exact(self, size):
        data = self.rfile.read(size)
        if len(data) != size:
            raise ValueError('Incomplete request body')
        return data

    def read_body(self):
        transfer = self.headers.get('Transfer-Encoding', '').strip().lower()
        length = self.headers.get('Content-Length')
        if transfer:
            if transfer != 'chunked' or length is not None:
                raise ValueError('Unsupported or ambiguous request framing')
            body = bytearray()
            while True:
                line = self.rfile.readline(8192)
                if not line.endswith(b'\r\n'):
                    raise ValueError('Invalid chunk header')
                size = int(line[:-2].split(b';', 1)[0], 16)
                if size < 0 or len(body) + size > self.MAX_BODY:
                    raise ValueError('Invalid chunk size or body too large')
                if size == 0:
                    # Consume optional trailers and the terminating blank line.
                    while True:
                        trailer = self.rfile.readline(8192)
                        if trailer == b'\r\n':
                            return bytes(body)
                        if not trailer.endswith(b'\r\n'):
                            raise ValueError('Invalid chunk trailer')
                body.extend(self.read_exact(size))
                if self.read_exact(2) != b'\r\n':
                    raise ValueError('Invalid chunk terminator')
        size = int(length or 0)
        if not 0 <= size <= self.MAX_BODY:
            raise ValueError('Invalid Content-Length')
        return self.read_exact(size)

    def reply(self, body, code=200, raw=False):
        data=body if raw else json.dumps(body).encode();self.send_response(code);self.send_header('Content-Type','application/json');self.send_header('Content-Length',str(len(data)));self.end_headers();self.wfile.write(data)
    def handle_request(self):
        if self.headers.get('Authorization')!='Bearer mock-token':return self.reply({'error':'Missing token'},401)
        url=urlparse(self.path);p=url.path;q=parse_qs(url.query)
        try:
            data = self.read_body()
        except ValueError as ex:
            return self.reply({'error':str(ex)},400)
        if p=='/vacancies' and self.command=='GET':
            after=q.get('after',[''])[0]
            limit=int(q.get('limit',['100'])[0])
            rows=[dict(id=f'{i:03d}',url=f'https://example.com/jobs/{i}',title=f'Software Architect {i}',company='Example',location='Warsaw',description='Architecture and .NET',applyUrl=f'https://example.com/apply/{i}',contactEmail=None) for i in range(1,54)]
            status=q.get('status',[''])[0]
            for v in rows:
                v['status']=self.statuses.get(v['id'],'to process')
                if q.get('summary')==['true']:v.pop('description',None)
            return self.reply([v for v in rows if v['id']>after and (not status or v['status']==status)][:limit])
        if p.startswith('/vacancies/') and self.command=='GET':
            id=p.split('/')[2]
            if not id.isdigit() or not 1<=int(id)<=53:return self.reply({'error':'Not found'},404)
            i=int(id)
            return self.reply(dict(id=id,url=f'https://example.com/jobs/{i}',title=f'Software Architect {i}',company='Example',location='Warsaw',description='Architecture and .NET',applyUrl=f'https://example.com/apply/{i}',status=self.statuses.get(id,'to process')))
        if p.startswith('/vacancies/') and p.endswith('/status') and self.command=='POST':
            id=p.split('/')[2];payload=json.loads(data);status=payload['status']
            if payload.get('expectedStatus') is not None and payload['expectedStatus']!=self.statuses.get(id,'to process'):return self.reply({'error':'Vacancy status changed'},409)
            if status not in ('to process','in progress','applied','rejected'):return self.reply({'error':'Invalid status'},400)
            self.statuses[id]=status
            return self.reply({'id':id,'status':status})
        if p=='/statistics' and self.command=='GET':return self.reply({'general':123456,'vacancy':42,'uniqueHostnames':321,'vacancyProbes':12})
        if p=='/queues/lengths' and self.command=='GET':return self.reply({'general':123456,'vacancy':42,'vacancyProbes':12})
        if p=='/workers' and self.command=='GET':return self.reply([])
        if p=='/workers/start':
            try:
                return self.reply(dict(json.loads(data),id='test',status='Running'))
            except (ValueError,TypeError):
                return self.reply({'error':'Invalid worker JSON'},400)
        if p=='/workers/test/stop':return self.reply({'status':'Stopping'})
        if p=='/urls':return self.reply({'status':'Queued'})
        if p=='/trace/vacancy/files':return self.reply([{'id':'worker/file.jsonl','name':'file.jsonl','active':False}] if self.command=='GET' else {'deleted':True})
        if p=='/trace/vacancy/download':return self.reply(b'{"url":"https://example.com"}\n',raw=True)
        if p=='/training/files':
            if self.command=='GET':self.stream_release.set()
            return self.reply([] if self.command=='GET' else {'deleted':True})
        if p=='/training/files/download':
            if q.get('id')==['streamed.json']:
                # The last bytes depend on a second request from the test. A
                # buffering proxy cannot return the first bytes before this.
                self.stream_release.clear()
                first=b'['+b' '*65535
                last=b']'
                self.send_response(200);self.send_header('Content-Type','application/json')
                self.send_header('Content-Length',str(len(first)+len(last)));self.end_headers()
                self.wfile.write(first);self.wfile.flush()
                if self.stream_release.wait(20):self.wfile.write(last);self.wfile.flush()
                return
            return self.reply(b'[]',raw=True)
        if p=='/training/files/merge' and self.command=='POST':
            ids=json.loads(data)['ids']
            if ids!=['batch-2.json','batch-1.json']:return self.reply({'error':'Selection order lost'},400)
            return self.reply({'targetId':ids[0],'count':3,'mergedFiles':len(ids)})
        if p=='/training/documents/import':
            assert q.get('requireConfirmed')==['true'];assert self.headers.get('Content-Type')=='application/json';assert json.loads(data)[0]['confirmedClassification']=='Architect';return self.reply({'count':1,'skipped':0})
        if p=='/training/model':return self.reply({'error':'No model'},404)
        if p=='/training/train':return self.reply({'version':'mock'})
        return self.reply({'error':'Not found'},404)
    do_GET=do_POST=do_DELETE=handle_request
ThreadingHTTPServer(('0.0.0.0',18081),Handler).serve_forever()
