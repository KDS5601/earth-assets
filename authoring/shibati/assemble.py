"""Build an exterior-only detailed GLB from assembly.json, in a fresh Blender process."""
import bpy, math, random, json, os, sys, time
from pathlib import Path
from mathutils import Vector, Matrix
from math import sin, cos, pi, atan2, sqrt, radians
from collections import defaultdict
if not bpy.app.background or bpy.data.filepath:
    raise RuntimeError('Run in a fresh background process')
bpy.ops.wm.read_factory_settings(use_empty=True)
BASE=Path(__file__).resolve().parent
D=json.loads((BASE/'assembly.json').read_text(encoding='utf8'))
S=bpy.context.scene
S.unit_settings.system='METRIC'
S.unit_settings.scale_length=1
args=sys.argv[sys.argv.index('--')+1:] if '--' in sys.argv else []
rng=random.Random(1846)
t0=time.time()

# A small architectural palette. No photograph, bitmap logo or camera file is embedded.
palette={
 'basalt':'544f4a','step':'a99e8e','stone':'8a8882','stoneLight':'bcb8aa',
 'slab0':'afa696','slab1':'b4ab9f','slab2':'c2baad','slab3':'c9c0b1','slab4':'9e9588',
 'brick':'787772','grout':'686662','brickLight':'99978f','plaster':'e2d6ba','lime':'efe2ce',
 'beam':'402b24','wood':'654432','umber':'805739','honey':'ae7242','oak':'986741',
 'slat':'533426','tile':'495059','tile2':'3e434a','tile3':'55585d','ridge':'666868','shadow':'292729',
 'ink':'242327','glass':'26343a','glassLight':'4a5c5d','screen':'ac9a7e',
 'red':'bc2923','vermilion':'dd3025','scarlet':'bd121a','wine':'81221a','gold':'d59a42',
 'ivory':'f5edd4','bronze':'af8551','lamp':'ffe3a2','amber':'f1a738','awning':'548356','teal':'398a88',
 'bark':'554030','leaves0':'275035','leaves1':'42652f','leaves2':'75933f',
 'leaves3':'3e703e','leaves4':'618646','leaves5':'91aa52',
 'rock':'9f8974','rock0':'806e5f','rock1':'8a7768','rock2':'a58d76','rock3':'ac957f','rock4':'987f68','soil':'74624d',
 'base':'393e42','ground':'d0cbc0','paper':'eed69b','terracotta':'b36237'}
def rgba(h):
    return tuple(((int(h[i:i+2],16)/255+0.055)/1.055)**2.4 for i in (0,2,4))+(1,)
materials={}
for k,v in palette.items():
    m=bpy.data.materials.new(k)
    if not m.use_nodes:m.use_nodes=True
    p=next(x for x in m.node_tree.nodes if x.type=='BSDF_PRINCIPLED')
    color=rgba(v)
    p.inputs['Base Color'].default_value=color
    p.inputs['Roughness'].default_value=.43 if k in ['gold','glass','glassLight','bronze'] else .82
    if k in ('gold','bronze'):p.inputs['Metallic'].default_value=.37
    if k in ('lamp','amber','scarlet','vermilion','red'):
        p.inputs['Emission Color'].default_value=color
        p.inputs['Emission Strength'].default_value={'lamp':3.4,'amber':1.2}.get(k,.054)
    m.diffuse_color=color
    materials[k]=m

# Batch by architectural element so an importer can select each element independently.
groups=defaultdict(lambda:[[],[],[],[]])
group=''; ref=(0,0,1,0)
def frame(x=0,y=0,yaw=0):
    global ref
    ref=(x,y,cos(radians(yaw)),sin(radians(yaw)))
def place(p):
    x,y,z=p
    a,b,c,s=ref
    return (a+c*x-s*y,b+s*x+c*y,z)
def geo(v,f,m,smooth=False):
    verts,faces,colors,normals=groups[group]
    n=len(verts);verts.extend(place(p) for p in v)
    faces.extend(tuple(n+i for i in t) for t in f)
    colors.extend([m]*len(f) if isinstance(m,str) else m)
    normals.extend([smooth]*len(f))
boxfaces=[(0,3,2,1),(4,5,6,7),(0,1,5,4),(1,2,6,5),(2,3,7,6),(3,0,4,7)]
def B(x,y,z,w,d,h,m,yaw=0):
    c,s=cos(radians(yaw)),sin(radians(yaw))
    corners=[(x+c*u-s*v,y+s*u+c*v) for u,v in ((-w/2,-d/2),(w/2,-d/2),(w/2,d/2),(-w/2,d/2))]
    geo([(xx,yy,zz) for zz in (z-h/2,z+h/2) for xx,yy in corners],boxfaces,m)
