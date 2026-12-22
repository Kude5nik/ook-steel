from PIL import Image, ImageDraw
import math, os
S=384; k=S/96
INK=(31,45,61); COL=(168,200,232); BEAM=(196,178,226); PL=(243,185,189); RED=(192,39,45); BOLT=(32,70,130)
GRN=(46,139,87); YEL=(240,180,30); WHITE=(255,255,255); GREY=(225,229,235)
def c(v): return [x*k for x in v]
def new(): im=Image.new('RGBA',(S,S),(0,0,0,0)); return im, ImageDraw.Draw(im)
def R(d,box,fill,w=4): d.rectangle(c(box),fill=fill,outline=INK,width=int(w*k))
def P(d,pts,fill,w=4): d.polygon([(x*k,y*k) for x,y in pts],fill=fill,outline=INK,width=int(w*k))
def O(d,cx,cy,r,fill,w=3): d.ellipse(c([cx-r,cy-r,cx+r,cy+r]),fill=fill,outline=INK,width=int(w*k))
def L(d,pts,fill=INK,w=6): d.line([(x*k,y*k) for x,y in pts],fill=fill,width=int(w*k),joint='curve')
def column(d,x0=6,x1=34,y0=4,y1=92):
    R(d,[x0,y0,x1,y1],COL)
    L(d,[(x0+7,y0+2),(x0+7,y1-2)],INK,3); L(d,[(x1-7,y0+2),(x1-7,y1-2)],INK,3)
def beam(d,x0,x1,y0,y1):
    R(d,[x0,y0,x1,y1],BEAM)
    L(d,[(x0+2,y0+8),(x1-2,y0+8)],INK,3); L(d,[(x0+2,y1-8),(x1-2,y1-8)],INK,3)
def node(d,full=True):
    column(d)
    beam(d,44,92,24,72)
    R(d,[34,14,44,82],PL)            # end plate
    for y in (24,48,72): O(d,39,y,4.5,BOLT,2)
def save(im,name):
    im.resize((96,96),Image.LANCZOS).save(f'/tmp/icons/{name}.png')

# 1 Beam to Column
im,d=new(); node(d); save(im,'beam-to-column')

# 2 Edit connection: node + big pencil
im,d=new(); node(d)
ang=math.radians(-45); 
def rot(pts,cx,cy):
    return [(cx+x*math.cos(ang)-y*math.sin(ang), cy+x*math.sin(ang)+y*math.cos(ang)) for x,y in pts]
cx,cy=62,62
P(d,rot([(-34,-9),(22,-9),(22,9),(-34,9)],cx,cy),(250,200,80))
P(d,rot([(22,-9),(36,0),(22,9)],cx,cy),(240,220,190))
P(d,rot([(31,-3.2),(36,0),(31,3.2)],cx,cy),INK,1)
P(d,rot([(-42,-9),(-34,-9),(-34,9),(-42,9)],cx,cy),RED)
save(im,'edit-connection')

# 3 Connection Manager: three rows (template cards)
im,d=new()
for i,y in enumerate((4,35,66)):
    R(d,[4,y,30,y+26],PL); O(d,17,y+13,5,BOLT,2)
    R(d,[38,y+6,92,y+20],INK if i==0 else (90,104,122),0)
save(im,'connection-manager')

# 4 Status: node + three big lights
im,d=new(); column(d,4,26,4,92); beam(d,26,62,30,66)
R(d,[60,4,94,92],(60,70,85))
for y,cl in ((19,RED),(48,YEL),(77,GRN)): O(d,77,y,12,cl,3)
save(im,'connection-status')

# 5 Node views: cube, front face pink, section arrow
im,d=new()
f=[(8,34),(62,34),(62,88),(8,88)]; t=[(8,34),(34,10),(88,10),(62,34)]; r=[(62,34),(88,10),(88,64),(62,88)]
P(d,t,GREY); P(d,r,(200,208,220)); P(d,f,PL)
O(d,24,58,5,BOLT,2); O(d,46,58,5,BOLT,2); O(d,24,72,0.01,None,0)
save(im,'node-views')

# 6 Update welds: two plates, weld triangle, ticks, refresh arrow
im,d=new()
R(d,[4,52,92,66],PL); R(d,[30,10,44,52],PL)
P(d,[(44,52),(60,52),(44,36)],RED,3)
for x in range(52,92,9): L(d,[(x,70),(x,88)],RED,5)
# refresh arc
d.arc(c([2,6,30,34]),40,330,fill=INK,width=int(6*k))
P(d,[(24,4),(34,12),(22,18)],INK,1)
save(im,'update-welds')
