"""Render transparent 30 fps sprites from the 60 fps Blender animation."""

import json
from pathlib import Path

import bpy


directory = Path(bpy.data.filepath).parent
clips = json.loads((directory/"clips.json").read_text(encoding="utf-8"))
scene = bpy.context.scene
scene.camera = bpy.data.objects["Desktop framing"]
bpy.data.objects["Checkered stage"].hide_render = True
scene.render.film_transparent = True
scene.render.resolution_x = scene.render.resolution_y = 288
scene.render.resolution_percentage = 100
scene.render.image_settings.color_mode = "RGBA"
scene.render.image_settings.compression = 25
scene.render.use_persistent_data = True
scene.cycles.samples = 6

devices = bpy.context.preferences.addons["cycles"].preferences
for backend in ("OPTIX","CUDA"):
    try:
        devices.compute_device_type = backend
        devices.refresh_devices()
        available = [device for device in devices.devices if device.type == backend]
    except (TypeError, RuntimeError):
        continue
    if available:
        for device in devices.devices:
            device.use = device in available
        scene.cycles.device = "GPU"
        break

for name, clip in clips.items():
    sprites = directory/"desktop"/"sprites"/name
    sprites.mkdir(parents=True,exist_ok=True)
    scene.frame_start = clip["start"]
    scene.frame_end = clip["start"]+clip["count"]-2
    scene.frame_step = 2
    scene.render.filepath = str(sprites/"frame-")
    print(f"Rendering {name} with {scene.cycles.device}",flush=True)
    bpy.ops.render.render(animation=True)