def bar(a,b,w,m,n=8,r2=None):
    a,b=Vector(a),Vector(b)
    vec=(b-a).normalized()
    if vec.length<.5:return
    t=Vector((0,0,1)) if abs(vec.z)<.9 else Vector((0,1,0))
    u=vec.cross(t).normalized()
    v=vec.cross(u)
    circle=[u*cos(2*pi*i/n)+v*sin(2*pi*i/n) for i in range(n)]
    vs=[a+p*w for p in circle]+[b+p*(w if r2 is None else r2) for p in circle]
    fs=[(i,(i+1)%n,(i+1)%n+n,n+i) for i in range(n)]
    fs += [tuple(reversed(range(n))),tuple(range(n,2*n))]
    geo(vs,fs,m)
def ell(x,y,z,a,b,c,m,n=10,l=6,noise=0,smooth=True):
    vs=[(x,y,z-c)]
    for j in range(1,l):
        t=(j/l-.5)*pi
        for i in range(n):
            phi=2*pi*(i+.5*(j%2 if noise else 0))/n
            k=1+rng.uniform(-noise,noise) if noise else 1
            vs.append((x+a*cos(t)*cos(phi)*k,y+b*cos(t)*sin(phi)*k,z+c*sin(t)*k))
    end=len(vs);vs.append((x,y,z+c))
    fs=[]
    for i in range(n):
        h=(i+1)%n
        fs.append((0,1+h,1+i))
        for j in range(l-2):
            r=1+j*n;fs.append((r+i,r+h,r+h+n,r+i+n))
        fs.append((end,1+(l-2)*n+i,1+(l-2)*n+h))
    geo(vs,fs,m,smooth)
def wall(x,z,y,pts,depth,m):
    vs=[(x+u,y+d,z+v) for d in (-depth/2,depth/2) for u,v in pts]
    n=len(pts);fs=[tuple(range(n)),tuple(reversed(range(n,n*2)))]
    fs+=[(i,i+n,(i+1)%n+n,(i+1)%n) for i in range(n)]
    geo(vs,fs,m)
def arch(x,y,z,w,h,m='glass'):
    a=w/2; spring=z+h-a
    outline=[(-a,0),(a,0)]+[(a*cos(t*pi/18),h-a+a*sin(t*pi/18)) for t in range(19)]
    wall(x,z,y,outline,.10,m)
    for i in range(15):
        p=pi*(i+.018)/15;q=pi*(i+.982)/15
        r=a+.24 if i!=7 else a+.34
        pts=[(a*cos(p),a*sin(p)),(r*cos(p),r*sin(p)),(r*cos(q),r*sin(q)),(a*cos(q),a*sin(q))]
        wall(x,spring,y-.045,pts,.22,'stoneLight' if i%4!=2 else 'stone')
    for sign in (-1,1):
        B(x+sign*(a+.12),y-.05,(spring+z)*.5,.24,.22,spring-z,'stoneLight')
        B(x+sign*(a+.12),y-.06,spring,.42,.32,.15,'ivory')
    for f in (-.32,0,.32):
        B(x+w*f,y-.11,(spring+z)*.5,.06,.08,spring-z,'beam')
    B(x,y-.12,spring,w,.09,.1,'wood')
    for i in range(1,6):
        t=pi*i/6
        bar((x,y-.10,spring),(x+a*cos(t),y-.10,spring+a*sin(t)),.023,'wood',6)
def rail(x,y,z,w,h=.94,m='wood'):
    B(x,y,z+h,w,.13,.107,m)
    B(x,y,z+.18,w,.09,.09,m)
    n=max(1,round(w/.175))
    for i in range(n+1):
        size=.113 if i%6==0 else .06
        B(x-w*.5+w*i/n,y,z+h*.5,size,size,h,m)
def window(x,y,z,w,h,slats=5,m='beam'):
    B(x,y,z,w,.09,h,'glass')
    B(x-w*.14,y-.055,z+h*.1,w*.42,.035,h*.65,'glassLight')
    for i in range(slats+1):
        B(x+w*(i/slats-.5),y-.09,z,.064,.085,h+.08,m)
    for v in (-.5,.19,.39,.5):
        B(x,y-.10,z+v*h,w+.12,.11,.073,m)
    B(x,y-.14,z-h*.5-.08,w+.34,.25,.11,'stoneLight')
