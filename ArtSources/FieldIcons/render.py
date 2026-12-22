"""Bake the mobile HUD as transparent, lit miniatures using Blender 4.3.
Run from the project root using Blender in background mode or its bpy module.
"""
import math
import os
from pathlib import Path

import bpy
from mathutils import Quaternion, Vector

if not bpy.app.background:
    raise RuntimeError("Run blender --background --python ArtSources/FieldIcons/render.py from the project root.")


out = Path(os.environ.get("HUD_OUTPUT", "Assets/Resources/SiegeUI/FieldIcons"))
out.mkdir(parents=True, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.samples = 20
scene.cycles.max_bounces = 3
scene.cycles.use_denoising = True
scene.render.resolution_x = scene.render.resolution_y = 256
scene.render.resolution_percentage = 100
scene.render.film_transparent = True
scene.render.image_settings.file_format = "PNG"
scene.render.image_settings.color_mode = "RGBA"
scene.view_settings.view_transform = "AgX"
scene.view_settings.look = "AgX - Medium High Contrast"
scene.world = bpy.data.worlds.new("Sky")
scene.world.color = (0.34, 0.39, 0.47)
rad = math.radians


def material(name, rgb, metal=0, roughness=0.46):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    shader = m.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = (*[(c / 255) ** 2.2 for c in bytes.fromhex(rgb)], 1)
    shader.inputs["Metallic"].default_value = metal
    shader.inputs["Roughness"].default_value = roughness
    return m


oak = material("Oak", "ae5627")
bark = material("Bark", "71321e")
cut = material("Cut timber", "ffc16a")
leather = material("Leather", "853127")
gold = material("Brass", "ffb439", 0.52, 0.28)
bronze = material("Bronze", "c27431", 0.4)
blade = material("Blade", "c4e3ef", 0.46, 0.27)
edge = material("Honed edge", "f7f5e8", 0.30, 0.24)
iron = material("Iron", "637b90", 0.45)
dark = material("Forged steel", "293549", 0.32)
stone = material("Stone", "baab94")
lime = material("Limestone", "ffe5ac")
slate = material("Slate", "807775")
red = material("Tile", "bc3126")
wine = material("Crimson", "74212a")
jade = material("Jade", "28a88e", 0.18)
black = material("Shadow", "261720")


def finish(obj, mat, bevel=0):
    obj.data.materials.append(mat)
    if bevel:
        mod = obj.modifiers.new("Edge", "BEVEL")
        mod.width = bevel
        mod.segments = 2
        mod.harden_normals = True
        obj.modifiers.new("Face normals", "WEIGHTED_NORMAL")
    return obj


def box(pos, size, mat, bevel=0.04, rotation=(0, 0, 0)):
    bpy.ops.mesh.primitive_cube_add(size=1, location=pos)
    obj = bpy.context.object
    obj.dimensions = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    obj.rotation_euler = tuple(map(rad, rotation))
    return finish(obj, mat, bevel)


def post(pos, radius, length, mat, top=None, sides=12, bevel=0.025, rotation=(0, 0, 0)):
    bpy.ops.mesh.primitive_cone_add(vertices=sides, radius1=radius,
        radius2=radius if top is None else top, depth=length, location=pos,
        rotation=tuple(map(rad, rotation)))
    return finish(bpy.context.object, mat, bevel)


def beam(a, b, radius, mat, sides=10):
    v = Vector(b) - Vector(a)
    obj = post((Vector(a) + Vector(b)) / 2, radius, v.length, mat, sides=sides)
    obj.rotation_euler = v.to_track_quat("Z", "Y").to_euler()
    return obj


def solid(verts, faces, mat, bevel=0.025):
    data = bpy.data.meshes.new(mat.name)
    data.from_pydata(verts, [], faces)
    data.update()
    obj = bpy.data.objects.new(mat.name, data)
    scene.collection.objects.link(obj)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.normals_make_consistent(inside=False)
    bpy.ops.object.mode_set(mode="OBJECT")
    obj.select_set(False)
    return finish(obj, mat, bevel)


def profile(points, depth, mat, bevel=0.035):
    n = len(points)
    verts = [(x, y, z) for y in (-depth / 2, depth / 2) for x, z in points]
    faces = [list(range(n)), list(range(n, 2 * n))]
    faces += [(i, (i + 1) % n, (i + 1) % n + n, i + n) for i in range(n)]
    return solid(verts, faces, mat, bevel)


def render(name, view=(3, -8, 3.8), roll=0):
    bpy.context.view_layer.update()
    objects = list(scene.objects)
    rot = Vector(view).to_track_quat("Z", "Y") @ Quaternion((0, 0, 1), rad(roll))
    coords = [rot.inverted() @ (o.matrix_world @ v.co) for o in objects for v in o.data.vertices]
    lo = Vector([min(p[i] for p in coords) for i in range(3)])
    hi = Vector([max(p[i] for p in coords) for i in range(3)])
    span = max((hi - lo)[:2])
    center = rot @ ((hi + lo) / 2)
    bpy.ops.object.camera_add(location=center + rot @ Vector((0, 0, 15)))
    cam = scene.camera = bpy.context.object
    cam.rotation_euler = rot.to_euler()
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = span * 1.075
    for xyz, power, size, tint in [
        ((-4, 6, 5), 1100, 4, (1, 0.86, 0.67)),
        ((5, 1, 4), 470, 5, (0.65, 0.82, 1)),
        ((2, 4, -4), 1400, 3, (1, 0.74, 0.44)),
    ]:
        pos = rot @ Vector(xyz)
        bpy.ops.object.light_add(type="AREA", location=center + pos)
        light = bpy.context.object
        light.rotation_euler = pos.to_track_quat("Z", "Y").to_euler()
        light.data.energy = power
        light.data.size = size
        light.data.color = tint
    scene.render.filepath = str((out / (name + ".png")).resolve())
    bpy.ops.render.render(write_still=True)
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)


