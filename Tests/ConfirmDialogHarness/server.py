import http.server, json, urllib.parse, time
POSTS=[]
class H(http.server.SimpleHTTPRequestHandler):
    def log_message(self,*a): pass
    def do_POST(self):
        n=int(self.headers.get('Content-Length',0)); body=self.rfile.read(n).decode('latin1')
        POSTS.append({'path':self.path,'body':urllib.parse.parse_qs(body)})
        time.sleep(0.4)  # simulate a slow server so loading state is observable
        self.send_response(200); self.send_header('Content-Type','text/html'); self.end_headers()
        self.wfile.write(b'<html><body><h1 id=done>posted</h1></body></html>')
    def do_GET(self):
        if self.path.startswith('/_posts'):
            self.send_response(200); self.send_header('Content-Type','application/json'); self.end_headers(); self.wfile.write(json.dumps(POSTS).encode()); return
        if self.path.startswith('/_reset'):
            POSTS.clear(); self.send_response(200); self.end_headers(); return
        return super().do_GET()
http.server.ThreadingHTTPServer(('',8766),H).serve_forever()
