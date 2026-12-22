import re,glob,sys,os
src=sys.argv[1]; out=[]
for f in sorted(glob.glob(src+'/Ook.Steel.BeamColumn/*.cs')):
    s=open(f,encoding='utf-8').read()
    for m in re.finditer(r'class (\w+)[^{]*\{(.*?)\n    \}',s,re.S):
        cls,body=m.group(1),m.group(2)
        pm=re.search(r'Sketch Preview =>(.*?);',body,re.S)
        tm=re.search(r'string Title => "([^"]+)"',body)
        if pm and not re.match(r'\s*(Draw\(|Inner\.)',pm.group(1)): out.append((cls,tm.group(1) if tm else cls,pm.group(1).strip()))
with open('Previews.g.cs','w',encoding='utf-8') as w:
    w.write('using Ook.Steel.Core.UI;\nusing Ook.Steel.BeamColumn;\nstatic class Previews { public static (string,string,Sketch)[] All => new (string,string,Sketch)[] {\n')
    for c,t,e in out: w.write(f'  ("{c}","{t}",{e}),\n')
    w.write('  ("Legend1","Round tube column (colour sample)",Sketch.RoundTubeBeam(120)),\n  ("Legend2","Square tube column (colour sample)",Sketch.SquareTubeBeam(120)),\n')
    w.write('};}\n')
print(len(out))
