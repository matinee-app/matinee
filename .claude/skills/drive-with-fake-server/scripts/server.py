"""A made-up Jellyfin server for driving Matinee: 12 movies, a show with two seasons, any user name and password.

    python server.py WORK [--port 18096]

WORK is a folder outside the repo. The first start makes two silent videos there (ffmpeg, about a minute) and WORK\\data, a Matinee
data folder with a profile that is signed in to this server. "READY" is printed once it can be used.
GET /ctl?drop=1 cuts the connection, streams included; /ctl?drop=0 brings it back; /ctl?stop=1 ends the server. Playback reports and requests it doesn't
know ("??") are printed.
"""
import argparse,ctypes,json,os,re,socket,struct,subprocess,sys,time,zlib
from http.server import ThreadingHTTPServer,BaseHTTPRequestHandler
from urllib.parse import urlparse,parse_qs
A=argparse.ArgumentParser(); A.add_argument("work"); A.add_argument("--port",type=int,default=18096); A=A.parse_args()
D=os.path.abspath(A.work); T=10_000_000
state={"drop":False}

def video(name,seconds,chapters):
    out=os.path.join(D,name)
    if os.path.exists(out): return
    print("making",name,flush=True)
    srt,meta,part=(os.path.join(D,n) for n in ("subtitles.srt","chapters.txt","part.mkv"))
    open(srt,"w").write("1\n00:00:01,000 --> 00:01:20,000\nEnglish subtitle line\n")
    open(meta,"w").write(";FFMETADATA1\n"+"".join(f"[CHAPTER]\nTIMEBASE=1/1\nSTART={i*100}\nEND={i*100+100}\ntitle=Part {i+1}\n" for i in range(chapters)))
    # The sound is silence: these play on someone's speakers.
    subprocess.run(["ffmpeg","-hide_banner","-loglevel","error","-y","-f","lavfi","-i",f"testsrc2=s=1280x720:r=24:d={seconds}",
        "-f","lavfi","-i",f"anullsrc=r=48000:cl=stereo:d={seconds}","-i",srt,"-i",meta,"-map","0:v","-map","1:a","-map","1:a","-map","2:s",
        "-map_metadata","3","-metadata:s:a:0","language=eng","-metadata:s:a:1","language=hun","-metadata:s:s:0","language=eng",
        "-c:v","libx264","-preset","ultrafast","-pix_fmt","yuv420p","-g","48","-b:v","3M","-c:a","aac","-c:s","srt",part],check=True)
    os.replace(part,out)

def data():
    """A data folder signed in here, as Matinee would write it (ProfileStore, DpapiSecretStore)."""
    d=os.path.join(D,"data"); f=os.path.join(d,"profiles.json")
    if os.path.exists(f): return
    pid,aid,sid,dev=(c*32 for c in "abcd")
    class Blob(ctypes.Structure): _fields_=[("n",ctypes.c_uint),("p",ctypes.c_char_p)]
    out=Blob(); entropy=Blob(10,b"Matinee.v1")
    if not ctypes.windll.crypt32.CryptProtectData(ctypes.byref(Blob(4,b"fake")),None,ctypes.byref(entropy),None,None,1,ctypes.byref(out)): sys.exit("CryptProtectData failed")
    os.makedirs(os.path.join(d,"secrets"),exist_ok=True)
    open(os.path.join(d,"secrets",sid+".bin"),"wb").write(ctypes.string_at(ctypes.c_void_p.from_buffer(out,Blob.p.offset),out.n))
    account=dict(id=aid,serverType="jellyfin",serverId="fake1",serverName="Fake",serverUri=f"http://127.0.0.1:{A.port}/",userId="u1",userName="tester",
        signInId=sid,deviceId=dev,lastUsed="2026-01-01T00:00:00+00:00")
    json.dump(dict(version=1,lastProfileId=pid,profiles=[dict(id=pid,name="tester",lastAccountId=aid,color="blue",accounts=[account])]),open(f,"w"),indent=2)

