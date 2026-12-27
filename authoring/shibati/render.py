# Rendering and checking only. These presentation items are not included in the GLB.
def aim(obj,target):
    obj.rotation_euler=(Vector(target)-obj.location).to_track_quat('-Z','Y').to_euler()
S.render.engine='CYCLES'
S.cycles.samples=10 if 'test' in args else 48
S.cycles.max_bounces=5
S.cycles.use_denoising=True
S.cycles.use_adaptive_sampling=True
S.cycles.adaptive_threshold=.045
try:
    prefs=bpy.context.preferences.addons['cycles'].preferences
    prefs.compute_device_type='OPTIX'
    prefs.get_devices()
    for d in prefs.devices:d.use=(d.type=='OPTIX')
    if any(d.use for d in prefs.devices):S.cycles.device='GPU'
    print('DEVICE',S.cycles.device,flush=True)
except Exception as exc:print(exc)
S.world=bpy.data.worlds.new('sky')
S.world.use_nodes=True
sky=next(n for n in S.world.node_tree.nodes if n.type=='BACKGROUND')
sky.inputs[0].default_value=(.77,.85,1.0,1)
sky.inputs[1].default_value=.78
S.view_settings.view_transform='AgX'
S.view_settings.look='AgX - Medium High Contrast'
S.view_settings.exposure=.35
S.render.image_settings.file_format='PNG'
S.render.image_settings.color_mode='RGB'
S.render.resolution_percentage=100
S.render.use_file_extension=True
S.render.film_transparent=False
S.render.use_persistent_data=True
def lamp3d(name,kind,pos,energy,color,size=0):
    light=bpy.data.lights.new(name,kind)
    light.energy=energy;light.color=color
    obj=bpy.data.objects.new(name,light);S.collection.objects.link(obj)
    obj.location=pos
    if kind=='SUN':light.angle=size
    elif kind=='AREA':light.shape='DISK';light.size=size
    aim(obj,(0,1,0));return obj
sun=lamp3d('Late morning','SUN',(-9,-13,24),3.7,(1,.852,.682),.17)
lamp3d('Courtyard bounce','AREA',(2,-4,14),1500,(1,.80,.58),12)
lamp3d('Gallery bounce','AREA',(2,-8,8),650,(1,.85,.72),9)
bpy.ops.mesh.primitive_plane_add(size=1700,location=(0,2,-2.176))
plane=bpy.context.object;plane.data.materials.append(materials['ground'])
cam=bpy.data.objects.new('View',bpy.data.cameras.new('View'));S.collection.objects.link(cam)
S.camera=cam
cam.data.clip_end=1700;cam.data.clip_start=.06
views={
 'marquee':((-4.22,-8.67,7.04),(-4.15,-.3,6.55),36,0,1680,2112),
 'dial':((-.91,2.16,9.12),(.30,9.1,8.31),56,0,1950,1536),
 'overview':((31,-65,55),(0,2,4.6),0,71,1800,1540),
 'court':((.6,-22.4,15.1),(.25,3.8,5.05),27,0,1800,1680),
 'approach':((-1.10,-10.5,7.15),(-1.07,6.6,4.65),24,0,1800,1300),
 'lane':((-.69,-5.6,3.03),(-.9,8.9,5.35),26,0,1800,1130),
 'gallery':((4.70,-11.46,3.67),(12.5,-7.33,6.61),16,0,1500,1500),
}
# Context for the south-facing study renders only. Unlocated towers are deliberately not exported.
def background():
    global group
    frame()
    group='distant silhouettes'
    R=random.Random(2516)
    for i,c in enumerate(['9eaabb','a9b2c1','adb9c4','b6c1cb','c4c9ce','c0bcb7','8493a6','d1d5d8','cdd4df','bbcad3']):
        m=bpy.data.materials.new('distant'+str(i))
        if not m.use_nodes:m.use_nodes=True
        nodes=m.node_tree.nodes;out=next(n for n in nodes if n.type=='OUTPUT_MATERIAL')
        em=nodes.new('ShaderNodeEmission');em.inputs[0].default_value=rgba(c);em.inputs[1].default_value=.92
        m.node_tree.links.new(em.outputs[0],out.inputs['Surface'])
        materials['d'+str(i)]=m
    for j,(y,start) in enumerate([(195,-190),(117,-118),(67,-82)]):
        x=start
        while x < -start:
            w=R.uniform(.034,.092)*y;d=R.uniform(.042,.065)*y
            height=R.uniform(.032,.126)*y+6.8
            if j==2:height=R.uniform(5.4,12.1)
            if x>y*.206 and x<y*.394:height*=.49
            m=R.choice(['d1','d2','d3','d4'] if j!=1 else ['d0','d1','d2','d5'])
            B(x,y,(height-3)/2,w,d,height+3,m)
            B(x-w*.42,y-d*.5-.12,height*.46,w*.115,.32,height*.91,'d6')
            B(x+w*.345,y-d*.5-.11,height*.5,w*.076,.31,height,'d3')
            if R.random()>.26:B(x,y,height+.58,w*.76,d*.8,1.15,m)
            for floor in range(2,int(height/1.6)):
                B(x,y-d*.5-.21,floor*1.6,w+.13,.23,.19,'d7')
            x+=w+R.uniform(.6,4)
    # a simplified portal silhouette at the right edge of the middle gap
    for x in (32,36):B(x,100,10.1,1.21,1.3,22.8,'d7')
    B(34,100,21.4,5.16,1.33,1.44,'d7')
    for x in (32,36):
        for i in range(1,10):
            bar((x,100,20.5-i*.84),(x+(1 if x>34 else -1)*i*2.6,100,6.85),.059,'d9',4)
    points,faces,cols,smooth=groups[group]
    me=bpy.data.meshes.new(group);me.from_pydata(points,[],faces)
    index={c:i for i,c in enumerate(sorted(set(cols)))}
    for c in index:me.materials.append(materials[c])
    me.polygons.foreach_set('material_index',[index[c] for c in cols]);me.update()
    ob=bpy.data.objects.new(group,me);S.collection.objects.link(ob)
    return ob
context=background()
for key,(pos,target,lens,ortho,w,h) in views.items():
    if key not in args:continue
    context.hide_render=key!='court'
    if 'test' in args:w//=2;h//=2
    elif 'hires' in args and key in ('approach','court','dial','gallery','marquee'):
        w,h=round(3840*w/max(w,h)),round(3840*h/max(w,h))
    cam.data.type='ORTHO' if ortho else 'PERSP'
    if lens:cam.data.lens=lens
    else:cam.data.ortho_scale=ortho
    cam.location=pos;aim(cam,target)
    S.render.resolution_x=w;S.render.resolution_y=h
    S.render.filepath=str(BASE/(key+('-test' if 'test' in args else '')+'.png'))
    bpy.ops.render.render(write_still=True)