def grip(length=2.6):
    post((0, 0, length / 2), 0.167, length, oak)
    for i in range(5):
        post((0, 0, 0.2 + i * 0.17), 0.206, 0.174, leather if i % 2 else bark)
    for z in (0.08, 1.01, length - 0.06):
        post((0, 0, z), 0.235, 0.145, gold)


def head(z, width, length, shoulder):
    verts = [(0, 0, z + length), (-width, 0, z + shoulder), (width, 0, z + shoulder),
             (0, -0.21, z + shoulder), (0, 0.21, z + shoulder), (-0.22, 0, z),
             (0.22, 0, z), (0, -0.18, z), (0, 0.18, z)]
    faces = [(0, 1, 3), (0, 2, 3), (1, 3, 7, 5), (2, 3, 7, 6),
             (0, 1, 4), (0, 2, 4), (1, 4, 8, 5), (2, 4, 8, 6), (5, 7, 6, 8)]
    mesh = solid(verts, faces, blade, 0.022)
    mesh.data.materials.append(edge)
    for i in (0, 2):
        mesh.data.polygons[i].material_index = 1


grip(1.25)
post((0, 0, 0), 0.19, 0.29, gold, 0.28, 8)
head(1.18, 0.39, 2.98, 2.1)
profile([(-0.88, 1.03), (-0.82, 1.32), (0, 1.52), (0.82, 1.32),
         (0.88, 1.03), (0, 1.16)], 0.41, gold, 0.055)
box((0, -0.19, 1.29), (0.45, 0.2, 0.45), bronze, 0.05, (0, 45, 0))
box((0, -0.315, 1.29), (0.28, 0.12, 0.28), red, 0.04, (0, 45, 0))
render("broadsword", (1.7, -9, 2.6), 41)

grip(2.65)
post((0, 0, 2.48), 0.24, 0.45, wine)
head(2.65, 0.52, 1.82, 0.54)
for z in (2.24, 2.67):
    post((0, 0, z), 0.27, 0.14, gold)
render("barbed-spear", (1.5, -10, 2), 42)

grip(3.2)
box((0, 0, 2.72), (1.9, 0.79, 0.78), iron, 0.1)
for x in (-0.94, 0.94):
    box((x, 0, 2.72), (0.36, 0.99, 1.0), blade, 0.09)
box((0, 0, 2.72), (0.55, 0.89, 0.92), gold, 0.065)
post((0, -0.465, 2.72), 0.14, 0.08, bronze, rotation=(90, 0, 0))
render("flat-hammer", (4, -9, 3.7), 36)

grip(3.17)
profile([(-0.52, 2.5), (-0.52, 3.03), (0.46, 3.01), (1.16, 3.43),
         (1.38, 2.89), (1.3, 2.28), (0.98, 1.81), (0.42, 2.41)], 0.49, iron, 0.055)
profile([(1.16, 3.43), (1.38, 2.89), (1.3, 2.28), (0.98, 1.81),
         (1.3, 1.58), (1.65, 2.23), (1.72, 2.98), (1.45, 3.67)], 0.37, edge)
box((0, 0, 2.76), (0.52, 0.69, 0.82), gold, 0.06)
post((0, -0.36, 2.76), 0.135, 0.1, bronze, rotation=(90, 0, 0))
render("war-axe", (-1.6, -9, 2.6), 32)

