"""Runs a build of this checkout on a desktop of its own that nobody sees, sends it keys and clicks, and takes its picture.
The user's screen, focus, mouse and keyboard are never touched.

    python drive.py WORK STEP...

WORK is the folder server.py was given: the app runs on WORK\\data. Steps are done in order, over as many calls as you like:
  start  start:Release    runs the last build (Debug by default) and waits for its window; prints the process id
  stop                    ends the app this script started
  size:1280,760           sizes the window
  key:tab  key:shift+tab  one press; "hold:enter,2" holds it for 2 seconds
  pad:a  pad:x+down       a made-up controller's button (Debug builds), alone or while the first is held; "padhold:left,2" holds
                          it for 2 seconds. up down left right a b x y lb rb lt rt menu volup voldown
  padtype:Some text       letter by letter on the on-screen keyboard, just opened (pad:a on a text box)
  type:some text          into what has the focus
  click:x,y  move:x,y     in pixels of the last picture
  shot:C:/path/a.png      the whole window and its menus. The video itself is black.
  player:C:/path/folder   the player's controls.png, with their transparency, and frame.png, the video (Debug builds)
  hover:0.6               the seek bar's preview, as if the pointer was that far along it (Debug builds); any real move ends it
  client                  prints the part of a picture inside the window's frame: x y width height
  away:1.5                another window has the focus for that long
  wait:1.5  windows
Keys: a-z 0-9 f1-f24 tab enter esc space left right up down home end pgup pgdn menu, with shift ctrl alt.
"""
import ctypes as C, json, os, struct, subprocess, sys, time, zlib
from ctypes import wintypes as W
u,g,k32=C.windll.user32,C.windll.gdi32,C.windll.kernel32; u.SetProcessDpiAwarenessContext(C.c_void_p(-4))
H=C.c_void_p
for f in (u.GetWindowDC,g.CreateCompatibleDC,g.CreateCompatibleBitmap,g.SelectObject): f.restype=H
g.SelectObject.argtypes=[H,H]; g.CreateCompatibleDC.argtypes=g.DeleteObject.argtypes=g.DeleteDC.argtypes=[H]
g.CreateCompatibleBitmap.argtypes=[H,C.c_int,C.c_int]; g.GetDIBits.argtypes=[H,H,C.c_uint,C.c_uint,H,H,C.c_uint]
u.PrintWindow.argtypes=[W.HWND,H,C.c_uint]; u.ReleaseDC.argtypes=[W.HWND,H]; u.PostMessageW.argtypes=[W.HWND,C.c_uint,C.c_size_t,C.c_ssize_t]
VK=dict(tab=9,enter=13,esc=27,space=32,pgup=33,pgdn=34,end=35,home=36,left=37,up=38,right=39,down=40,shift=16,ctrl=17,alt=18,menu=93)
VK.update({f"f{i}":111+i for i in range(1,25)})
EXT={33,34,35,36,37,38,39,40,93}
def code(k): return VK.get(k) or ord(k.upper())

def windows():
    """Front to back: (handle, title, owner, rectangle)."""
    r=[]
    @C.WINFUNCTYPE(W.BOOL,W.HWND,W.LPARAM)
    def each(h,_):
        p=W.DWORD(); u.GetWindowThreadProcessId(h,C.byref(p))
        if p.value==PID and u.IsWindowVisible(h):
            b=C.create_unicode_buffer(100); u.GetWindowTextW(h,b,100); rc=W.RECT(); u.GetWindowRect(h,C.byref(rc))
            r.append((h,b.value,u.GetWindow(h,4),(rc.left,rc.top,rc.right,rc.bottom)))
        return True
    u.EnumWindows(each,0); return r
def main():
    m=next((w for w in windows() if not w[2] and w[1] and w[3][2]-w[3][0]>200),None)
    if not m: sys.exit(f"No Matinee window for process {PID}: has it closed?")
    return m

