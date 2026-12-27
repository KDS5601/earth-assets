"""Emit the same exterior as independently editable Earth parts, grouped by feature and paint."""
import re
def seen(view,*rect):
    return dict(view='v'+str(view),rect=rect,imageSize=[6120,8160])
# User's order, upright normalized image coordinates. These identify reference regions only.
canopy=[seen(1,.51,.494,.65,.547),seen(3,.501,.575,.963,.872)]
inscription=[seen(2,.10,.72,.465,.895)]
views={
    '03_West_arcade-front':[seen(3,.050,.427,.501,.925)],
    '04_Brick_gateway-front':[seen(3,.03,.145,.408,.857)],
    '05_East_balconies-front':[seen(3,.727,.49,1,.795)],
    '03_West_arcade-roof':[seen(1,.26,.407,.491,.55)],
    '04_Brick_gateway-roof':[seen(1,0,.443,.359,.702),seen(3,0,.095,.451,.368)],
    '05_East_balconies-roof':[seen(1,.657,.413,.805,.632),seen(3,.626,.371,1,.557)],
    '06_Timber_shop-roof':[seen(1,.054,.406,.359,.57)],
    '22_Marquee':[seen(3,.515,.601,.598,.784)],
    '24_Clock_facade':[seen(1,.481,.407,.638,.508)],
    '25_Rockface':[seen(2,.156,.495,.79,.872)],
    '26_Balustrade':[seen(2,.181,.236,.906,.473)],
    '28_Clock_dial':[seen(1,.541,.420,.577,.449)],
    '30_Plaque':inscription,
    '31_Cliff_fence':[seen(2,.374,.813,.862,.983)]}
for j in range(3):
    views['27_Stall_'+str(j)]=[seen(1,.34+j*.098,.708,.459+j*.098,.827)]
for j in range(10):views['23_Lanterns_%02d'%j]=canopy
def observation(key):
    key=key.removesuffix('-type')
    return views.get(key,[])
model=json.loads((BASE/'shibati.json').read_text(encoding='utf8'))
model['parts']=[]
for ob in sorted(root.children,key=lambda o:o.name):
    data=ob.data
    data.calc_loop_triangles()
    bins=defaultdict(list)
    for tri in data.loop_triangles:
        if tri.area>1e-9:bins[data.materials[tri.material_index].name].append(tri)
    refs=observation(ob.name)
    ob['referenceViews']=','.join(a['view'] for a in refs) or 'estimated'
    ob['detail']=2 if refs else 0
    for paint,tris in sorted(bins.items()):
        key=re.sub('[^a-z0-9-]+','-',(ob.name+'-'+paint).lower())
        # Keep hard edges and smooth curved surfaces. Offsets are in the local site frame.
        lookup={};vertices=[];indices=[]
        for tri in tris:
            face=tuple(tri.vertices)
            points=[tuple(round(u,6) for u in data.vertices[v].co) for v in face]
            if len(set(points))!=3:continue
            if (Vector(points[1])-Vector(points[0])).cross(Vector(points[2])-Vector(points[0])).length<1e-8:continue
            smooth=data.polygons[tri.polygon_index].use_smooth
            normal=None if smooth else tuple(round(q,4) for q in tri.normal)
            for v,pt in zip(face,points):
                tag=(v,normal)
                if tag not in lookup:
                    lookup[tag]=len(vertices)//3
                    vertices.extend(pt)
                indices.append(lookup[tag])
        if not indices:continue
        part=dict(key=key,center=[0,0,0],yaw=D['yaw'],color='#'+palette[paint],
                  surface=dict(vertices=vertices,indices=indices))
        if refs:part.update(detail=2,evidence=refs)
        model['parts'].append(part)
assert len(set(p['key'] for p in model['parts']))==len(model['parts'])
out=BASE/'shibati-model.json'
out.write_text(json.dumps(model,separators=(',',':'),ensure_ascii=False)+'\n',encoding='utf8')
index=[]
for p in model['parts']:
    refs=p.get('evidence',[])
    index.append(dict(key=p['key'],triangles=len(p['surface']['indices'])//3,
        referencePixels={r['view']:[round((r['rect'][j+2]-r['rect'][j])*r['imageSize'][j]) for j in [0,1]] for r in refs}))
(BASE/'part-index.json').write_text(json.dumps(dict(modelId=model['id'],version=model['version'],parts=index),separators=(',',':'))+'\n',encoding='utf8')
print('MODEL',len(model['parts']),sum(bool(p.get('detail')) for p in model['parts']),sum(len(p['surface']['vertices'])//3 for p in model['parts']),sum(len(p['surface']['indices'])//3 for p in model['parts']),out.stat().st_size,flush=True)
