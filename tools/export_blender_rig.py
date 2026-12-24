import sys

import bpy

target = sys.argv[sys.argv.index("--") + 1]


def carrier(item):
    if item.type != "MESH" or item.hide_viewport:
        return None
    if item.parent and item.parent_type == "BONE":
        return item.parent, item.parent_bone
    for constraint in item.constraints:
        if constraint.type == "CHILD_OF" and constraint.target and constraint.target.type == "ARMATURE" and constraint.subtarget:
            return constraint.target, constraint.subtarget
    return None


carried = {item: found for item in bpy.data.objects if (found := carrier(item))}
armatures = {armature for armature, _ in carried.values()}
if len(armatures) != 1:
    sys.exit(f"Expected one armature with visible meshes on its bones, found {len(armatures)}.")
armature = armatures.pop()

keep = set()
for _, name in carried.values():
    bone = armature.data.bones[name]
    while bone:
        keep.add(bone.name)
        bone = bone.parent

armature.animation_data_clear()
for bone in armature.pose.bones:
    for constraint in list(bone.constraints):
        bone.constraints.remove(constraint)
    bone.custom_shape = None
    bone.matrix_basis.identity()

for item in list(bpy.data.objects):
    if item is not armature and item not in carried:
        bpy.data.objects.remove(item)

scene = bpy.context.scene
for item in [armature, *carried]:
    if item.name not in scene.collection.objects:
        scene.collection.objects.link(item)
    item.hide_viewport = False
    item.hide_render = False
    item.hide_set(False)
bpy.context.view_layer.update()

places = {item: item.evaluated_get(bpy.context.evaluated_depsgraph_get()).matrix_world.copy() for item in carried}
for item, (_, name) in carried.items():
    for constraint in list(item.constraints):
        item.constraints.remove(constraint)
    item.parent = armature
    item.parent_type = "BONE"
    item.parent_bone = name
bpy.context.view_layer.update()
for item, place in places.items():
    item.matrix_world = place

for collection in armature.data.collections_all:
    collection.is_visible = True
bpy.context.view_layer.objects.active = armature
bpy.ops.object.mode_set(mode="EDIT")
for bone in list(armature.data.edit_bones):
    if bone.name not in keep:
        armature.data.edit_bones.remove(bone)
bpy.ops.object.mode_set(mode="OBJECT")

bpy.ops.export_scene.gltf(filepath=target, export_format="GLB", export_yup=True, export_animations=False, export_extras=False)
print(f"EXPORTED {len(keep)} bones and {len(carried)} meshes to {target}")