# ---- Input ----
def key(keys,hold=0):
    *mods,k=[code(x) for x in keys.split("+")]
    h=main()[0]; alt=18 in mods; down,up=(0x104,0x105) if alt else (0x100,0x101)
    lp=1|(u.MapVirtualKeyW(k,0)<<16)|((k in EXT)<<24)|(alt<<29)
    # Messages carry no shift or ctrl; the app asks for the state of its thread's keyboard.
    me,it=k32.GetCurrentThreadId(),u.GetWindowThreadProcessId(h,None); state=(C.c_ubyte*256)(); old=(C.c_ubyte*256)()
    if mods:
        if not u.AttachThreadInput(me,it,True): sys.exit("Can't share the app's keyboard state")
        u.GetKeyboardState(old); u.GetKeyboardState(state)
        for m in mods: state[m]=state[{16:160,17:162,18:164}[m]]=0x80
        u.SetKeyboardState(state)
    u.PostMessageW(h,down,k,lp)
    for _ in range(int(hold/.033)): time.sleep(.033); u.PostMessageW(h,down,k,lp|(1<<30))
    u.PostMessageW(h,up,k,(lp|(3<<30))-(1<<32))
    if mods: time.sleep(.2); u.SetKeyboardState(old); u.AttachThreadInput(me,it,False)
PAD=dict(a=0,b=1,x=2,y=3,menu=6,lb=9,rb=10,up=11,down=12,left=13,right=14,lt=104,rt=105,volup=203,voldown=103)
def pad(buttons,hold=.06):
    h=main()[0]; codes=[PAD[b] for b in buttons.split("+")]
    for c in codes: u.PostMessageW(h,0x8000+77,c,1); time.sleep(.05)
    time.sleep(hold)
    for c in codes[::-1]: u.PostMessageW(h,0x8000+77,c,0); time.sleep(.03)
SETS=[["1234567890","qwertyuiop","asdfghjkl-","zxcvbnm._@"],["!\"#$%&'()*","+,-./:;<=>","?@[\\]^_`{|","}~\u20ac\u00a3\u00a7\u00b0\u00ab\u00bb\u2026\u2013"]]
def padtype(text):
    row,col,s=2,3,0 # as it opens
    def tap(b,n=1):
        for _ in range(n): pad(b); time.sleep(.05)
    for ch in text:
        if ch==" ": tap("y"); continue
        k=ch.lower(); want=next((i for i in (s,1-s) if any(k in r for r in SETS[i])),None)
        if want is None: sys.exit(f"{ch} isn't on the first two sets of keys")
        if want!=s: tap("rt",1 if want else 3); s=want
        if k!=ch: tap("lt")
        r=next(i for i,x in enumerate(SETS[s]) if k in x); c=SETS[s][r].index(k)
        tap("down",(r-row)%4); d=(c-col)%10; tap("right",d) if d<=5 else tap("left",10-d)
        row,col=r,c; tap("a")
def mouse(x,y,press):
    l,t,*_=main()[3]; X,Y=int(l+x),int(t+y)
    h=next((w[0] for w in windows() if w[3][0]<=X<w[3][2] and w[3][1]<=Y<w[3][3]),None)
    if not h: sys.exit(f"{x},{y} is outside the window")
    p=W.POINT(X,Y); u.ScreenToClient(h,C.byref(p)); lp=(p.y&0xffff)<<16|(p.x&0xffff)
    u.PostMessageW(h,0x200,0,lp); time.sleep(.1)
    if press: u.PostMessageW(h,0x201,1,lp); time.sleep(.05); u.PostMessageW(h,0x202,0,lp)
def away(seconds):
    """No desktop but the user's has a window in front, but each thread's input has an active one: that is what the app hears of."""
    app=main()[0]; me,it=k32.GetCurrentThreadId(),u.GetWindowThreadProcessId(app,None)
    other=u.CreateWindowExW(0,"STATIC","Other",0x10CF0000,0,0,200,100,None,None,None,None)
    if not u.AttachThreadInput(me,it,True): sys.exit("Can't share the app's input")
    u.SetActiveWindow(other); left=u.GetActiveWindow()==other
    time.sleep(seconds); u.SetActiveWindow(app); time.sleep(.3)
    back=u.GetActiveWindow()!=other; u.AttachThreadInput(me,it,False); u.DestroyWindow(other)
    if not (left and back): sys.exit("away: the focus didn't change hands")

