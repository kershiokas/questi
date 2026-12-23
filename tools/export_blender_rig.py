import sys

import bpy

target = sys.argv[sys.argv.index("--") + 1]

carried = [o for o in bpy.data.objects if o.type == "MESH" and o.parent_type == "BONE" and o.parent]
armatures = {o.parent for o in carried}
if len(armatures) != 1:
    sys.exit(f"Expected one armature with meshes parented to its bones, found {len(armatures)}.")
armature = armatures.pop()

keep = set()
for mesh in carried:
    bone = armature.data.bones[mesh.parent_bone]
    while bone:
        keep.add(bone.name)
        bone = bone.parent

for item in list(bpy.data.objects):
    if item is not armature and item not in carried:
        bpy.data.objects.remove(item)

armature.animation_data_clear()
for bone in armature.pose.bones:
    for constraint in list(bone.constraints):
        bone.constraints.remove(constraint)
    bone.custom_shape = None
    bone.matrix_basis.identity()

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
