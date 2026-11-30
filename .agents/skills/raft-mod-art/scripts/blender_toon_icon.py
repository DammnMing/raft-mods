# -*- coding: utf-8 -*-
"""
通用 Blender 无界面三渲二（EEVEE + Freestyle 钢笔描边）图标生成器。
同一脚本支持两种运行方式：
  1. 外部包装模式：直接用普通 python 调用本脚本，自动定位本机 Blender 并在后台启动渲染；
  2. 内部渲染模式：由 Blender `--background --python` 执行，解析 `--` 之后的参数并出图。
"""

import argparse
import glob
import importlib.util
import math
import os
import shutil
import subprocess
import sys


def parse_hex_rgb(hex_str: str) -> tuple:
    s = hex_str.strip().lstrip("#")
    if len(s) != 6:
        return (0.04, 0.025, 0.015)
    return tuple((int(s[i:i + 2], 16) / 255.0) ** 2.2 for i in (0, 2, 4))


def find_blender_executable(explicit_path: str = None) -> str:
    if explicit_path and os.path.isfile(explicit_path):
        return explicit_path
    env_p = os.environ.get("BLENDER_EXE", "").strip()
    if env_p and os.path.isfile(env_p):
        return env_p
    which_p = shutil.which("blender")
    if which_p:
        return which_p

    # Windows 常见安装路径按版本号倒序查找
    win_candidates = sorted(
        glob.glob(r"C:\Program Files\Blender Foundation\Blender *\blender.exe"),
        reverse=True,
    )
    for c in win_candidates:
        if os.path.isfile(c):
            return c
    mac_p = "/Applications/Blender.app/Contents/MacOS/Blender"
    if os.path.isfile(mac_p):
        return mac_p
    return ""


def run_wrapper():
    parser = argparse.ArgumentParser(add_help=False)
    parser.add_argument("--blender", default=None)
    known, _ = parser.parse_known_args(sys.argv[1:])
    blender_exe = find_blender_executable(known.blender)
    if not blender_exe:
        sys.stderr.write(
            "[ERROR] 未找到 Blender 可执行文件。\n"
            "请通过 --blender <路径> 指定、设置环境变量 BLENDER_EXE，或安装 Blender（如 winget install BlenderFoundation.Blender --source winget）。\n"
        )
        sys.exit(2)

    cmd = [blender_exe, "--background", "--python", os.path.abspath(__file__), "--"] + sys.argv[1:]
    proc = subprocess.run(cmd, check=False)
    sys.exit(proc.returncode)


# ---------------------------------------------------------------------------
# Blender 内部渲染逻辑
# ---------------------------------------------------------------------------
def build_compass(bpy, helpers):
    make_mat = helpers["make_mat"]
    mat_brass = make_mat("Brass", (0.76, 0.56, 0.22, 1.0), metallic=0.55, roughness=0.35)
    mat_wood = make_mat("Wood", (0.34, 0.21, 0.11, 1.0), metallic=0.0, roughness=0.75)
    mat_cream = make_mat("Parchment", (0.86, 0.78, 0.60, 1.0), metallic=0.0, roughness=0.80)
    mat_crimson = make_mat("Crimson", (0.62, 0.14, 0.11, 1.0), metallic=0.1, roughness=0.50)
    mat_slate = make_mat("Slate", (0.20, 0.24, 0.28, 1.0), metallic=0.4, roughness=0.45)

    bpy.ops.mesh.primitive_cylinder_add(vertices=32, radius=1.05, depth=0.22, location=(0, 0, 0))
    bpy.context.active_object.data.materials.append(mat_wood)

    bpy.ops.mesh.primitive_torus_add(major_segments=48, minor_segments=14, major_radius=0.96, minor_radius=0.11, location=(0, 0, 0.12))
    bpy.context.active_object.data.materials.append(mat_brass)

    bpy.ops.mesh.primitive_cylinder_add(vertices=32, radius=0.88, depth=0.06, location=(0, 0, 0.10))
    bpy.context.active_object.data.materials.append(mat_cream)

    bpy.ops.mesh.primitive_torus_add(major_segments=28, minor_segments=10, major_radius=0.20, minor_radius=0.045, location=(0, 1.18, 0.08))
    bpy.context.active_object.data.materials.append(mat_brass)

    for rot_z, mat in [(0.0, mat_crimson), (math.pi, mat_slate)]:
        bpy.ops.mesh.primitive_cone_add(vertices=4, radius1=0.20, depth=0.72, location=(0, 0, 0.20))
        tip = bpy.context.active_object
        tip.rotation_euler = (-math.pi / 2.0 if rot_z == 0 else math.pi / 2.0, 0, 0)
        tip.location.y = 0.34 if rot_z == 0 else -0.34
        tip.scale = (1.0, 0.25, 1.0)
        tip.data.materials.append(mat)

    bpy.ops.mesh.primitive_uv_sphere_add(segments=20, ring_count=12, radius=0.13, location=(0, 0, 0.24))
    cap = bpy.context.active_object
    cap.scale = (1, 1, 0.5)
    cap.data.materials.append(mat_brass)


