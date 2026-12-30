"""Render identical full / main-only masks with the same calibrated camera."""
from mathutils import Matrix, Vector
from lighting import bpy,setup,studio,build,tmp
from framing import layout

def project(views,samples,exposure,layers,articulate=None):
    bpy.ops.wm.open_mainfile(filepath=str(build/'painted.blend'))
    s=bpy.context.scene
    setup(s)
    studio()
    s.render.film_transparent=True
    s.render.image_settings.color_mode='RGBA'
    s.view_settings.exposure=exposure
    s.cycles.samples=samples
    s.cycles.max_bounces=3
    s.render.resolution_x=1500
    s.render.resolution_y=1080
    for role in views:
        if articulate:
            articulate(bpy.data.objects['Hull'],role)
        for layer in layers:
            if layer not in ('full','master'):
                raise ValueError('Use full or master')
            for ob in s.objects:
                if 'Assembly' in ob:
                    hidden=not articulate and role!='Vehicle' and ob['Assembly']!=role
                    ob.hide_render=bool(hidden or (layer=='master' and ob['Accessory']))
            bpy.context.view_layer.update()
            for direction in range(3):
                A,p,span=layout(role,direction)
                cam=s.camera
                cam.data.type='ORTHO'
                cam.data.ortho_scale=float(span)
                cam.location=Vector(p+100*A[:,2])
                cam.rotation_euler=Matrix(A.tolist()).to_euler()
                prefix='ortho_' if layer=='full' else 'main_'
                s.render.filepath=str(tmp/f'{prefix}{role}{direction}.png')
                bpy.ops.render.render(write_still=True)