def log(x, z, y=0, size=1):
    for radius, distance, length, mat in (
            (0.445, 0, 2.85, oak), (0.36, -1.435, 0.045, cut), (0.18, -1.46, 0.045, bronze)):
        post((x, y + distance * size, z), radius * size, length * size, mat,
             rotation=(90, 0, 0), sides=9, bevel=0.01)


log(-0.45, 0)
log(0.45, 0, -0.12)
log(0, 0.77, 0.03)
render("wood-pile", (6, -7, 4))


def rock(x, y, z, size, mat, tilt):
    bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=1, radius=size, location=(x, y, z),
        rotation=(tilt, 0.4, tilt * 2))
    obj = bpy.context.object
    obj.scale = (1.22, 1, 0.92)
    return finish(obj, mat, 0.05)


rock(-0.36, 0.26, 0.37, 1.16, stone, 1.8)
rock(0.68, -0.44, 0, 0.81, slate, 0.66)
rock(-0.34, -0.94, -0.07, 0.58, lime, 0.25)
render("stone-pile")


def ingot(y, z):
    verts = [(x * a, y + b * j, z + h) for h, a, b in ((0, 1.43, 0.53), (0.6, 1.16, 0.37))
             for x, j in [(-1, -1), (-1, 1), (1, 1), (1, -1)]]
    solid(verts, [(0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5),
                  (2, 3, 7, 6), (0, 3, 7, 4)], blade, 0.055)


ingot(-0.56, 0)
ingot(0.56, 0)
ingot(0, 0.6)
render("metal-bar", (-6, -7, 5))


def brick(pos, size, mat=stone):
    box(pos, size, mat, 0.055)


for row in range(3):
    widths = [1.12, 1.12, 1.12] if row != 1 else [0.56, 1.12, 1.12, 0.56]
    x = -1.68
    for i, width in enumerate(widths):
        brick((x + width / 2, 0, 0.6 * row), (width - 0.025, 1.06, 0.59),
              [stone, lime, stone, slate][(i + row) % 4])
        x += width
for x in (-1.24, 0, 1.24):
    brick((x, 0, 1.84), (0.86, 1.10, 0.66), lime)
render("stone-wall", (4, -10, 4))


def tower():
    for z, width, height, mat in [(0, 2.03, 0.42, slate), (0.36, 1.86, 0.36, stone),
                                 (1.36, 1.62, 1.7, stone), (2.31, 1.98, 0.33, oak),
                                 (2.55, 2.22, 0.29, lime)]:
        brick((0, 0, z), (width, width, height), mat)
    for x in (-0.8, 0.8):
        for y in (-0.8, 0.8):
            brick((x, y, 2.91), (0.6, 0.6, 0.54), lime)
    for sign in (-1, 1):
        for i in range(3):
            brick((0.71 * sign, -0.72, 0.81 + i * 0.56), (0.36, 0.36, 0.52), lime)
    box((0, -0.82, 1.42), (0.36, 0.05, 0.95), black)
    box((0.82, 0, 1.42), (0.05, 0.36, 0.95), black)
    box((0, -1.04, 2.38), (0.73, 0.1, 0.65), red)
    box((0, -1.12, 2.39), (0.29, 0.10, 0.29), gold, 0.025, (0, 45, 0))


tower()
render("stone-tower", (4, -9, 3))


def roof(x, y, z, width, depth, mat=red):
    for sign in (-1, 1):
        box((x + sign * width * 0.25, y, z), (0.73 * width, depth, 0.2), mat, 0.035, (0, sign * 44, 0))


def cross(x, y, z, mat):
    box((x, y, z), (0.21, 0.19, 0.93), mat)
    box((x, y, z + 0.12), (0.73, 0.2, 0.21), mat)


brick((0, 0.25, 0.68), (2.18, 2.8, 1.48), lime)
roof(0, 0.25, 1.72, 2.62, 3.08)
brick((0, -1.16, 1.35), (1.37, 1.3, 2.77), lime)
post((0, -1.16, 3.14), 1.34, 1.39, red, 0, 4, rotation=(0, 0, 45))
cross(0, -1.16, 4.01, gold)
box((0, -1.84, 0.54), (0.76, 0.12, 1.1), bark)
box((0, -1.84, 1.93), (0.51, 0.1, 0.68), black)
for y in (0, 1):
    brick((1.1, y, 0.81), (0.06, 0.38, 0.71), bark)
render("church", (6, -9, 3))

for x in (-1.18, 1.18):
    box((x, 0, 0.8), (0.36, 1.65, 1.64), oak)
box((0, 0, 0.71), (2.4, 0.98, 1.46), bark)
roof(0, 0, 2.16, 3.4, 2.66)
for x in (-0.51, 0.51):
    log(x, 0.32, -0.4, 0.81)