# ---- Pictures ----
def grab(h,w,t):
    dc=u.GetWindowDC(h); m=g.CreateCompatibleDC(dc); b=g.CreateCompatibleBitmap(dc,w,t); g.SelectObject(m,b); u.PrintWindow(h,m,2)
    hd=C.create_string_buffer(struct.pack("<IiiHHIIiiII",40,w,-t,1,32,0,0,0,0,0,0),64); buf=C.create_string_buffer(w*t*4)
    g.GetDIBits(m,b,0,t,buf,hd,0); g.DeleteObject(b); g.DeleteDC(m); u.ReleaseDC(h,dc); return buf.raw
def client():
    """The part of a picture inside the window's frame: x, y, width, height."""
    h,_,_,(l,t,*_)=main(); rc=W.RECT(); o=W.POINT(0,0); u.GetClientRect(h,C.byref(rc)); u.ClientToScreen(h,C.byref(o))
    return o.x-l,o.y-t,rc.right,rc.bottom
def player(folder):
    """What a capture lacks here: controls.png, with its transparency, and frame.png, the video."""
    made=os.path.join(WORK,"data","picture"); frame=os.path.join(made,"frame.png")
    if os.path.exists(frame): os.remove(frame)
    u.PostMessageW(main()[0],0x8000+78,0,0); end=time.time()+20
    while not os.path.exists(frame):
        if time.time()>end: sys.exit("No picture of the player after 20 seconds: is a video open, in a Debug build?")
        time.sleep(.1)
    os.makedirs(folder,exist_ok=True)
    for n in ("controls.png","frame.png"): os.replace(os.path.join(made,n),os.path.join(folder,n))
def shot(out):
    l,t,r,b=main()[3]; X,Y=r-l,b-t
    all_=bytearray(X*Y*4)
    for n,(h,_,_,(wl,wt,wr,wb)) in enumerate(windows()[::-1]):
        w,q=wr-wl,wb-wt
        if w<5 or q<5: continue
        px=grab(h,w,q); ox,oy=wl-l,wt-t; x0,x1=max(0,-ox),min(w,X-ox)
        for y in range(max(0,-oy),min(q,Y-oy)):
            row=px[(y*w+x0)*4:(y*w+max(x0,x1))*4]; o=((y+oy)*X+ox+x0)*4
            if n==0: all_[o:o+len(row)]=row; continue
            for i in range(0,len(row),4): # the see-through parts of the controls' window
                if row[i+3]>200 or row[i]+row[i+1]+row[i+2]>20: all_[o+i:o+i+4]=row[i:i+4]
    subprocess.run(["ffmpeg","-hide_banner","-loglevel","error","-y","-f","rawvideo","-pix_fmt","bgr0","-s",f"{X}x{Y}","-i","-",out],input=bytes(all_),check=True)

# ---- The app ----
class SI(C.Structure): _fields_=[("cb",W.DWORD),("r",W.LPWSTR),("desktop",W.LPWSTR),("title",W.LPWSTR)]+[(f"n{i}",W.DWORD) for i in range(8)]+[("show",W.WORD),("n",W.WORD)]+[(f"p{i}",H) for i in range(4)]
class PI(C.Structure): _fields_=[("process",W.HANDLE),("thread",W.HANDLE),("pid",W.DWORD),("tid",W.DWORD)]
def running():
    """The handle of the app this script started, while it runs. By its start time too: Windows gives a process id out again."""
    try: pid,born=json.load(open(STATE))
    except FileNotFoundError: return None,None
    h=k32.OpenProcess(0x101001,False,pid) # terminate, query, wait
    return (h,pid) if h and k32.WaitForSingleObject(h,0)==0x102 and start_time(h)==born else (None,None)
def start_time(h):
    t=[C.c_ulonglong() for _ in range(4)]; k32.GetProcessTimes(h,*map(C.byref,t)); return t[0].value
