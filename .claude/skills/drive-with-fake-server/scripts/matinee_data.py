"""Writes a Matinee data folder that is already signed in, as Matinee would (ProfileStore, DpapiSecretStore, SettingsStore)."""
import ctypes,json,os

class Blob(ctypes.Structure): _fields_=[("n",ctypes.c_uint),("p",ctypes.c_char_p)]
def protect(text):
    raw=text.encode(); out=Blob(); entropy=Blob(10,b"Matinee.v1")
    if not ctypes.windll.crypt32.CryptProtectData(ctypes.byref(Blob(len(raw),raw)),None,ctypes.byref(entropy),None,None,1,ctypes.byref(out)):
        raise OSError("CryptProtectData failed")
    return ctypes.string_at(ctypes.c_void_p.from_buffer(out,Blob.p.offset),out.n)

def write(folder,token,server,profiles,settings=None):
    """server: serverId, serverName, serverUri, userId and userName. profiles: (name, colour) of each, the first one last used."""
    secrets=os.path.join(folder,"secrets"); os.makedirs(secrets,exist_ok=True); made=[]
    for i,(name,color) in enumerate(profiles):
        pid,aid,sid,dev=(f"{c}{i:x}"*16 for c in "abcd")
        with open(os.path.join(secrets,sid+".bin"),"wb") as f: f.write(protect(token))
        account=dict(id=aid,serverType="jellyfin",signInId=sid,deviceId=dev,lastUsed="2026-01-01T00:00:00+00:00",**server)
        made.append(dict(id=pid,name=name,lastAccountId=aid,color=color,accounts=[account]))
    with open(os.path.join(folder,"profiles.json"),"w",encoding="utf-8") as f: json.dump(dict(version=1,lastProfileId=made[0]["id"],profiles=made),f,indent=2)
    with open(os.path.join(folder,"settings.json"),"w",encoding="utf-8") as f: json.dump(settings or {},f)
