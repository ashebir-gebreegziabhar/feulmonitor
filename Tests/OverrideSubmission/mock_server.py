import http.server, json, time, email, email.policy, threading
POSTS=[]; LOCK=threading.Lock()
class H(http.server.SimpleHTTPRequestHandler):
    def log_message(self,*a): pass
    def do_GET(self):
        if self.path=='/form': self.path='/form.html'
        if self.path.startswith('/_posts'):
            self.send_response(200); self.send_header('Content-Type','application/json'); self.end_headers(); self.wfile.write(json.dumps(POSTS).encode()); return
        if self.path.startswith('/_reset'):
            POSTS.clear(); self.send_response(200); self.end_headers(); return
        return super().do_GET()
    def do_POST(self):
        n=int(self.headers.get('Content-Length',0)); body=self.rfile.read(n)
        msg=email.message_from_bytes(b"Content-Type: "+self.headers['Content-Type'].encode()+b"\r\nMIME-Version: 1.0\r\n\r\n"+body,policy=email.policy.HTTP)
        fields={}; files=[]
        for part in msg.iter_parts():
            nm=part.get_param('name',header='content-disposition'); fn=part.get_filename()
            if fn: files.append({'field':nm,'name':fn,'size':len(part.get_payload(decode=True) or b'')})
            else:
                c=part.get_content(); fields[nm]=c.decode('latin1') if isinstance(c,bytes) else c
        with LOCK: POSTS.append({'path':self.path,'fields':fields,'files':files})
        time.sleep(0.6)
        self.send_response(200); self.send_header('Content-Type','text/html'); self.end_headers(); self.wfile.write(b'<html><body><h1 id=done>list page</h1></body></html>')
http.server.ThreadingHTTPServer(('',8767),H).serve_forever()