def build_crate(bpy, helpers):
    make_mat = helpers["make_mat"]
    mat_plank = make_mat("Plank", (0.46, 0.29, 0.15, 1.0), metallic=0.0, roughness=0.78)
    mat_trim = make_mat("WoodTrim", (0.28, 0.17, 0.09, 1.0), metallic=0.0, roughness=0.72)
    mat_brass = make_mat("BrassCorner", (0.78, 0.58, 0.22, 1.0), metallic=0.60, roughness=0.35)

    bpy.ops.mesh.primitive_cube_add(size=1.35, location=(0, 0, 0.0))
    box = bpy.context.active_object
    box.rotation_euler = (0, 0, math.radians(24))
    box.data.materials.append(mat_plank)

    # 顶盖十字木条与黄铜锁扣
    for ang in (24, 114):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0, 0, 0.69))
        bar = bpy.context.active_object
        bar.scale = (0.72, 0.11, 0.05)
        bar.rotation_euler = (0, 0, math.radians(ang))
        bar.data.materials.append(mat_trim)

    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.13, depth=0.10, location=(0, 0, 0.72))
    latch = bpy.context.active_object
    latch.data.materials.append(mat_brass)


def build_gear(bpy, helpers):
    make_mat = helpers["make_mat"]
    mat_brass = make_mat("BrassGear", (0.80, 0.59, 0.23, 1.0), metallic=0.65, roughness=0.32)
    mat_iron = make_mat("DarkIron", (0.24, 0.26, 0.29, 1.0), metallic=0.70, roughness=0.45)

    # 齿轮主体盘 + 外圈锯齿
    bpy.ops.mesh.primitive_cylinder_add(vertices=32, radius=0.86, depth=0.22, location=(0, 0, 0))
    bpy.context.active_object.data.materials.append(mat_brass)

    teeth = 10
    for i in range(teeth):
        a = (i / teeth) * math.pi * 2.0
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(math.cos(a) * 0.96, math.sin(a) * 0.96, 0))
        t = bpy.context.active_object
        t.scale = (0.18, 0.14, 0.11)
        t.rotation_euler = (0, 0, a)
        t.data.materials.append(mat_brass)

    # 内凹轮毂与深色轴套
    bpy.ops.mesh.primitive_torus_add(major_segments=32, minor_segments=10, major_radius=0.58, minor_radius=0.07, location=(0, 0, 0.11))
    bpy.context.active_object.data.materials.append(mat_brass)

    bpy.ops.mesh.primitive_cylinder_add(vertices=24, radius=0.28, depth=0.30, location=(0, 0, 0.02))
    bpy.context.active_object.data.materials.append(mat_iron)

    bpy.ops.mesh.primitive_cylinder_add(vertices=20, radius=0.12, depth=0.36, location=(0, 0, 0.04))
    bpy.context.active_object.data.materials.append(mat_brass)


BUILTIN_PRESETS = {
    "compass": build_compass,
    "crate": build_crate,
    "gear": build_gear,
}


