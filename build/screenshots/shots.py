"""Takes the README's screenshots from the screenshot lab (lab.ps1), with no hands on the mouse.

    python build/screenshots/shots.py LABROOT [--port 8096] [--only home,player] [--out docs/screenshots]

LABROOT is the folder lab.ps1 was given. Needs ffmpeg on the PATH and a Debug build of Matinee. Matinee runs on a Windows
desktop nobody sees (drive.py, of the skill drive-with-fake-server), signed in as the lab's user, on a data folder of its
own in LABROOT\\app. Each picture is the window alone, with round corners, a thin outline and a shadow, on transparency.
"""
import argparse, json, os, shutil, subprocess, sys, urllib.request
HERE=os.path.dirname(os.path.abspath(__file__)); REPO=os.path.abspath(os.path.join(HERE,"..",".."))
SCRIPTS=os.path.join(REPO,".claude","skills","drive-with-fake-server","scripts"); sys.path.insert(0,SCRIPTS)
import matinee_data

WIDTH,HEIGHT=1312,820                         # of the window as seen: seven posters fill a row
RADIUS,MARGIN,SINK,BLUR,SHADE=9,48,14,16,.45  # round corners; space around the window; the shadow's drop, softness and strength
OUTLINE=(255,255,255,46)                      # a dark window on GitHub's dark page would have no edge
PROFILES=[("Alex","blue"),("Sam","terracotta"),("Robin","teal"),("Kids","plum")]

def drive(*steps):
    done=subprocess.run([sys.executable,os.path.join(SCRIPTS,"drive.py"),WORK,*steps],capture_output=True,text=True)
    if done.returncode: sys.exit(f"{' '.join(steps)}\n{done.stdout}{done.stderr}")
    return done.stdout
def ffmpeg(*args,data=None): subprocess.run(["ffmpeg","-hide_banner","-loglevel","error","-y",*args],input=data,check=True)

# ---- The app ----
def sign_in(server):
    password=open(os.path.join(LAB,"demo-password.txt"),encoding="utf-8").read().strip()
    header='MediaBrowser Client="Matinee screenshots", Device="lab", DeviceId="matinee-screenshots", Version="1"'
    request=urllib.request.Request(server+"Users/AuthenticateByName",json.dumps(dict(Username="demo",Pw=password)).encode(),
        {"Authorization":header,"Content-Type":"application/json"})
    with urllib.request.urlopen(request,timeout=30) as reply: r=json.load(reply)
    return r["AccessToken"],dict(serverId=r["ServerId"],serverName="Jellyfin",serverUri=server,userId=r["User"]["Id"],userName="demo")
def start(profiles=1,**settings):
    """A Matinee that was never used before, so that every picture starts from the same place."""
    drive("stop"); shutil.rmtree(os.path.join(WORK,"data"),ignore_errors=True)
    matinee_data.write(os.path.join(WORK,"data"),*SIGNED_IN,PROFILES[:profiles],dict(dict(Theme="Dark",RailOpen=False,UseGamepad=True),**settings))
    drive("start:Debug",f"size:{WIDTH+16},{HEIGHT+8}","wait:3")

# ---- The picture ----
def mask(inset):
    """How much of each pixel is inside the window's rounded shape, made smaller by inset."""
    m=bytearray(b"\xff"*(WIDTH*HEIGHT)); r=RADIUS
    for y in range(HEIGHT):
        for x in (*range(r),*range(WIDTH-r,WIDTH)) if r<=y<HEIGHT-r else range(WIDTH) if y<inset or y>=HEIGHT-inset else (*range(r),*range(WIDTH-r,WIDTH)):
            dx=max(r-(x+.5),(x+.5)-(WIDTH-r),0); dy=max(r-(y+.5),(y+.5)-(HEIGHT-r),0)
            far=(dx*dx+dy*dy)**.5 if dx and dy else max(dx,dy)
            m[y*WIDTH+x]=round(255*min(max(r-inset-far+.5,0),1))
    return bytes(m)