log(0, 0.91, -0.4, 0.81)
post((0, -1.37, 2.21), 0.57, 0.18, blade, sides=10, rotation=(90, 0, 0))
post((0, -1.49, 2.21), 0.22, 0.14, bronze, rotation=(90, 0, 0))
render("axe-in-log", (3, -9, 2.8))

rock(-0.56, 0.15, 0, 0.87, stone, 1.2)
rock(0.77, 0.14, 0.03, 0.75, slate, 0.6)
rock(0, -0.57, 0, 0.56, lime, 1.4)
beam((-1, -0.47, 0), (0.55, -0.47, 2.42), 0.17, oak)
profile([(-0.92, 2.38), (0.28, 2.43), (1.43, 1.78), (1.82, 0.96),
         (1.22, 1.46), (0.13, 1.99)], 0.39, blade).location.y = -0.47
box((0.38, -0.47, 2.15), (0.54, 0.59, 0.56), gold, 0.05, (0, 32, 0))
render("stone-crafting", (0.1, -9, 3))

rock(0, 0.5, 1.06, 1.82, slate, 0.1)
rock(-1.32, 0.17, 0.45, 1, stone, 0.9)
rock(1.43, 0.15, 0.43, 0.95, stone, 1.1)
box((0, -1.15, 0.97), (1.95, 0.28, 2.1), black)
for sign in (-1, 1):
    box((1.07 * sign, -1.43, 0.9), (0.38, 0.42, 2.04), oak, 0.04, (0, -sign * 6, 0))
    box((sign * 0.43, -1.52, 0.09), (0.17, 2, 0.17), blade)
box((0, -1.43, 1.95), (2.94, 0.44, 0.42), cut)
box((0, -1.48, 1.57), (0.43, 0.4, 0.57), gold)
render("gold-mine", (3, -9, 3.3))

box((0, 0, 0), (2.29, 1.34, 0.43), oak)
box((0, 0, 0.36), (1.99, 1.18, 0.34), dark)
profile([(-0.97, 0.44), (-0.56, 0.93), (-0.76, 1.43), (1.11, 1.43),
         (0.56, 0.93), (0.97, 0.44)], 0.88, iron)
box((0.14, 0, 1.62), (2.48, 1.12, 0.54), blade, 0.08)
post((-1.4, 0, 1.61), 0.39, 1.09, blade, 0.04, 8, rotation=(0, -90, 0))
box((0, -0.5, 0.94), (0.39, 0.15, 0.39), gold, rotation=(0, 45, 0))
render("anvil", (4, -10, 4.6))

post((0, 0, 0), 1.41, 0.4, stone, sides=8)
post((0, 0, 0.33), 1.19, 0.31, gold, sides=8)
post((0, 0, 1.49), 1.04, 2.15, jade, sides=8)
post((0, 0, 2.58), 1.21, 0.26, gold, sides=8)
post((0, 0, 2.98), 1.17, 0.63, jade, 0.2, 8)
box((0, -1.02, 1.54), (0.46, 0.25, 1.61), edge)
box((0, -1.03, 1.54), (1.52, 0.26, 0.46), edge)
render("healing", (2.6, -10, 2.7))

for y in (-0.66, 0.66):
    box((0, y, 0.1), (3.3, 0.32, 0.32), bark)
    for sign in (-1, 1):
        beam((1.19 * sign, y, 0.12), (0, y, 1.93), 0.19, cut)
        post((1.05 * sign, y * 1.2, 0.23), 0.46, 0.29, oak, rotation=(90, 0, 0))
        post((1.05 * sign, y * 1.5, 0.23), 0.21, 0.15, gold, rotation=(90, 0, 0))
beam((-1.3, 0, 1.03), (1.62, 0, 3.11), 0.19, oak)
box((-1.12, 0, 0.97), (0.93, 0.89, 0.84), iron)
post((0, 0, 1.93), 0.24, 1.81, gold, rotation=(90, 0, 0))
rock(1.52, 0, 3.14, 0.44, stone, 1.4)
render("trebuchet", (3, -9, 3.4))

for s, mat, depth in [(1, gold, 0.52), (0.83, wine, 0.61)]:
    profile([(s * x, s * z) for x, z in [(-1.3, 1.1), (0, 1.52), (1.3, 1.1), (1.06, -0.56),
            (0, -1.53), (-1.06, -0.56)]], depth, mat, 0.072)
box((0, -0.36, 0), (0.35, 0.15, 1.89), gold)
box((0, -0.36, 0.34), (1.61, 0.16, 0.36), gold)
render("templar-shield", (2.5, -9, 2.3))

