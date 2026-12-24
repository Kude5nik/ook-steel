from PIL import Image, ImageDraw, ImageFont
import math
S=384; k=S/96
INK=(25,32,45)
# palette of the subtype cards (Pavel 2026-12-23): light grey column, darker grey beam, dark ribs, red plates
COLF=(176,180,186); COLW=(222,225,229)    # column flange / web
BMF=(112,116,123); BMW=(168,172,179)      # beam flange / web
RIB=(62,65,72)                           # column stiffeners
PLT=(224,67,56)                          # plates, stiffeners, seat
BOLT=(25,32,45)
GRN=(40,150,80); YEL=(245,190,20); RED=(210,45,45)
PAPER=(255,255,255); GREY=(215,220,228)
FB=ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf',int(22*k))
def c(v): return [x*k for x in v]
def new(): im=Image.new('RGBA',(S,S),(0,0,0,0)); return im, ImageDraw.Draw(im)
def R(d,box,fill,w=3): d.rectangle(c(box),fill=fill,outline=INK if w else None,width=int(w*k))
def P(d,pts,fill,w=3): d.polygon([(x*k,y*k) for x,y in pts],fill=fill,outline=INK if w else None,width=int(w*k) if w else 0)
def O(d,cx,cy,r,fill,w=3): d.ellipse(c([cx-r,cy-r,cx+r,cy+r]),fill=fill,outline=INK,width=int(w*k))
def L(d,pts,fill=INK,w=5): d.line([(x*k,y*k) for x,y in pts],fill=fill,width=int(w*k),joint='curve')
def save(im,name): im.resize((96,96),Image.LANCZOS).save(f'/tmp/icons2/{name}.png')
def node(d, s=1.0, ox=0, oy=0):
    T=lambda x,y:(ox+x*s,oy+y*s)
    def r(x0,y0,x1,y1,f,w=3): P(d,[T(x0,y0),T(x1,y0),T(x1,y1),T(x0,y1)],f,w*s if w else 0)
    # column: flanges + web
    r(14,2,30,94,COLW); r(4,2,14,94,COLF); r(30,2,40,94,COLF)
    # stiffeners in the column at beam flange levels
    r(14,22,30,29,RIB,2.5); r(14,58,30,65,RIB,2.5)
    # beam: web + flanges
    r(40,29,94,58,BMW); r(40,22,94,29,BMF); r(40,58,94,65,BMF)
    # end plate, seat: plate + triangular stiffener
    r(40,14,51,65,PLT,2.5)
    r(40,65,72,72,PLT,2.5); P(d,[T(40,72),T(66,72),T(40,94)],PLT,2.5*s)
def node_sm(d,ox,oy,s): node(d,s,ox,oy)

# 1 Beam to column
im,d=new(); node(d); save(im,'beam-to-column')
# 2 Edit: node + pencil
im,d=new(); node(d)
ang=math.radians(-45)
rot=lambda pts,cx,cy:[(cx+x*math.cos(ang)-y*math.sin(ang), cy+x*math.sin(ang)+y*math.cos(ang)) for x,y in pts]
cx,cy=64,62
P(d,rot([(-47,-14),(26,-14),(45,0),(26,14),(-47,14)],cx,cy),(255,255,255),0)   # white rim: the pencil stands out from the node
P(d,rot([(-34,-10),(22,-10),(22,10),(-34,10)],cx,cy),(70,74,82))
P(d,rot([(-34,-3.5),(22,-3.5),(22,3.5),(-34,3.5)],cx,cy),(128,133,142),0)
P(d,rot([(22,-10),(38,0),(22,10)],cx,cy),(238,226,208))
P(d,rot([(30,-5),(38,0),(30,5)],cx,cy),INK,1)
P(d,rot([(-44,-10),(-34,-10),(-34,10),(-44,10)],cx,cy),PLT)
save(im,'edit-connection')
# 2B Select node: the whole node in a selection frame, with the mouse pointer
SEL=(31,111,197)
im,d=new(); node_sm(d,12,10,0.74)
for a0,a1 in ((4,20),(30,46),(56,72)):
    for y in (4,86): L(d,[(a0,y),(a1,y)],SEL,4)
    for x in (4,86): L(d,[(x,a0),(x,a1)],SEL,4)