def brickwork(x,y,z,w,h):
    for j in range(int(h/.22)):
        for k in range(int(w/1.75)):
            u=rng.uniform(-w*.485,w*.485)
            B(x+u,y-.008,z+.22*j,.26+rng.random()*.14,.019,.14,rng.choice(['brickLight','grout','stone']))
def paving(x,y,z,w,d):
    n=max(1,round(w/1.1));wy=max(1,round(d/.64))
    for j in range(wy):
        for i in range(n):
            B(x+(i+.5-n/2)*w/n,y+(j+.5-wy/2)*d/wy,z+.016,w/n-.017,d/wy-.016,.045,'slab'+str(rng.randrange(5)))
def roof(x,y,z,span,run,rise,az):
    frame(x,y,az)
    half=span/2
    for side in [-1,1]:
        y0=side*(run/2-.61)
        wall(0,z,y0,[(-half+.44,-.08),(half-.44,-.08),(0,rise-.16)],.32,'brick')
        for j in [-1,1]:
            bar((0,y0+side*.17,z+rise-.12),(j*(half-.33),y0+side*.17,z-.14),.098,'beam',6)
    for side in [-1,1]:
        def pt(t,s):
            return (side*t*half,s,z+rise*(1-t)**1.25+.10*t**6+.125*t**3*(2*s/run)**8)
        for j in range(5):
            a,b=j/5,(j+1)/5
            vs=[pt(a,-run/2),pt(b,-run/2),pt(b,run/2),pt(a,run/2)]
            vs+= [(u,v,q-.145) for u,v,q in vs]
            geo(vs,boxfaces if side<0 else [f[::-1] for f in boxfaces],'tile2')
        n=max(12,round(run/.215))
        for j in range(n+1):
            s=run*(j/n-.5); col=rng.choice(['tile','tile2','tile3','tile'])
            # Half-round tile courses with an upturn at each roof edge.
            for k in range(4):
                bar(pt(k/4,s),pt((k+1)/4,s),.061,col,6)
        for k in range(1,max(3,int(half/.36))):
            t=k/max(3,int(half/.36))
            bar(pt(t,-run/2),pt(t,run/2),.023,'ridge',5)
        B(side*half,0,z-.005,.21,run+.13,.23,'beam')
        for g in [-1,1]:
            for k in range(4):
                bar(pt(k/4,g*run/2),pt((k+1)/4,g*run/2),.118,'ridge',7)
    B(0,0,z+rise+.048,.34,run+.36,.215,'ridge')
    for side in [-1,1]:
        bar((0,side*(run/2-.27),z+rise+.14),(0,side*(run/2+.31),z+rise+.42),.108,'tile2',7)
    frame()

texts=[]
def label(text,x,y,z,h,mat='ivory',length=None):
    texts.append((text,place((x,y,z)),atan2(ref[3],ref[2]),h,mat,length,group))
def lamp(x,y,z,s=1):
    ell(x,y,z,.274*s,.274*s,.236*s,'scarlet',16,10)
    # Fabric lobes, a dark cap, and a narrow hanging silk tassel.
    for n in range(8):
        w=pi*n/4
        def rib(t):
            return x+.275*s*cos(t)*cos(w),y+.275*s*cos(t)*sin(w),z+.237*s*sin(t)
        for i in range(6):
            bar(rib((i-3)*.37),rib((i-2)*.37),.0042*s,'vermilion',4)
    bar((x,y,z+.222*s),(x,y,z+.276*s),.119*s,'ink',12,.094*s)
    for v in [-1,1]:
        bar((x,y,z+v*.2*s),(x,y,z+v*.253*s),.108*s,'gold',10)
    bar((x,y,z-.24*s),(x,y,z-.385*s),.023*s,'gold',6,.042*s)
    bar((x,y,z-.38*s),(x,y,z-.59*s),.023*s,'wine',6,.035*s)
def lanterns(x,y,z,width,n,row):
    def height(t):return z-.64*4*t*(1-t)
    for i in range(n):
        a=i/n;b=(i+1)/n;t=(a+b)/2
        p=x+(2*t-1)*width
        bar((x+(2*a-1)*width,y,height(a)),(x+(2*b-1)*width,y,height(b)),.015,'ink',5)
        bar((p,y,height(t)),(p,y,height(t)-.30),.013,'gold',5)
        lamp(p,y,height(t)-.50,1+rng.uniform(-.065,.065))

exec(compile((BASE/'facades.py').read_text(encoding='utf8'),'facades.py','exec'))
for entry in D['plan']:
    group=entry['group']
    B(*(entry[key] for key in ('x','y','z','w','d','h','mat','yaw')))