def finish(window,out):
    x,y,w,h=map(int,drive("client").split())
    if (w,y+h)!=(WIDTH,HEIGHT): sys.exit(f"The window is {w}x{y+h}, not {WIDTH}x{HEIGHT}: does this display's scaling differ from 100 %?")
    outer,inner=mask(0),mask(1); edge=bytes(a-b for a,b in zip(outer,inner))
    for name,m in (("outer",outer),("edge",edge)): open(os.path.join(TEMP,name+".gray"),"wb").write(m)
    gray=lambda name: ["-f","rawvideo","-pix_fmt","gray","-s",f"{WIDTH}x{HEIGHT}","-i",os.path.join(TEMP,name+".gray")]
    W2,H2=WIDTH+2*MARGIN,HEIGHT+2*MARGIN; r,g,b,a=OUTLINE
    ffmpeg("-i",window,*gray("outer"),*gray("edge"),"-filter_complex",
        f"[1]split[m][s];[0]crop={WIDTH}:{HEIGHT}:{x}:0,format=rgb24[p];[p][m]alphamerge[win];"
        f"color=0x{r:02x}{g:02x}{b:02x}:s={WIDTH}x{HEIGHT},format=rgb24[c];[2]lut=y=val*{a/255}[e];[c][e]alphamerge=shortest=1[line];"
        f"[s]pad={W2}:{H2}:{MARGIN}:{MARGIN+SINK},gblur=sigma={BLUR},lut=y=val*{SHADE}[sh];color=black:s={W2}x{H2},format=rgb24[k];[k][sh]alphamerge=shortest=1[shadow];"
        f"[win][line]overlay=format=auto[w];[shadow][w]overlay={MARGIN}:{MARGIN}:format=auto,format=rgba",
        "-frames:v","1","-compression_level","9","-pred","mixed",out)
    print(f"{out}  {os.path.getsize(out)//1024} KB",flush=True)
def picture(name):
    drive("shot:"+os.path.join(TEMP,"window.png")); finish(os.path.join(TEMP,"window.png"),os.path.join(OUT,name+".png"))
def player_picture(name):
    """The window, the video in it, and the controls over that: a capture has the video black."""
    drive("shot:"+os.path.join(TEMP,"window.png"),"player:"+TEMP); x,y,w,h=map(int,drive("client").split())
    ffmpeg("-i",os.path.join(TEMP,"window.png"),"-i",os.path.join(TEMP,"frame.png"),"-i",os.path.join(TEMP,"controls.png"),"-filter_complex",
        f"[1]scale={w}:{h}:force_original_aspect_ratio=increase:flags=lanczos,crop={w}:{h}[v];[0][v]overlay={x}:{y}:format=auto[o];[o][2]overlay={x}:{y}:format=auto",
        "-frames:v","1",os.path.join(TEMP,"player.png"))
    finish(os.path.join(TEMP,"player.png"),os.path.join(OUT,name+".png"))

# ---- The pictures: where to press is in pixels of a drive.py picture of this window ----
def open_result(text,wait):
    """The page of the first title that a search finds: from the box down to the kinds, to the results."""
    drive("key:ctrl+f","wait:1","type:"+text,"wait:3","key:down","key:down","key:enter",f"wait:{wait}")
def home():
    start(RailOpen=True); picture("home")
def library():
    start(Theme="Light"); drive("click:44,240","move:1220,760","wait:4"); picture("library")
def movie():
    start(); drive("key:ctrl+f","wait:1","type:dune: part two","wait:3","click:195,325","move:1220,700","wait:5")  # the mouse leaves no focus ring
    picture("movie")
def player():
    start(FillScreen=True); open_result("sol levante",3); drive("key:enter","wait:5","key:space")
    drive("key:right","key:right","key:right","wait:20","hover:0.342","wait:3"); player_picture("player")
def profiles():
    start(profiles=len(PROFILES)); picture("profiles")
def keyboard():
    start(); drive("key:ctrl+f","wait:1","pad:a","wait:1","padtype:du","wait:3"); picture("keyboard")
ALL=[home,library,movie,player,profiles,keyboard]

if __name__=="__main__":
    A=argparse.ArgumentParser(); A.add_argument("labroot"); A.add_argument("--port",type=int,default=8096)
    A.add_argument("--only",default=""); A.add_argument("--out",default=os.path.join(REPO,"docs","screenshots")); A=A.parse_args()
    LAB=os.path.abspath(A.labroot); WORK=os.path.join(LAB,"app"); TEMP=os.path.join(WORK,"parts"); OUT=os.path.abspath(A.out)
    if not os.path.exists(os.path.join(LAB,".matinee-screenshot-lab")): sys.exit(f"{LAB} is not a screenshot lab: run lab.ps1 first")
    only=set(filter(None,A.only.split(","))); unknown=only-{p.__name__ for p in ALL}
    if unknown: sys.exit(f"No such picture: {', '.join(sorted(unknown))}. There are: {', '.join(p.__name__ for p in ALL)}")
    os.makedirs(TEMP,exist_ok=True); os.makedirs(OUT,exist_ok=True); SIGNED_IN=sign_in(f"http://localhost:{A.port}/")
    try:
        for p in ALL:
            if not only or p.__name__ in only: p()
    finally: drive("stop")