for x in (4,86):
    for y in (4,86): R(d,[x-4,y-4,x+4,y+4],SEL,0)
P(d,[(50,42),(50,88),(61,78),(68,94),(78,90),(71,74),(86,73)],(255,255,255),3.5)
save(im,'select-node')
# 3 Update welds: T-joint, one big weld centred, refresh arrow
im,d=new()
R(d,[2,62,94,80],GREY); R(d,[22,6,38,62],GREY)          # plates, weld fills the middle
P(d,[(38,62),(76,62),(38,24)],PLT,3.5)
d.arc(c([56,4,90,38]),200,120+360-0,fill=INK,width=int(7*k))
P(d,[(52,14),(64,22),(54,30)],INK,1)
save(im,'update-welds')
# 4 Status: traffic light only
im,d=new()
R(d,[26,2,70,94],(55,62,75),3)
for y,cl in ((18,RED),(48,YEL),(78,GRN)): O(d,48,y,13,cl,3)
save(im,'connection-status')
# 5 Node views A: section mark (cut line with arrows and letter) through the node
im,d=new(); node(d,0.82,2,8)
L(d,[(60,4),(60,92)],PLT,4)
for y in (8,88):
    P(d,[(60,y-6),(78,y),(60,y+6)],PLT,0)
d.text((c([66])[0],c([30])[0]),'A',font=FB,fill=INK)
save(im,'views-a')
# 5B: sheet with three frames: front, top, 3D
im,d=new()
R(d,[2,8,94,88],PAPER,3)
R(d,[8,14,46,50],(240,244,250),2); node_sm(d,10,15,0.36)
R(d,[50,14,88,50],(240,244,250),2); node_sm(d,52,15,0.36)
R(d,[8,54,88,82],(240,244,250),2)
d.text((c([34])[0],c([55])[0]),'3D',font=FB,fill=INK)
save(im,'views-b')
# 5C: magnifier over the node
im,d=new(); node(d)
O(d,52,44,26,(255,255,255,90),6); 
L(d,[(70,63),(90,84)],INK,11)
save(im,'views-c')
# 5D Dimensions: plate with bolts and a dimension line with ticks
im,d=new()
R(d,[14,46,82,92],PLT,3.5)
for x in (31,65): O(d,x,69,7.5,(255,255,255),4)
for x in (14,82): L(d,[(x,42),(x,8)],INK,4)
L(d,[(4,22),(92,22)],INK,5)
for x in (14,82): L(d,[(x-8,30),(x+8,14)],INK,7)
save(im,'dimensions')
# 5E Dimension type: list of dimension lines, the chosen one red
im,d=new()
for y,cl in ((20,PLT),(48,INK),(76,INK)):
    L(d,[(8,y),(88,y)],cl,6)
    for x in (20,76): L(d,[(x-8,y+9),(x+8,y-9)],cl,8)
save(im,'dimension-type')
# 6 Templates A: stacked cards, node on front
im,d=new()
R(d,[26,2,94,62],(235,238,245),3); R(d,[14,14,82,76],(235,238,245),3); R(d,[2,26,70,90],PAPER,3)
node_sm(d,6,28,0.64)
save(im,'tpl-a')
# 6B: one node -> many (arrow to three small nodes)
im,d=new()
node_sm(d,0,20,0.5)
L(d,[(50,46),(62,46)],INK,5); P(d,[(60,38),(70,46),(60,54)],INK,1)
for y in (2,34,66): node_sm(d,72,y,0.26)
save(im,'tpl-b')
# 6C: folder with node card
im,d=new()
P(d,[(2,18),(34,18),(42,26),(94,26),(94,90),(2,90)],(245,200,90),3)
R(d,[14,34,82,84],PAPER,3); node_sm(d,22,36,0.5)
save(im,'tpl-c')