def start(configuration):
    global PID
    if running()[0]: sys.exit("Already running: use it, or stop it first")
    exe=os.path.join(CHECKOUT,"src","Matinee.App","bin",configuration,"net10.0","Matinee.exe"); data=os.path.join(WORK,"data")
    if not os.path.exists(exe): sys.exit(f"No build at {exe}")
    if not os.path.exists(os.path.join(data,"profiles.json")): sys.exit(f"No data in {data}: start server.py first")
    si=SI(cb=C.sizeof(SI),desktop=DESKTOP); pi=PI(); os.environ["MATINEE_DATA_DIR"]=data
    # The user's own controllers are theirs.
    for off in ("SDL_XINPUT_ENABLED","SDL_DIRECTINPUT_ENABLED","SDL_JOYSTICK_HIDAPI","SDL_JOYSTICK_RAWINPUT","SDL_JOYSTICK_WGI","SDL_JOYSTICK_GAMEINPUT"): os.environ[off]="0"
    if not k32.CreateProcessW(exe,None,None,None,False,0,None,os.path.dirname(exe),C.byref(si),C.byref(pi)): sys.exit("Couldn't start it")
    PID=pi.pid; json.dump([PID,start_time(pi.process)],open(STATE,"w"))
    end=time.time()+30
    while not any(w[1] and not w[2] for w in windows()):
        if time.time()>end: sys.exit("No window after 30 seconds")
        time.sleep(.2)
    time.sleep(3); print("process",PID) # the first page
def stop():
    h,_=running()
    if h: k32.TerminateProcess(h,0); k32.WaitForSingleObject(h,5000)

if __name__=="__main__":
    if len(sys.argv)<3: sys.exit(__doc__)
    WORK=os.path.abspath(sys.argv[1]); STATE=os.path.join(WORK,"app.json"); CHECKOUT=os.path.abspath(os.path.join(__file__,*[".."]*5))
    DESKTOP=f"Matinee-{zlib.crc32(WORK.lower().encode()):x}"
    u.CreateDesktopW.restype=H; u.CreateDesktopW.argtypes=[C.c_wchar_p,H,H,W.DWORD,W.DWORD,H]; u.SetThreadDesktop.argtypes=[H]
    k32.OpenProcess.restype=W.HANDLE; k32.GetProcessTimes.argtypes=[W.HANDLE]+[H]*4
    k32.WaitForSingleObject.argtypes=k32.TerminateProcess.argtypes=[W.HANDLE,W.DWORD]
    u.CreateWindowExW.restype=u.GetActiveWindow.restype=W.HWND; u.CreateWindowExW.argtypes=[W.DWORD,W.LPCWSTR,W.LPCWSTR,W.DWORD]+[C.c_int]*4+[H]*4
    u.SetActiveWindow.argtypes=u.DestroyWindow.argtypes=[W.HWND]
    if not u.SetThreadDesktop(u.CreateDesktopW(DESKTOP,None,None,0,0x10000000,None)): sys.exit("Couldn't use a desktop of its own; nothing was sent")
    PID=running()[1]
    pos=lambda v: map(float,v.split(","))
    for step in sys.argv[2:]:
        c,_,v=step.partition(":")
        if c=="start": start(v or "Debug"); continue
        if c=="stop": stop(); PID=None; continue
        if c=="wait": time.sleep(float(v)); continue
        if not PID: sys.exit("The app isn't running: start it first")
        if c=="key": key(v); time.sleep(.25)
        elif c=="hold": name,s=v.split(","); key(name,float(s)); time.sleep(.25)
        elif c=="pad": pad(v); time.sleep(.25)
        elif c=="padtype": padtype(v); time.sleep(.2)
        elif c=="padhold": name,s=v.split(","); pad(name,float(s)); time.sleep(.25)
        elif c=="type":
            for ch in v: u.PostMessageW(main()[0],0x102,ord(ch),1)
            time.sleep(.25)
        elif c in ("click","move"): mouse(*pos(v),c=="click"); time.sleep(.25)
        elif c=="hover": u.PostMessageW(main()[0],0x8000+78,1,int(float(v)*1000)); time.sleep(.25)
        elif c=="player": player(v)
        elif c=="client": print(*client())
        elif c=="shot": shot(v)
        elif c=="size": x,y=map(int,v.split(",")); u.SetWindowPos(main()[0],0,60,60,x,y,0x14); time.sleep(.3)
        elif c=="away": away(float(v or 1))
        elif c=="windows": print(*windows(),sep="\n")
        else: sys.exit(f"Unknown step {step}")
