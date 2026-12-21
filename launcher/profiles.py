from pathlib import Path
import json,os,subprocess,sys,time,threading,queue,hashlib,re
from concurrent.futures import ThreadPoolExecutor
ROOT = Path.home()/'.chatgpt-switcher'
HOMES = {'A':Path.home()/'.codex','B':ROOT/'B'/'home'}

def read_account(exe,home,show):
    env={k:v for k,v in os.environ.items() if not k.upper().startswith(('CODEX_','OPENAI_','CHATGPT_','ELECTRON_','NODE_OPTIONS'))}
    env['CODEX_HOME']=str(home)
    p=subprocess.Popen([exe,'app-server','--stdio','-c','analytics.enabled=false','-c','feedback.enabled=false'],
            cwd=ROOT,env=env,stdin=subprocess.PIPE,stdout=subprocess.PIPE,
            stderr=subprocess.DEVNULL,creationflags=subprocess.CREATE_NO_WINDOW)
    responses=queue.Queue()
    def pump():
        try:
            for line in p.stdout:
                obj=json.loads(line)
                if 'id' in obj and 'method' not in obj:
                    responses.put(obj)
        finally:
            responses.put(None)
    reader=threading.Thread(target=pump,daemon=True)
    reader.start()
    end=time.monotonic()+10
    def send(method,i=None,params=None):
        msg=dict(method=method)
        if i: msg['id']=i
        if params is not None: msg['params']=params
        p.stdin.write(json.dumps(msg).encode()+b'\n')
        p.stdin.flush()
        if i:
            res=responses.get(timeout=max(0,end-time.monotonic()))
            if not res or res['id']!=i or 'result' not in res: raise ValueError(method)
            return res['result']
    try:
        send('initialize',1,dict(clientInfo=dict(name='local_profile_viewer',version='1.0'),capabilities=dict(experimentalApi=True)))
        send('initialized')
        account=send('account/read',2,dict(refreshToken=False))['account']
        if not account or not account.get('email'):
            show(None,None)
            return
        show(account,None)
        limits=send('account/rateLimits/read',3)
        if send('account/read',4,dict(refreshToken=False))['account']!=account:
            show(None,None)
            return
        show(account,limits)
    finally:
        try: p.stdin.close()
        except OSError: pass
        try: p.wait(3)
        except subprocess.TimeoutExpired:
            p.terminate()  # Only this private short-lived stdio reader, never a Desktop or existing process.
            p.wait(2)
        reader.join(1)
        p.stdout.close()

def pool_data(result):
    entry=(result.get('rateLimitsByLimitId') or {}).get('codex') or result.get('rateLimits') or {}
    return entry if entry.get('limitId') in (None,'codex') else {}

def details(account,result):
    entry=pool_data(result or {})
    plan=str(account.get('planType') or entry.get('planType') or '')
    plan=plan.replace('_',' ').title() if re.fullmatch('[a-zA-Z0-9_ -]{1,28}',plan) else ''
    credits=entry.get('credits') or {}
    balance=str(credits.get('balance',''))
    if credits.get('unlimited') is True:
        balance='∞'
    elif not re.fullmatch(r'[0-9]{1,15}(?:\.[0-9]{1,8})?',balance):
        balance=''
    return dict(plan=plan,credits=balance)

def windows(result):
    entry=pool_data(result)
    rows=[]
    for slot,key in enumerate(('primary','secondary')):
        win=entry.get(key) or {}
        used,mins,reset=(win.get(k) for k in ('usedPercent','windowDurationMins','resetsAt'))
        if (type(used) in (int,float) and 0<=used<=100 and type(mins)==int and mins>0
                and type(reset)==int and time.time()<reset<4102444800):
            rows.append(dict(minutes=mins,left=100-used,reset=reset,slot=slot))
    return rows

output_lock=threading.Lock()

def stamp(profile):
    try:
        st=(HOMES[profile]/'auth.json').stat()
        return [st.st_mtime_ns,st.st_size,st.st_ino]
    except OSError: return None

def fetch(exe,profile):
    cache=ROOT/('display-'+profile+'.json')
    before=stamp(profile)
    def display(account,result):
        item=dict(id=profile,email='',name='',key='',windows=[],status='signedout')
        if account:
            email=account['email'].strip()
            if len(email)>254 or '@' not in email or not email.isprintable(): raise ValueError()
            key=hashlib.sha256(email.casefold().encode()).hexdigest()
            try:
                name=(ROOT/'profiles'/(key+'.txt')).read_text('utf-8').strip()[:80]
                if not name.isprintable(): name=''
            except (OSError,UnicodeError): name=''
            item.update(email=email,key=key,name=name or email.split('@')[0],status='loading',**details(account,result))
            if result is not None:
                rows=windows(result)
                item.update(windows=rows,status='ready' if rows else 'error')
                item['updated']=int(time.time())
        emit(item)
        if item['status']=='ready' and before and before==stamp(profile):
            temp=cache.with_suffix('.'+str(os.getpid())+'.tmp')
            try:
                with temp.open('x',encoding='ascii') as f:
                    json.dump(dict(stamp=before,item=item),f)
                os.replace(temp,cache)
            except OSError: pass
    def emit(obj):
        with output_lock:
            print(json.dumps(obj),flush=True)
    try:
        if before:
            saved=json.loads(cache.read_text('ascii'))
            if saved['stamp']==before and saved['item']['id']==profile:
                item=saved['item']
                item['status']='cached'
                emit(item)
    except (OSError,ValueError,KeyError,TypeError): pass
    try:
        read_account(exe,HOMES[profile],display)
    except Exception:
        emit(dict(id=profile,status='error'))

if __name__=='__main__':
    # The helper returns display data only over the picker's private stdout pipe.
    if sys.stdout.isatty() or len(sys.argv)!=2: sys.exit(2)
    exe=Path(sys.argv[1]).resolve(strict=True)
    if (exe.name.lower()!='codex.exe' or not exe.parents[2].name.startswith('OpenAI.Codex_')
            or not exe.parents[2].name.endswith('__2p2nqsd0c76g0')): sys.exit(2)
    with ThreadPoolExecutor(2) as pool:
        list(pool.map(lambda profile: fetch(exe,profile),HOMES))