def png(c):
    w,h=32,48; raw=b''.join(b'\0'+bytes(c)*w for _ in range(h))
    ch=lambda t,d: struct.pack('>I',len(d))+t+d+struct.pack('>I',zlib.crc32(t+d))
    return b'\x89PNG\r\n\x1a\n'+ch(b'IHDR',struct.pack('>IIBBBBB',w,h,8,2,0,0,0))+ch(b'IDAT',zlib.compress(raw))+ch(b'IEND',b'')
def streams():
    return [dict(Index=0,Type="Video",Codec="h264",DisplayTitle="720p",IsDefault=True,IsForced=False,IsExternal=False,Width=1280,Height=720),
     dict(Index=1,Type="Audio",Codec="aac",Language="eng",DisplayTitle="English - AAC - Stereo",IsDefault=True,IsForced=False,IsExternal=False),
     dict(Index=2,Type="Audio",Codec="aac",Language="hun",DisplayTitle="Hungarian - AAC - Stereo",IsDefault=False,IsForced=False,IsExternal=False),
     dict(Index=3,Type="Subtitle",Codec="subrip",Language="eng",DisplayTitle="English - SUBRIP",IsDefault=False,IsForced=False,IsExternal=False)]
items={}
def add(id,name,type,dur=0,**k):
    items[id]=dict(Id=id,Name=name,Type=type,UserData=dict(PlaybackPositionTicks=0,Played=False,IsFavorite=False),ImageTags={"Primary":"t"},BackdropImageTags=[],ProductionYear=2020,Genres=["Drama"],Overview="A made-up title for testing.",**k)
    if dur:
        items[id]["RunTimeTicks"]=dur*T
        items[id]["MediaSources"]=[dict(Id=id,Bitrate=3000000,RunTimeTicks=dur*T,MediaStreams=streams(),Name=name,Size=1000,Container="mkv")]
        items[id]["Chapters"]=[dict(StartPositionTicks=i*100*T,Name=f"Part {i+1}") for i in range(6)] if dur==600 else []
for i in range(1,13): add(f"m{i}",f"Movie {i:02}","Movie",600)
add("s1","Test Show","Series")
for s in (1,2):
    add(f"se{s}",f"Season {s}","Season",SeriesId="s1",SeriesName="Test Show",IndexNumber=s)
    for e in range(1,7): add(f"e{s}{e}",f"Episode {e}","Episode",90,SeriesId="s1",SeriesName="Test Show",SeasonId=f"se{s}",SeasonName=f"Season {s}",ParentIndexNumber=s,IndexNumber=e)
