# Texts of the code that stay partly English in a language (own lines have " << "): python3 tools/untranslated.py de
import re,sys,glob,os,itertools
ROOT=os.path.dirname(os.path.dirname(os.path.abspath(__file__))); sys.path.insert(0,os.path.join(ROOT,'tools')); import check_lang as C
code=sys.argv[1]; m,_=C.load(code)
rx=re.compile(r'(?<![^\W_])('+'|'.join(re.escape(k) for k in sorted((k for k in m if len(k)>1),key=len,reverse=True))+r')(?![^\W_])')
def lit(src,i):
    # parse literal at i -> (list of parts, end). part: str or list of alternatives
    mm=re.match(r'(\$@|@\$|\$|@)?"',src[i:i+3]); pre=mm.group(1) or ''; i+=mm.end(); out=['']; interp='$' in pre; verb='@' in pre
    while i<len(src):
        c=src[i]
        if verb and src.startswith('""',i): out.append('"'); i+=2; continue
        if c=='"': return out,i+1
        if c=='\\' and not verb: out.append({'n':'\n'}.get(src[i+1],src[i+1])); i+=2; continue
        if interp and src.startswith('{{',i): out.append('{'); i+=2; continue
        if interp and c=='{':
            i+=1; d=1; alts=[]
            while d:
                if src[i]=='"' or src[i] in '$@' and src[i+1] in '"$@': p,i=lit(src,i); alts.append(p); continue
                if src[i]=="'": i+=4 if src[i+1]=='\\' else 3; continue
                d+={'{':1,'}':-1}.get(src[i],0); i+=1
            e=[x for a in alts for x in exp(a)]
            out.append(e if e and '?' else ['7']); continue
        out.append(c); i+=1
def exp(parts):
    r=['']
    for p in parts:
        r=[a+b for a in r for b in ([p] if isinstance(p,str) else p)][:64]
    return r
seen=set()
for f in sorted(glob.glob(ROOT+'/src/**/*.cs',recursive=True)):
    b=os.path.basename(f)
    if '/obj/' in f or any(d in b for d in C.DEV) or b in('Sketch.cs','Plain.cs','NodeViewsShot.cs','SchedulesTest.cs','NamesTest.cs','FixTest.cs','JointTest.cs') or 'Families' in f: continue
    src=open(f,encoding='utf-8-sig').read(); i=0
    while i<len(src):
        if src.startswith('//',i): i=src.find('\n',i); 
        if i<0: break
        if src[i]=="'": i+=4 if src[i+1]=='\\' else 3; continue
        if src[i]=='"' or src[i] in '$@' and src[i+1:i+2] in ('"','$','@') and re.match(r'(\$@|@\$|\$|@)"',src[i:i+3]):
            before=src[max(0,i-80):i]
            p,j=lit(src,i)
            if any(isinstance(x,list) for x in p) and 'Log.Write' not in src[src.rfind('\n',0,i):i]:
                for t in exp(p):
                    if t in m: continue
                    left=rx.sub('',t); w=[x for x in re.findall(r'[A-Za-z]{4,}',left) if x not in C.OK]
                    if w and t not in seen: seen.add(t); print(b,src.count('\n',0,i)+1,t,'<<',' '.join(w))
            i=j; continue
        i+=1
