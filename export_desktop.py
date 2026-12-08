"""Bake the evaluated Blender meshes and per-frame bone transforms for WPF."""

from collections import defaultdict
import json
from pathlib import Path
from struct import pack

import bpy


root = Path(bpy.data.filepath).parent
scene = bpy.context.scene
rig = next(obj for obj in scene.objects if obj.type == "ARMATURE")
bones = list(rig.pose.bones)
bone_ids = {bone.name: i for i, bone in enumerate(bones)}
clips = json.loads((root/"clips.json").read_text(encoding="utf-8"))
objects = [obj for obj in scene.objects if obj.type == "MESH" and obj.parent == rig]
scene.frame_set(1)
for obj in objects:
    if "desktop_expression" in obj:
        obj.hide_set(False)
    if obj.animation_data:
        for driver in obj.animation_data.drivers:
            driver.mute = True
        obj.scale = (1,1,1)
bpy.context.view_layer.update()
graph = bpy.context.evaluated_depsgraph_get()
bind_inverse = [bone.matrix.inverted() for bone in bones]
geometry = defaultdict(lambda: ({}, [], []))


def srgb(linear):
    value = linear*12.92 if linear < .0031308 else 1.055*linear**(1/2.4)-.055
    return max(0,min(255,round(value*255)))


for obj in objects:
    evaluated = obj.evaluated_get(graph)
    mesh = evaluated.to_mesh()
    mesh.calc_loop_triangles()
    transform = evaluated.matrix_world
    normals = transform.to_3x3().inverted().transposed()
    if "desktop_expression" in obj:
        expression = obj["desktop_expression"]
    elif obj.name.startswith("Smiling eye"):
        expression = 2
    elif obj.name.startswith(("Eye ", "Catchlight")):
        expression = 1
    elif obj.name.startswith("Screen panel "):
        expression = 3
    elif obj.name == "Small smiling mouth":
        expression = 4
    else:
        expression = 0
    mat = obj.active_material
    color = tuple(srgb(v) for v in mat.diffuse_color[:3])
    shader = next(node for node in mat.node_tree.nodes if node.type == "BSDF_PRINCIPLED")
    finish = tuple(round(shader.inputs[name].default_value*255) for name in ("Metallic", "Roughness"))
    lookup, points, indices = geometry[(bone_ids[obj.parent_bone],expression,color,finish)]
    for tri in mesh.loop_triangles:
        for index in tri.loops:
            coordinate = transform @ mesh.vertices[mesh.loops[index].vertex_index].co
            normal = (normals @ mesh.corner_normals[index].vector).normalized()
            vertex = tuple(round(v,5) for v in (*coordinate,*normal))
            if vertex not in lookup:
                lookup[vertex] = len(points)
                points.append(vertex)
            indices.append(lookup[vertex])
    evaluated.to_mesh_clear()

with (root/"desktop"/"pal-model.bin").open("wb") as out:
    out.write(b"XPAL3D02")
    out.write(pack("<iii",len(bones),len(geometry),len(clips)))
    for (bone,expression,color,finish), (_,points,indices) in geometry.items():
        out.write(pack("<iBBBBBBii",bone,expression,*color,*finish,len(points),len(indices)))
        for vertex in points:
            out.write(pack("<6f",*vertex))
        out.write(pack(f"<{len(indices)}i",*indices))
    for name,clip in clips.items():
        key = name.encode("ascii")
        out.write(pack("<B",len(key))+key+pack("<i",clip["count"]))
        for frame in range(clip["start"],clip["start"]+clip["count"]):
            scene.frame_set(frame)
            frame_flags = int(rig["Smile eyes"] >= .5) | (int(rig.get("Controller keys", 0)) << 1)
            out.write(pack("<B",frame_flags))
            for bone,inverse in zip(bones,bind_inverse):
                relative = bone.matrix @ inverse
                out.write(pack("<12f",*(relative[row][col] for col in range(4) for row in range(3))))
print(f"Exported {len(objects)} meshes, {len(bones)} bones and {len(clips)} clips at 60 fps.")