views=[dict(Id="lm",Name="Movies",Type="CollectionFolder",CollectionType="movies"),dict(Id="lt",Name="Shows",Type="CollectionFolder",CollectionType="tvshows")]
def res(l): return dict(Items=l,TotalRecordCount=len(l),StartIndex=0)
def of(*t): return [i for i in items.values() if i["Type"] in t]
class H(BaseHTTPRequestHandler):
    protocol_version="HTTP/1.1"
    def log_message(self,*a): pass
    def j(self,o,code=200):
        b=json.dumps(o).encode(); self.send_response(code); self.send_header("Content-Type","application/json"); self.send_header("Content-Length",str(len(b))); self.end_headers(); self.wfile.write(b)
    def none(self): self.send_response(204); self.send_header("Content-Length","0"); self.end_headers()
    def body(self):
        if "chunked" not in (self.headers.get("Transfer-Encoding") or ""): return self.rfile.read(int(self.headers.get("Content-Length") or 0))
        b=b""
        while n:=int(self.rfile.readline().split(b";")[0],16): b+=self.rfile.read(n); self.rfile.readline()
        self.rfile.readline(); return b
    def do_POST(self):
        b=self.body(); p=urlparse(self.path).path
        if p=="/Users/AuthenticateByName": return self.j(dict(User=dict(Id="u1",Name="tester"),AccessToken="fake"))
        if p.startswith("/Sessions/Playing"): print(p,b.decode()[:160],flush=True); return self.none()
        self.j({})
    def do_DELETE(self): self.j({})
    def do_GET(self):
        u=urlparse(self.path); p=u.path; q=parse_qs(u.query)
        if p=="/ctl":
            if "stop" in q: self.j({}); print("stopped",flush=True); os._exit(0)
            state["drop"]=q["drop"][0]=="1"; return self.j(state)
        if state["drop"]: self.close_connection=True; self.connection.close(); return
        if p=="/System/Info/Public": return self.j(dict(ServerName="Fake",Version="10.10.3",Id="fake1"))
        if p=="/QuickConnect/Enabled": return self.j(False)
        if p=="/UserViews": return self.j(res(views))
        if p=="/Items/Latest": return self.j(of("Movie") if q["parentId"][0]=="lm" else of("Series"))
        if p=="/UserItems/Resume": return self.j(res([]))
        if p=="/Shows/NextUp": return self.j(res([items["e11"]]))
        if p=="/Items/Filters": return self.j(dict(Genres=["Drama"],OfficialRatings=[],Years=[2020]))
        if p=="/Items":
            pid=q.get("parentId",[""])[0]
            l=of("Movie") if pid=="lm" else of("Series") if pid=="lt" else of(*q.get("includeItemTypes",["Movie"])[0].split(","))
            s=int(q.get("startIndex",["0"])[0]); n=int(q.get("limit",["1000"])[0]); r=res(l); r["Items"]=l[s:s+n]; return self.j(r)
        m=re.match(r"/Shows/s1/(Seasons|Episodes)",p)
        if m:
            l=of("Season" if m[1]=="Seasons" else "Episode"); sid=q.get("seasonId",[None])[0]
            return self.j(res([i for i in l if not sid or i.get("SeasonId")==sid]))
        m=re.match(r"/MediaSegments/(\w+)",p)
        if m: return self.j(dict(Items=[dict(Type="Intro",StartTicks=5*T,EndTicks=30*T),dict(Type="Outro",StartTicks=75*T,EndTicks=88*T)] if m[1][0]=="e" else [dict(Type="Intro",StartTicks=20*T,EndTicks=80*T)]))
        if "/Images/" in p:
            b=png((60+zlib.crc32(p.encode())%120,60,110)); self.send_response(200); self.send_header("Content-Type","image/png"); self.send_header("Content-Length",str(len(b))); self.end_headers(); return self.wfile.write(b)
        m=re.match(r"/Videos/(\w+)/stream",p)
        if m: return self.video("film.mkv" if m[1][0]=="m" else "ep.mkv")
        m=re.match(r"/Items/(\w+)$",p)
        if m and m[1] in items: return self.j(items[m[1]])
        if re.match(r"/Items/\w+/(Similar|LocalTrailers)",p): return self.j([] if "Local" in p else res([]))
        print("??",self.path,flush=True); self.j(res([]))
    def video(self,f):
        f=os.path.join(D,f); size=os.path.getsize(f); r=re.match(r"bytes=(\d+)-(\d*)",self.headers.get("Range") or "")
        a=int(r[1]) if r else 0; b=int(r[2]) if r and r[2] else size-1
        self.send_response(206 if r else 200); self.send_header("Content-Type","video/x-matroska"); self.send_header("Accept-Ranges","bytes"); self.send_header("Content-Length",str(b-a+1))
        if r: self.send_header("Content-Range",f"bytes {a}-{b}/{size}")
        self.end_headers()
        with open(f,"rb") as h:
            h.seek(a); left=b-a+1
            try:
                while left>0:
                    if state["drop"]: self.close_connection=True; self.connection.shutdown(socket.SHUT_RDWR); return
                    c=h.read(min(65536,left)); self.wfile.write(c); left-=len(c)
                    time.sleep(0.01)
            except OSError: self.close_connection=True

if __name__=="__main__":
    installed=os.path.join(os.environ["LOCALAPPDATA"],"Matinee").lower()
    if (D.lower()+os.sep).startswith(installed+os.sep): sys.exit("That is the installed Matinee's folder. Pick another.")
    os.makedirs(D,exist_ok=True)
    class Server(ThreadingHTTPServer):
        allow_reuse_address=False # Windows would let two servers share the port
        def handle_error(self,request,address): # the app hung up: a stream it no longer needs
            if not isinstance(sys.exc_info()[1],OSError): super().handle_error(request,address)
    server=Server(("127.0.0.1",A.port),H) # first, so a taken port says so at once
    video("film.mkv",600,6); video("ep.mkv",90,0); data()
    print("READY  data folder:",os.path.join(D,"data"),flush=True)
    server.serve_forever()