ops={t.__name__:t for t in [roof,facade,endwall,paving,clock,sign,vent,stall,cliff,gallery,tree,rails,lanterns,street]}
for e in D['detail']:
    group=e['group'];frame()
    if e['type']=='sign':group='22_Marquee'
    if e['type']=='lanterns':group='23_Lanterns_%02d'%e['a'][-1]
    if e['type']=='roof' and group[:2] in ('03','04','05','06'):
        group+='-roof'
    if e['type']=='facade' and group[:2] in ('03','04','05'):group+='-front'
    if e['type']=='clock':group='24_Clock_facade'
    if e['type']=='cliff':group='25_Rockface'
    if e['type']=='gallery':group='26_Balustrade'
    if e['type']=='stall':group='27_Stall_%d'%(1+e['a'][-1])
    ops[e['type']](*e['a'])

# All text becomes polygon geometry. Use only short identifiers visible on site.
fontfile=next((p for p in [Path(os.getenv('SHIBATI_FONT','none')),Path('C:/Windows/Fonts/msyhbd.ttc'),Path('C:/Windows/Fonts/simsun.ttc')] if p.is_file()),None)
if not fontfile:raise FileNotFoundError('Set SHIBATI_FONT to a Chinese font')
font=bpy.data.fonts.load(str(fontfile))
for text,position,angle,h,mat,length,origin in texts:
    group=origin+'-type'
    curve=bpy.data.curves.new('label','FONT')
    curve.body=text;curve.font=font;curve.align_x='CENTER';curve.align_y='CENTER'
    curve.resolution_u=9 if origin in ('22_Marquee','30_Plaque','24_Clock_facade') else 4
    curve.extrude=.018 if origin=='22_Marquee' else .009
    curve.size=1
    ob=bpy.data.objects.new('temporary label',curve);S.collection.objects.link(ob)
    bpy.context.view_layer.update()
    me=ob.to_mesh()
    if len(me.vertices):
        lo,hi=Vector((1e6,1e6,1e6)),Vector((-1e6,-1e6,-1e6))
        for v in me.vertices:
            for i in (0,1,2):lo[i]=min(lo[i],v.co[i]);hi[i]=max(hi[i],v.co[i])
        center=(lo+hi)/2
        s=h/max(.01,hi.y-lo.y)
        transf=Matrix.Rotation(angle,3,'Z') @ Matrix.Rotation(pi/2,3,'X')
        geo([Vector(position)+transf@((v.co-center)*s) for v in me.vertices],[tuple(f.vertices) for f in me.polygons],mat)
    ob.to_mesh_clear()
    bpy.data.objects.remove(ob,do_unlink=True)
root=bpy.data.objects.new('Shibati • Lantern Court | study',None)
S.collection.objects.link(root)
root['anchorLatitude']=D['lat'];root['anchorLongitude']=D['lon'];root['unit']='m'
root['note']='Concept only. Estimated placement and heights. Not for navigation or survey.'
root['axis']='Local ENU converted to glTF X east, Y up, Z south'
root['estimatedViewBearing']=D['bearing']
for key,(points,faces,cols,smooth) in sorted(groups.items()):
    if not faces:continue
    me=bpy.data.meshes.new(key);me.from_pydata(points,[],faces)
    lookup={c:i for i,c in enumerate(sorted(set(cols)))}
    for c in lookup:me.materials.append(materials[c])
    me.polygons.foreach_set('material_index',[lookup[c] for c in cols])
    me.polygons.foreach_set('use_smooth',smooth);me.update()
    ob=bpy.data.objects.new(key,me);S.collection.objects.link(ob);ob.parent=root
print('SCENE',len(root.children),'groups',sum(len(o.data.polygons) for o in root.children),'faces',flush=True)
if 'export' in args:
    exec(compile((BASE/'model_code.py').read_text(encoding='utf8'),'model_code.py','exec'))
    root.rotation_euler[2]=radians(D['yaw']);bpy.context.view_layer.update()
    bpy.ops.export_scene.gltf(filepath=str(BASE/'shibati-court.glb'),export_format='GLB',export_extras=True,export_materials='EXPORT',export_cameras=False,export_lights=False,export_yup=True,export_animations=False)
    root.rotation_euler[2]=0
    bpy.context.view_layer.update()
if 'only' not in args:
    exec(compile((BASE/'render.py').read_text(encoding='utf8'),'render.py','exec'))
print('ELAPSED',time.time()-t0,flush=True)