def run_inside_blender():
    import bpy

    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(description="Blender 无界面三渲二描边图标生成器")
    parser.add_argument("--blender", default=None, help="供外部包装使用的参数，内部忽略")
    parser.add_argument("--preset", choices=list(BUILTIN_PRESETS.keys()), default="compass")
    parser.add_argument("--scene-script", default=None, help="自定义造型脚本，需定义 build_model(bpy, helpers)")
    parser.add_argument("--output", required=True, help="输出透明底 RGBA PNG 路径")
    parser.add_argument("--size", type=int, default=512)
    parser.add_argument("--line-thickness", type=float, default=4.5)
    parser.add_argument("--ink-color", default="#0A0604")
    parser.add_argument("--ortho", action="store_true", help="使用正交相机")
    parser.add_argument("--camera-tilt", type=float, default=9.0, help="俯拍倾角（度）")
    parser.add_argument("--samples", type=int, default=16)
    args = parser.parse_args(argv)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene

    avail_engines = [e.identifier for e in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    scene.render.engine = "BLENDER_EEVEE_NEXT" if "BLENDER_EEVEE_NEXT" in avail_engines else "BLENDER_EEVEE"
    if hasattr(scene, "eevee") and hasattr(scene.eevee, "taa_render_samples"):
        scene.eevee.taa_render_samples = args.samples

    scene.render.resolution_x = args.size
    scene.render.resolution_y = args.size
    scene.render.film_transparent = True
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.use_freestyle = True

    view_layer = scene.view_layers[0]
    view_layer.use_freestyle = True
    lineset = view_layer.freestyle_settings.linesets.new("InkOutline")
    lineset.select_silhouette = True
    lineset.select_border = True
    lineset.select_crease = True
    lineset.select_edge_mark = False
    lineset.linestyle.color = parse_hex_rgb(args.ink_color)
    lineset.linestyle.thickness = args.line_thickness

    def make_mat(name: str, color_rgba: tuple, metallic: float = 0.1, roughness: float = 0.55):
        mat = bpy.data.materials.new(name)
        mat.use_nodes = True
        bsdf = mat.node_tree.nodes.get("Principled BSDF")
        if bsdf:
            bsdf.inputs["Base Color"].default_value = color_rgba
            bsdf.inputs["Metallic"].default_value = metallic
            bsdf.inputs["Roughness"].default_value = roughness
        return mat

    helpers = {"make_mat": make_mat}

    if args.scene_script:
        spec = importlib.util.spec_from_file_location("custom_scene_mod", args.scene_script)
        mod = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(mod)
        if not hasattr(mod, "build_model"):
            raise AttributeError(f"{args.scene_script} 必须定义 build_model(bpy, helpers)")
        mod.build_model(bpy, helpers)
    else:
        BUILTIN_PRESETS[args.preset](bpy, helpers)

    # 统一三点/双光柔和照明
    bpy.ops.object.light_add(type="SUN", location=(-3, 3, 5))
    sun = bpy.context.active_object
    sun.data.energy = 3.2
    sun.rotation_euler = (math.radians(32), math.radians(-24), 0)

    bpy.ops.object.light_add(type="AREA", location=(3, -2, 4))
    fill = bpy.context.active_object
    fill.data.energy = 80.0
    fill.data.color = (0.85, 0.92, 1.0)

    # 2.5D 俯拍相机
    tilt = math.radians(args.camera_tilt)
    dist = 3.7
    bpy.ops.object.camera_add(location=(0.0, -math.sin(tilt) * dist, math.cos(tilt) * dist))
    cam = bpy.context.active_object
    cam.rotation_euler = (tilt, 0.0, 0.0)
    if args.ortho:
        cam.data.type = "ORTHO"
        cam.data.ortho_scale = 2.85
    else:
        cam.data.lens = 42.0
    scene.camera = cam

    out_abs = os.path.abspath(args.output)
    os.makedirs(os.path.dirname(out_abs), exist_ok=True)
    scene.render.filepath = out_abs
    bpy.ops.render.render(write_still=True)
    print(f"Blender 2D 图标渲染完成 -> {out_abs}")


if __name__ == "__main__":
    try:
        import bpy  # noqa: F401
        IN_BLENDER = True
    except ImportError:
        IN_BLENDER = False

    if IN_BLENDER:
        run_inside_blender()
    else:
        run_wrapper()
