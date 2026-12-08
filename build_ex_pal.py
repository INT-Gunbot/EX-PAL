"""Reconstruct the EX-PAL shown in BV1VN41177VT in an empty Blender scene."""

from math import cos, pi, radians, sin
import json
from pathlib import Path

import bmesh
import bpy
from mathutils import Vector


OUTPUT = Path(__file__).resolve().parent
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.preferences.filepaths.save_version = 0
scene = bpy.context.scene


def collection(name):
    group = bpy.data.collections.new(name)
    scene.collection.children.link(group)
    return group


def adopt(obj, group):
    group.objects.link(obj)
    for old in tuple(obj.users_collection):
        if old != group:
            old.objects.unlink(obj)
    return obj


def material(name, rgb, metallic=0, roughness=.42, emission=0):
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (*rgb, 1)
    mat.use_nodes = True
    shader = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    shader.inputs["Base Color"].default_value = (*rgb, 1)
    shader.inputs["Metallic"].default_value = metallic
    shader.inputs["Roughness"].default_value = roughness
    shader.inputs["Emission Color"].default_value = (*rgb, 1)
    shader.inputs["Emission Strength"].default_value = emission
    return mat


body = collection("EX-PAL • Armor")
face = collection("EX-PAL • Expression")
controls = collection("EX-PAL • Rig")
studio = collection("Studio • Cameras and lights")
silver = material("Satin aluminum", (.47, .51, .55), .88, .31)
trim = material("Machined silver edges", (.64, .69, .73), .96, .20)
red = material("Red enamel over metal", (.37, .061, .050), .52, .26)
dark = material("Graphite anodized metal", (.044, .055, .063), .70, .35)
black = material("Recessed black", (.014, .021, .022), .13, .4)
sole = material("Dark steel soles", (.10, .12, .123), .35, .48)
cyan = material("Ice blue display", (.41, .75, .78), .06, .30, .43)
ink = material("Face • charcoal", (.008, .018, .022), 0, .55)
white = material("Eye catchlights", (.83, .97, 1), 0, .38, .45)
shades_frame = material("Sunglasses • gunmetal frame", (.10, .15, .18), .64, .30)
shades_lens = material("Sunglasses • smoke blue lenses", (.012, .029, .056), .25, .24)
shades_glint = material("Sunglasses • reflected light", (.25, .48, .61), .18, .30)
bindings = []


def mesh(name, points, faces, mat, bone=None, width=.02, group=body):
    data = bpy.data.meshes.new(name)
    data.from_pydata(points, [], faces)
    data.update()
    bm = bmesh.new()
    bm.from_mesh(data)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    bm.to_mesh(data)
    bm.free()
    obj = bpy.data.objects.new(name, data)
    group.objects.link(obj)
    finish(obj, mat, bone, width)
    return obj


def finish(obj, mat, bone, width):
    obj.data.materials.append(mat)
    if width:
        bevel = obj.modifiers.new("Edge radius", "BEVEL")
        bevel.width = width
        bevel.segments = 3
        normal = obj.modifiers.new("Weighted corner normals", "WEIGHTED_NORMAL")
        normal.keep_sharp = True
    if bone:
        bindings.append((obj, bone))


def prism(name, bottom, top, mat, bone=None, width=.02):
    n = len(bottom)
    faces = [tuple(reversed(range(n))), tuple(range(n, 2*n))]
    for i in range(n):
        j = (i+1) % n
        faces.append((i, j, n+j, n+i))
    return mesh(name, bottom+top, faces, mat, bone, width, group=body if bone else studio)


def outline(x1, x2, y1, y2, z, c):
    return [(x1+c,y1,z), (x2-c,y1,z), (x2,y1+c,z), (x2,y2-c,z),
            (x2-c,y2,z), (x1+c,y2,z), (x1,y2-c,z), (x1,y1+c,z)]


def hull(name, lower, upper, mat, bone, width=.014):
    return prism(name, outline(*lower), outline(*upper), mat, bone, width)


def block(name, center, size, mat, bone=None, width=.018, direction=None):
    bpy.ops.mesh.primitive_cube_add(size=1, location=center)
    obj = adopt(bpy.context.object, body if bone else studio)
    obj.name = name
    obj.dimensions = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    if direction is not None:
        obj.rotation_euler = Vector(direction).to_track_quat("Z", "Y").to_euler()
    finish(obj, mat, bone, width)
    return obj


def cylinder(name, start, end, radius, mat, bone, radius2=None, width=.013):
    a, b = Vector(start), Vector(end)
    bpy.ops.mesh.primitive_cone_add(vertices=48, radius1=radius,
                                    radius2=radius if radius2 is None else radius2,
                                    depth=(b-a).length, location=(a+b)/2)
    obj = adopt(bpy.context.object, body)
    obj.name = name
    obj.rotation_euler = (b-a).to_track_quat("Z", "Y").to_euler()
    for poly in obj.data.polygons:
        poly.use_smooth = len(poly.vertices) == 4
    finish(obj, mat, bone, width)
    return obj


def ring(name, start, end, section, mat, bone):
    """Revolve a closed (depth fraction, radius) profile around a hinge."""
    start, end = Vector(start), Vector(end)
    axis = end-start
    orientation = axis.to_track_quat("Z", "Y")
    n = 32
    vertices = []
    for depth, radius in section:
        for i in range(n):
            a = 2*pi*i/n
            offset = orientation @ Vector((radius*cos(a),radius*sin(a),0))
            vertices.append(start+depth*axis+offset)
    faces = []
    for k in range(len(section)):
        next_ring = ((k+1) % len(section))*n
        for i in range(n):
            j = (i+1) % n
            faces.append((k*n+i,k*n+j,next_ring+j,next_ring+i))
    return mesh(name,vertices,faces,mat,bone,.003)


def plate(name, profile, front, back, mat, bone, width=.022):
    return prism(name, [(x,front,z) for x,z in profile],
                 [(x,back,z) for x,z in profile], mat, bone, width)


# Side pods share the depth of the face housing. The central hull and chest
# are modeled as separate chamfered shells, with a short step at the waist.
block("Waist crossmember", (0,.08,.81), (.81,.52,.26), silver, "Body", .042)
block("Pelvis center insert", (0,-.197,.72), (.245,.105,.23), trim, "Body", .027)
hull("Main chassis", (-.49,.49,-.31,.61,.81,.08),
     (-.52,.52,-.45,.64,1.73,.085), dark, "Body", .026)
hull("Chest • graphite shoulder collar", (-.49,.49,-.976,.38,1.05,.10),
     (-.56,.56,-.927,.42,1.615,.13), black, "Body", .022)
chest_base = outline(-.382,.382,-1.187,-.866,1.03,.077)
chest_ridge = outline(-.435,.435,-1.224,-.882,1.48,.078)
chest_top = outline(-.37,.37,-1.131,-.892,1.601,.065)
chest_faces = [tuple(reversed(range(8))),tuple(range(16,24))]
for row in (0,8):
    chest_faces += [(row+i,row+(i+1)%8,row+8+(i+1)%8,row+8+i) for i in range(8)]
mesh("Chest • sloped silver housing",chest_base+chest_ridge+chest_top,
     chest_faces,silver,"Body",.014)
for label,z0,z1,w0,w1 in [
        ("Upper",1.273,1.466,.318,.331),("Lower",1.065,1.261,.278,.317)]:
    corners = [(-w0,z0),(w0,z0),(w1,z1),(-w1,z1)]
    prism(f"Chest • {label} hatch",
          [(x,-1.195-(z-1.03)*.082,z) for x,z in corners],
          [(x,-1.174-(z-1.03)*.082,z) for x,z in corners],trim,"Body",.009)
# The face broadens toward its lower edge and wraps onto two shallow facets.
lower_face = [(-.55,-.445,1.61),(-.49,-.624,1.61),(-.168,-.701,1.61),
              (.168,-.701,1.61),(.49,-.624,1.61),(.55,-.445,1.61),
              (.50,.47,1.61),(.41,.62,1.61),(-.41,.62,1.61),(-.50,.47,1.61)]
upper_face = [(-.465,-.300,2.18),(-.423,-.449,2.18),(-.147,-.522,2.18),
              (.147,-.522,2.18),(.423,-.449,2.18),(.465,-.300,2.18),
              (.44,.48,2.18),(.34,.60,2.18),(-.34,.60,2.18),(-.44,.48,2.18)]
prism("Head • three-facet housing", lower_face, upper_face, dark, "Head", .027)
plate("Rear • silver frame",
      [(-.42,.98),(.42,.98),(.45,1.97),(.37,2.15),
       (-.37,2.15),(-.45,1.97)], .595,.673,silver,"Body",.024)
plate("Rear • graphite insert",
      [(-.343,1.045),(.343,1.045),(.367,1.94),(.307,2.085),
       (-.307,2.085),(-.367,1.94)], .662,.687,black,"Body",.014)


def screen_point(pane, u, v, raised=0):
    index = pane+1
    bottom = Vector(lower_face[index]).lerp(Vector(lower_face[index+1]), u)
    top = Vector(upper_face[index]).lerp(Vector(upper_face[index+1]), u)
    point = bottom.lerp(top, v)
    point.y -= .012+raised
    return point


def decal(name, pane, uv, mat, raised):
    pts = [screen_point(pane,u,v,raised) for u,v in uv]
    center = sum(pts, Vector()) / len(pts)
    obj = mesh(name, [co-center for co in pts], [tuple(range(len(pts)))],
               mat, "Head", 0, face)
    obj.location = center
    return obj


def ellipse(u, v, rx, ry):
    return [(u+rx*cos(i*pi/24), v+ry*sin(i*pi/24)) for i in range(48)]

def face_variant(name, expression, pane, points, material=ink, raised=.008):
    obj = decal(name, pane, points, material, raised)
    obj["desktop_expression"] = expression
    obj.hide_render = True
    obj.hide_set(True)


open_features, closed_features = [], []
for i in range(3):
    decal(f"Screen panel {i+1}", i,
          [(.09,.08),(.89,.08),(.945,.135),(.94,.90),
           (.87,.935),(.12,.935),(.062,.89),(.055,.14)],cyan,0)
for i in (0,2):
    open_features.append(decal(f"Eye {i}",i,ellipse(.5,.365,.368,.217),ink,.006))
    open_features.append(decal(f"Catchlight {i}",i,ellipse(.602,.455,.078,.046),white,.009))
    arc = [(j*pi/30) for j in range(31)]
    smile = [(.5+.326*cos(a), .30+.185*sin(a)) for a in arc]
    smile += [(.5+.278*cos(a), .30+.152*sin(a)) for a in reversed(arc)]
    closed_features.append(decal(f"Smiling eye {i}",i,smile,ink,.008))
decal("Small smiling mouth",1,
      [(.352,.326),(.648,.326),(.625,.205),(.578,.149),
       (.5,.131),(.422,.149),(.375,.205)],ink,.008)

for i in (0, 2):
    inward = 1 if i == 0 else -1
    face_variant(f"Sleepy eye {i}", 5, i,
                 [(.17,.43),(.83,.43),(.76,.32),(.64,.29),(.34,.29),(.24,.33)])
    face_variant(f"Surprise eye {i}", 6, i, ellipse(.50,.47,.25,.29))
    face_variant(f"Surprise glint {i}", 6, i, ellipse(.57,.58,.065,.047), white, .010)
    face_variant(f"Puzzled eye {i}", 7, i, ellipse(.50+.12*inward,.43,.20,.24))
    face_variant(f"Puzzled brow {i}", 7, i,
                 [(.24,.78-.06*inward),(.74,.78+.06*inward),
                  (.73,.72+.06*inward),(.25,.72-.06*inward)])
    face_variant(f"Angry eye {i}", 8, i,
                 [(.16,.56+.12*inward),(.84,.56-.12*inward),
                  (.76,.30),(.55,.23),(.35,.23),(.23,.32)])
    face_variant(f"Angry glint {i}", 8, i, ellipse(.49,.33,.055,.028), white, .010)
face_variant("Sleepy mouth", 25, 1, ellipse(.5,.235,.115,.094))
face_variant("Surprise mouth", 26, 1, ellipse(.5,.255,.164,.151))
face_variant("Puzzled mouth", 27, 1, [(.35,.22),(.54,.29),(.67,.24),(.64,.18),(.53,.23),(.36,.17)])
face_variant("Angry mouth", 28, 1, [(.27,.18),(.38,.29),(.62,.29),(.73,.18),(.65,.15),(.57,.22),(.43,.22),(.35,.15)])

for i in (0, 2):
    face_variant(f"Sunglasses frame {i}", 9, i,
                 [(.02,.65),(.11,.72),(.89,.72),(.98,.65),(.86,.37),
                  (.74,.31),(.26,.31),(.14,.37)], shades_frame, .018)
    face_variant(f"Sunglasses lens {i}", 9, i,
                 [(.10,.64),(.16,.67),(.84,.67),(.90,.64),(.79,.40),
                  (.70,.36),(.30,.36),(.21,.40)], shades_lens, .022)
    face_variant(f"Sunglasses glint {i}", 9, i,
                 [(.20,.62),(.29,.62),(.43,.43),(.34,.43)], shades_glint, .025)
face_variant("Sunglasses bridge", 9, 1,
             [(-.04,.57),(1.04,.57),(1.04,.65),(-.04,.65)], shades_frame, .018)
face_variant("Sunglasses smirk", 29, 1,
             [(.32,.23),(.48,.20),(.62,.23),(.73,.30),(.66,.19),(.57,.15),(.43,.15)], ink)
face_variant("Speech mouth · closed", 10, 1, ellipse(.5,.238,.177,.025))
face_variant("Speech mouth · half open", 11, 1, ellipse(.5,.242,.205,.081))
face_variant("Speech mouth · open", 12, 1, ellipse(.5,.258,.194,.145))

for side, suffix in [(-1,"R"),(1,"L")]:
    arm = f"Shoulder.{suffix}"
    wrist = f"Wrist.{suffix}"
    thigh = f"Hip.{suffix}"
    shin = f"Knee.{suffix}"
    foot = f"Foot.{suffix}"
    x = lambda value: side*value
    pod_z = 1.904
    cylinder(f"Temple mount.{suffix}", (x(.46),.025,pod_z),
             (x(.668),.025,pod_z),.105,dark,"Head")
    cylinder(f"Red temple cylinder.{suffix}", (x(.672),.536,pod_z),
             (x(.672),-.323,pod_z),.168,red,"Head",.182,.028)
    ring(f"Temple • hollow silver bezel.{suffix}",(x(.672),-.320,pod_z),
         (x(.672),-.516,pod_z),[(0,.177),(.49,.169),(1,.136),(1,.073),
                               (.80,.061),(.06,.061),(0,.062)],trim,"Head")
    cylinder(f"Temple recessed interior.{suffix}", (x(.672),-.338,pod_z),
             (x(.672),-.345,pod_z),.062,black,"Head",width=.003)
    ring(f"Rear temple rim.{suffix}",(x(.672),.515,pod_z),(x(.672),.584,pod_z),
         [(0,.158),(.66,.154),(1,.129),(1,.090),(.10,.082),(0,.084)],red,"Head")
    cylinder(f"Rear temple recess.{suffix}",(x(.672),.538,pod_z),
             (x(.672),.546,pod_z),.084,dark,"Head",width=.004)
    block(f"Angled antenna.{suffix}", (x(.568),.158,2.285),
          (.103,.242,.59), dark, "Head", .014, (x(.42),.22,.90))

    cylinder(f"Shoulder axle.{suffix}", (x(.47),.015,1.49),
             (x(.66),.015,1.49),.167,dark,arm)
    block(f"Arm beam.{suffix}", (x(.985),.102,1.503),
          (.866,.65,.365),dark,arm,.025)
    block(f"Arm inset.{suffix}", (x(.981),-.236,1.515),
          (.768,.035,.255),trim,arm,.025)
    block(f"Arm lower seam.{suffix}", (x(.995),-.164,1.328),
          (.714,.12,.045),dark,arm,.009)
    wrist_outline = [(x(a),z) for a,z in [(1.335,1.302),(1.585,1.302),
                     (1.716,1.827),(1.667,1.874),(1.35,1.868),(1.29,1.807)]]
    plate(f"Red wrist casing.{suffix}",wrist_outline,-.288,.550,red,wrist,.036)
    center = Vector((x(1.493),0,1.588))
    for label, factor, front, back, mat in [
            ("Silver wrist rim",.94,-.326,-.27,trim),
            ("Black wrist panel",.72,-.346,-.317,black)]:
        profile = [(center.x+(a-center.x)*factor,center.z+(z-center.z)*factor)
                   for a,z in wrist_outline]
        plate(f"{label}.{suffix}",profile,front,back,mat,wrist,.022)
    ring(f"Wrist socket.{suffix}",(x(1.503),-.348,1.676),(x(1.503),-.403,1.676),
         [(0,.073),(.72,.067),(1,.051),(1,.032),(.13,.029),(0,.029)],sole,wrist)
    block(f"Outer wrist tab.{suffix}", (x(1.692),.113,1.352),
          (.286,.440,.114),silver,wrist,.019)

    center_x = x(.369)
    def leg_ring(w, y1, y2, z, clip):
        return (center_x-w/2,center_x+w/2,y1,y2,z,clip)

    hull(f"Upper leg • silver case.{suffix}", leg_ring(.421,-.134,.418,.477,.045),
         leg_ring(.461,-.16,.391,.965,.053),silver,thigh)
    hull(f"Upper leg • red shield.{suffix}", leg_ring(.418,-.326,-.11,.475,.055),
         leg_ring(.504,-.298,-.11,.925,.065),red,thigh,.025)
    cylinder(f"Knee axle.{suffix}", (center_x-.252,.086,.472),
             (center_x+.252,.086,.472),.097,silver,shin,width=.01)
    for end in (-1,1):
        ring(f"Hollow hinge cap {end}.{suffix}",(center_x+end*.225,.086,.472),
             (center_x+end*.276,.086,.472),
             [(0,.123),(.7,.121),(1,.105),(1,.069),(.17,.063),(0,.063)],trim,shin)
    hull(f"Lower leg link.{suffix}",leg_ring(.32,-.11,.31,.20,.032),
         leg_ring(.344,-.135,.365,.465,.042),dark,shin)

    def track_profile(radius):
        front = [(-.495+radius*cos(a),.179+radius*sin(a))
                 for a in (pi/2+j*pi/16 for j in range(17))]
        back = [(.246+radius*cos(a),.179+radius*sin(a))
                for a in (-pi/2+j*pi/16 for j in range(17))]
        return front+back

    def track_mesh(name, radius, offset_a, offset_b, mat, bevel):
        section = track_profile(radius)
        prism(name,[(center_x+offset_a,y,z) for y,z in section],
              [(center_x+offset_b,y,z) for y,z in section],mat,foot,bevel)

    track_mesh(f"Continuous rubber tread.{suffix}",.124,-.238,.238,sole,.017)
    for end in (-1,1):
        track_mesh(f"Track side rail {end}.{suffix}",.098,.225*end,.243*end,trim,.009)
        track_mesh(f"Track side inset {end}.{suffix}",.073,.24*end,.249*end,black,.006)
    fender = [(-.488,.258),(-.458,.309),(.002,.459),(.246,.381),(.255,.302),
              (.128,.315),(-.438,.246)]
    prism(f"Red sloped track guard.{suffix}",
          [(center_x-.251,y,z) for y,z in fender],
          [(center_x+.251,y,z) for y,z in fender],red,foot,.016)


controller_shell = material("Controller • cyan polymer", (.025,.56,.62), .15, .34)
controller_inset = material("Controller • dark teal inset", (.012,.075,.083), .16, .48)
controller_key = material("Controller • cyan keys", (.12,.69,.71), .14, .35)
controller_light = material("Controller • lit keys", (.54,1,.87), 0, .3, 1.2)
controller_parts = []


def controller_shape(name, profile, back, front, mat, channel=40):
    def layer(depth):
        return [(u, -1.51+.50*v-.866*depth, 1.27+.866*v+.50*depth) for u,v in profile]

    part = prism(name,layer(back),layer(front),mat,"Body",.002)
    part["desktop_expression"] = channel
    controller_parts.append((part, channel))


def controller_square(name, x, y, size, back, front, mat, channel=40):
    h = size/2
    controller_shape(name,[(x-h,y-h),(x+h,y-h),(x+h,y+h),(x-h,y+h)],
                     back,front,mat,channel)


controller_shape("Pixel gamepad • shell",
                 [(-.50,-.125),(-.45,-.125),(-.45,-.165),(-.34,-.165),(-.34,-.115),
                  (.34,-.115),(.34,-.165),(.45,-.165),(.45,-.125),(.50,-.125),(.50,.075),
                  (.45,.075),(.45,.135),(-.45,.135),(-.45,.075),(-.50,.075)],
                 -.07,.018,controller_shell)
controller_shape("Pixel gamepad • inset",
                 [(-.413,-.083),(.413,-.083),(.413,.087),(-.413,.087)],.018,.027,controller_inset)
controller_shape("Pixel gamepad • D-pad",
                 [(-.345,-.021),(-.275,-.021),(-.275,-.073),(-.226,-.073),(-.226,-.021),
                  (-.157,-.021),(-.157,.025),(-.226,.025),(-.226,.075),(-.275,.075),
                  (-.275,.025),(-.345,.025)],.027,.05,controller_key)
for x,y in [(.18,0),(.25,.052),(.25,-.052),(.32,0)]:
    controller_square("Pixel gamepad • face key",x,y,.053,.027,.05,controller_key)
controller_square("Pixel gamepad • power marker",0,.033,.043,.027,.036,controller_key)
controller_square("Pixel gamepad • directional flash",-.251,.047,.045,.05,.052,controller_light,41)
controller_square("Pixel gamepad • face key flash",.32,0,.051,.05,.052,controller_light,42)

popcorn_red = material("Popcorn • red carton", (.62,.039,.032), 0, .54)
popcorn_ivory = material("Popcorn • ivory stripes", (.93,.82,.58), 0, .52)
popcorn_gold = material("Popcorn • butter", (.98,.63,.19), 0, .61)
popcorn_parts = []
bucket_center = -1.46
for index in range(12):
    lower = [(.23*cos(index*2*pi/12),bucket_center+.20*sin(index*2*pi/12),.91)]
    other = (index+1)*2*pi/12
    lower.append((.23*cos(other),bucket_center+.20*sin(other),.91))
    upper = [(x*(.32/.23),bucket_center+(y-bucket_center)*1.38,1.36) for x,y,_ in lower]
    mat = popcorn_red if index % 2 else popcorn_ivory
    popcorn_parts.append(mesh(f"Popcorn carton stripe {index}",lower+upper,[(0,1,3,2)],mat,"Body",0))
popcorn_parts.append(cylinder("Popcorn carton base",(0,bucket_center,.90),(0,bucket_center,.933),.23,popcorn_red,"Body",width=.005))
popcorn_parts.append(cylinder("Popcorn carton rim",(0,bucket_center,1.342),(0,bucket_center,1.375),.323,popcorn_ivory,"Body",width=.008))
for i,(x,y,z) in enumerate([(-.19,-.09,1.39),(-.05,-.15,1.41),(.12,-.12,1.40),(.20,.012,1.40),
                            (-.17,.06,1.42),(-.04,.02,1.46),(.08,.07,1.43),(.14,.16,1.40),(-.07,.15,1.42)]):
    popcorn_parts.append(block(f"Popcorn kernel {i}",(x,bucket_center+y,z),(.15,.127,.10),
                               popcorn_gold if i % 3 == 0 else popcorn_ivory,"Body",.027))
for part in popcorn_parts:
    part["desktop_expression"] = 43
    controller_parts.append((part,43))

# Bone rest axes align to the model axes, so R X/Y/Z in local mode acts
# about the marked mechanical hinge. Every shell is rigidly bone-parented.
armature = bpy.data.armatures.new("EX-PAL mechanical skeleton")
rig = bpy.data.objects.new("EX-PAL • Pose controls",armature)
controls.objects.link(rig)
rig.show_in_front = True
armature.display_type = "STICK"
bpy.context.view_layer.objects.active = rig
bpy.ops.object.select_all(action="DESELECT")
rig.select_set(True)
bpy.ops.object.mode_set(mode="EDIT")


def joint(name, point, parent=None, length=.24):
    bone = armature.edit_bones.new(name)
    bone.head = point
    bone.tail = Vector(point)+Vector((0,length,0))
    if parent:
        bone.parent = armature.edit_bones[parent]


joint("Root",(0,0,0),length=.5)
joint("Body",(0,.09,.85),"Root",.37)
joint("Head",(0,.02,1.61),"Body",.36)
for side, suffix in [(-1,"R"),(1,"L")]:
    joint(f"Shoulder.{suffix}",(side*.55,.025,1.49),"Body",.32)
    joint(f"Wrist.{suffix}",(side*1.332,.026,1.506),f"Shoulder.{suffix}",.24)
    joint(f"Hip.{suffix}",(side*.369,.09,.884),"Root")
    joint(f"Knee.{suffix}",(side*.369,.086,.472),f"Hip.{suffix}")
    joint(f"Foot.{suffix}",(side*.369,.072,.195),f"Knee.{suffix}",.32)
bpy.ops.object.mode_set(mode="OBJECT")
bpy.context.view_layer.update()
for obj,bone in bindings:
    rest = obj.matrix_world.copy()
    obj.parent = rig
    obj.parent_type = "BONE"
    obj.parent_bone = bone
    obj.matrix_world = rest

rig["Smile eyes"] = 0.0
rig.id_properties_ui("Smile eyes").update(min=0,max=1,description="0 = open, 1 = smiling arc")
for objects, expression in [(open_features,"1 - smile"),(closed_features,"smile")]:
    for obj in objects:
        for axis in range(3):
            driver = obj.driver_add("scale",axis).driver
            var = driver.variables.new()
            var.name = "smile"
            var.targets[0].id = rig
            var.targets[0].data_path = '["Smile eyes"]'
            driver.expression = expression


def animate(bone, keys, frame_map=lambda frame: frame):
    pose = rig.pose.bones[bone]
    pose.rotation_mode = "XYZ"
    for frame, degrees in keys:
        if bone == "Head":
            pitch, roll, yaw = degrees
            degrees = (pitch, roll, max(-5, min(5, yaw)))
        pose.rotation_euler = tuple(radians(a) for a in degrees)
        pose.keyframe_insert("rotation_euler",frame=frame_map(frame),group=bone)


def greeting_frame(frame):
    return 1+round((frame-1)*2.5)


scene.render.fps = 60
for side, suffix in [(-1,"R"),(1,"L")]:
    shoulder = [(1,(0,side*38,0)),(29,(0,side*32,0)),
                (75,(0,side*38,0)),(168,(0,side*38,0))]
    wrist = [(1,(0,side*-1,0)),(29,(0,side*-7,0)),
             (75,(0,side*-1,0)),(168,(0,side*-1,0))]
    if side == 1:
        shoulder[1] = (29,(0,16,-5))
        shoulder.insert(2,(62,(0,18,-4)))
        shoulder[3] = (83,(0,38,0))
        wrist[1:2] = [(29,(0,-39,-5)),(38,(0,23,3)),(47,(0,-44,-5)),
                      (55,(0,20,3)),(64,(0,-34,-4))]
        wrist[-2] = (83,(0,-1,0))
    animate(f"Shoulder.{suffix}",shoulder,greeting_frame)
    animate(f"Wrist.{suffix}",wrist,greeting_frame)
    animate(f"Hip.{suffix}",[(1,(0,0,0)),(104,(0,0,0)),(114,(-12,0,0)),
                             (128,(0,0,0)),(168,(0,0,0))],greeting_frame)
    animate(f"Knee.{suffix}",[(1,(0,0,0)),(104,(0,0,0)),(114,(23,0,0)),
                              (128,(0,0,0)),(168,(0,0,0))],greeting_frame)
    animate(f"Foot.{suffix}",[(1,(0,0,0)),(104,(0,0,0)),(114,(-11,0,0)),
                              (128,(0,0,0)),(168,(0,0,0))],greeting_frame)

animate("Head",[(1,(0,0,0)),(15,(-5,0,-6)),(38,(-3,0,8)),(76,(0,0,0)),
                (100,(0,0,0)),(114,(9,0,0)),(128,(-3,0,0)),(148,(0,0,0)),(168,(0,0,0))],
        greeting_frame)
animate("Body",[(1,(0,0,0)),(46,(0,-4,0)),(83,(0,0,0)),(168,(0,0,0))],greeting_frame)
root = rig.pose.bones["Root"]
for frame,z in [(1,0),(104,0),(114,-.01225),(128,0),(168,0)]:
    root.location.z = z
    root.keyframe_insert("location",frame=greeting_frame(frame),group="Root")
for frame,value in [(1,0),(20,0),(22,1),(66,1),(68,0),(102,0),(104,1),
                    (119,1),(121,0),(145,0),(147,1),(149,1),(151,0),(168,0)]:
    rig["Smile eyes"] = value
    rig.keyframe_insert(data_path='["Smile eyes"]',frame=greeting_frame(frame),group="Face")

clips = {"wave":{"start":1,"count":206}, "nod":{"start":245,"count":78}}


def pet_clip(name, start, duration, head, body_keys=(), shoulder=(), lift=(), eyes=()):
    clips[name] = {"start":start,"count":duration}
    shift = lambda offset: start+offset
    neutral = (0,0,0)
    for bone, keys, pose in [("Head",head,neutral),("Body",body_keys,neutral)]:
        animate(bone,[(0,pose),*keys,(duration,pose)],shift)
    for side,suffix in [(-1,"R"),(1,"L")]:
        poses = [(offset,(0,side*angle,0)) for offset,angle in shoulder]
        animate(f"Shoulder.{suffix}",[(0,(0,side*38,0)),*poses,
                                      (duration,(0,side*38,0))],shift)
    for offset,height in [(0,0),*lift,(duration,0)]:
        root.location.z = height
        root.keyframe_insert("location",frame=shift(offset),group="Root")
    for offset,value in [(0,0),*eyes,(duration,0)]:
        rig["Smile eyes"] = value
        rig.keyframe_insert(data_path='["Smile eyes"]',frame=shift(offset),group="Face")


pet_clip("idle",421,132,[(34,(-2,0,-3)),(72,(1,0,3)),(106,(0,0,0))],
         [(43,(-1,0,0)),(92,(1,0,0))],eyes=[(64,0),(67,1),(71,1),(74,0)])
pet_clip("curious",555,108,[(23,(-4,5,-9)),(52,(-2,6,-11)),(78,(2,-3,7))],
         [(38,(0,3,-6)),(75,(0,-2,3))],[(38,40),(78,36)])
pet_clip("cheer",665,90,[(17,(8,0,0)),(37,(-8,0,0)),(60,(5,0,0))],
         [(17,(6,0,0)),(37,(-5,0,0)),(60,(5,0,0))],
         [(16,47),(26,19),(40,17),(61,46),(71,33)],
         [(19,0),(37,.32),(56,0),(66,0)],
         [(15,0),(18,1),(55,1),(62,0)])
pet_clip("sleepy",757,144,[(32,(5,0,-2)),(62,(8,1,-3)),(82,(9,1,-3)),
                            (104,(-6,-3,2)),(117,(3,0,0))],
         [(40,(3,0,0)),(84,(5,0,-2)),(110,(-2,0,0))],
         [(38,45),(85,47),(109,31)],eyes=[(28,0),(34,1),(89,1),(96,0)])

pet_clip("scan",903,144,[(22,(-3,0,-9)),(45,(-3,0,-12)),(72,(-4,0,6)),
                         (96,(-3,0,12)),(116,(-2,0,9))],
         [(38,(0,0,-14)),(94,(0,0,14))])
pet_clip("stretch",1049,126,[(30,(-9,0,0)),(57,(-12,0,0)),(92,(3,0,0))],
         [(45,(-4,0,0)),(90,(4,0,0))],[(35,30),(58,29),(80,30),(99,44)],
         eyes=[(25,0),(30,1),(82,1),(92,0)])
pet_clip("surprise",1177,96,[(9,(-7,0,0)),(22,(-9,0,1)),(45,(6,0,-4)),
                             (65,(-3,0,0))],
         [(14,(-7,0,0)),(37,(6,0,0)),(58,(-2,0,0))],
         [(10,35),(26,34),(50,45),(68,35)],[(8,0),(19,.18),(36,0)])
pet_clip("dance",1275,180,[(23,(-4,4,-5)),(49,(-3,-4,6)),(74,(-4,4,-6)),
                           (102,(-4,-4,5)),(130,(-3,4,-5)),(155,(-3,-3,4))],
         [(24,(0,7,-5)),(51,(0,-7,5)),(76,(0,7,-5)),(102,(0,-6,5)),
          (128,(0,5,-4)),(153,(0,-4,3))],
         [(20,24),(47,44),(71,23),(99,43),(126,24),(154,42)],
         eyes=[(12,0),(18,1),(150,1),(164,0)])

sixseven_start = 1457
sixseven_length = 156
pet_clip("sixseven",sixseven_start,sixseven_length,
         [(28,(-3,0,-3)),(48,(-1,2,3)),(69,(-3,-2,-3)),(90,(-1,2,3)),
          (111,(-3,-2,-3)),(130,(-1,2,2))],
         eyes=[(14,0),(20,1),(130,1),(140,0)])
for side,suffix in [(-1,"R"),(1,"L")]:
    shoulder_keys = [(0,(0,side*38,0))]
    wrist_keys = [(0,(0,-side,0))]
    for beat,offset in enumerate((23,40,57,74,91,108,125)):
        raised = (beat % 2 == 0) == (side == 1)
        height = 9 if raised else 33
        shoulder_keys.append((offset,(0,side*height,-side*74)))
        wrist_keys.append((offset,(-15 if raised else 13,side*(14 if raised else -9),
                                   side*20)))
    shoulder_keys.append((sixseven_length,(0,side*38,0)))
    wrist_keys.append((sixseven_length,(0,-side,0)))
    animate(f"Shoulder.{suffix}",shoulder_keys,lambda offset: sixseven_start+offset)
    animate(f"Wrist.{suffix}",wrist_keys,lambda offset: sixseven_start+offset)
    shoulder_pose = rig.pose.bones[f"Shoulder.{suffix}"]
    for offset,spread,reach,drop in [(0,0,0,0),(7,.025,-.115,-.105),
                                     (132,.025,-.115,-.105),(sixseven_length,0,0,0)]:
        shoulder_pose.location = (side*spread,reach,drop)
        shoulder_pose.keyframe_insert("location",frame=sixseven_start+offset,group=shoulder_pose.name)

pet_clip("bow",1615,120,[(22,(5,0,0)),(43,(10,0,0)),(71,(10,0,0)),(91,(-2,0,0))],
         [(20,(4,0,0)),(42,(9,0,0)),(68,(9,0,0)),(91,(1,0,0))],
         [(42,46),(70,46),(94,38)],eyes=[(28,0),(35,1),(73,1),(80,0)])
pet_clip("turn",1737,144,[(26,(-4,0,-5)),(62,(-2,0,5)),(100,(-2,0,-5))],
         shoulder=[(30,43),(104,43)])
animate("Root",[(1737,(0,0,0)),(1753,(0,0,0)),(1790,(0,0,125)),
                (1830,(0,0,282)),(1863,(0,0,360)),(1881,(0,0,360))])
pet_clip("glide",1883,138,[(30,(-4,0,4)),(65,(2,0,-3)),(104,(-2,0,0))],
         [(36,(-3,0,0)),(82,(3,0,0))],[(28,41),(92,42)])
for frame,y in [(1883,0),(1913,-.38),(1936,-.42),(1980,.39),(1998,.35),(2021,0)]:
    root.location = (0,y,0)
    root.keyframe_insert("location",frame=frame,group="Root")
pet_clip("peek",2023,144,[(27,(-4,-5,-4)),(49,(-2,-5,-4)),(86,(-4,5,4)),(111,(-2,5,4))],
         [(25,(0,-9,-6)),(48,(0,-8,-6)),(82,(0,9,6)),(110,(0,8,6))],
         [(40,44),(100,44)],eyes=[(38,0),(42,1),(103,1),(109,0)])
pet_clip("shimmy",2169,108,[(22,(-5,0,0)),(45,(-4,0,0)),(71,(-3,0,0))],
         [(16,(0,4,3)),(27,(0,-4,-3)),(39,(0,4,3)),(51,(0,-4,-3)),
          (63,(0,3,2)),(75,(0,-3,-2))],
         [(20,31),(34,45),(48,31),(62,45),(76,32),(91,39)],
         eyes=[(10,0),(15,1),(79,1),(86,0)])
pet_clip("music",2279,120,[(15,(-3,-4,0)),(30,(4,0,1)),(45,(-3,4,0)),(60,(4,0,-1)),
                           (75,(-3,-4,0)),(90,(4,0,1)),(105,(-3,4,0))],
         [(15,(0,-3,0)),(30,(0,0,0)),(45,(0,3,0)),(60,(0,0,0)),
          (75,(0,-3,0)),(90,(0,0,0)),(105,(0,3,0))],
         [(15,34),(30,40),(45,34),(60,40),(75,34),(90,40),(105,34)],
         eyes=[(12,0),(15,1),(106,1),(110,0)])

robot_dance_start = 2401
robot_dance_length = 480
pet_clip("robotdance", robot_dance_start, robot_dance_length,
         [(23,(6,0,0)),(36,(-3,5,-5)),(82,(-3,-5,5)),(120,(0,0,0)),
          (139,(-4,5,-4)),(169,(-4,-5,4)),(199,(-3,4,-3)),(229,(-4,-4,3)),
          (257,(7,0,0)),(270,(-8,0,0)),(289,(6,0,0)),(311,(-3,0,0)),
          (337,(-2,-4,4)),(372,(-2,4,-4)),(405,(-6,-5,3)),(448,(-6,-5,3))],
         [(23,(4,0,0)),(36,(0,-8,-9)),(82,(0,8,9)),(120,(0,0,0)),
          (139,(0,-4,-12)),(169,(0,4,12)),(199,(0,-4,-12)),(229,(0,4,12)),
          (257,(7,0,0)),(270,(-6,0,0)),(289,(7,0,0)),(311,(0,0,0)),
          (337,(0,8,13)),(372,(0,-8,-13)),(405,(-3,5,7)),(448,(-3,5,7))],
         eyes=[(23,0),(28,1),(107,1),(114,0),(257,0),(263,1),(446,1),(457,0)])

# Each arm hits a different angle on the beat. Positive elevation raises either arm.
for side, suffix, poses in [
    (-1,"R",[(23,-53,0,10),(36,10,14,-22),(57,10,14,-22),(82,-46,0,9),
             (102,-46,0,9),(120,-38,0,0),(139,17,9,-26),(150,17,9,-26),
             (169,-49,14,15),(180,-49,14,15),(199,9,10,-28),(210,9,10,-28),
             (229,-49,12,13),(257,-59,8,13),(270,19,4,22),(288,-23,5,-7),
             (311,-38,0,0),(337,-42,15,18),(372,9,-7,-25),(405,-49,5,13),
             (448,-49,5,13)]),
    (1,"L",[(23,-53,0,10),(36,-46,0,9),(57,-46,0,9),(82,10,14,-22),
            (102,10,14,-22),(120,-38,0,0),(139,-49,14,15),(150,-49,14,15),
            (169,17,9,-26),(180,17,9,-26),(199,-49,12,13),(210,-49,12,13),
            (229,9,10,-28),(257,-59,8,13),(270,19,4,22),(288,-23,5,-7),
            (311,-38,0,0),(337,9,-7,-25),(372,-42,15,18),(405,22,6,-21),
            (448,22,6,-21)])]:
    arm_keys = [(0,-38,0,1), *poses, (robot_dance_length,-38,0,1)]
    animate(f"Shoulder.{suffix}",
            [(robot_dance_start+frame,(0,-side*elevation,-side*aim))
             for frame,elevation,aim,_ in arm_keys])
    animate(f"Wrist.{suffix}",
            [(robot_dance_start+frame,(0,-side*wrist,0))
             for frame,_,_,wrist in arm_keys])

for offset, x, z in [(0,0,0),(23,0,0),(36,-.24,0),(57,-.24,0),(82,.24,0),
                     (103,.24,0),(120,0,0),(257,0,0),(270,0,.19),(289,0,0),
                     (311,0,0),(337,.19,0),(372,-.19,0),(405,0,0),(480,0,0)]:
    root.location = (x,0,z)
    root.keyframe_insert("location",frame=robot_dance_start+offset,group="Root")

cha_cha_start = 2883
pet_clip("chacha", cha_cha_start, 360,
         [(30,(-3,5,-4)),(57,(-3,-4,4)),(88,(3,4,-3)),(115,(-5,5,-4)),
          (165,(-3,-5,4)),(192,(-3,4,-4)),(223,(3,-4,3)),(250,(-5,-5,4)),
          (285,(4,0,0)),(310,(-6,0,0)),(330,(-6,0,0))],
         [(30,(0,-7,-8)),(57,(0,6,8)),(79,(2,-6,-7)),(96,(0,6,6)),
          (115,(0,-8,-10)),(165,(0,7,8)),(192,(0,-6,-8)),(214,(2,6,7)),
          (231,(0,-6,-6)),(250,(0,8,10)),(285,(5,0,0)),(310,(-4,0,0))],
         [(30,30),(57,44),(79,31),(96,42),(115,25),(165,30),(192,44),
          (214,31),(231,42),(250,25),(285,49),(310,13),(330,13)],
         eyes=[(24,0),(30,1),(123,1),(136,0),(163,0),(165,1),(332,1),(344,0)])
for offset, x in [(0,0),(30,-.18),(57,0),(79,-.09),(96,.015),(115,-.24),(137,-.24),
                  (165,.18),(192,0),(214,.09),(231,-.015),(250,.24),(272,.24),
                  (285,.12),(310,0),(360,0)]:
    root.location = (x,0,0)
    root.keyframe_insert("location",frame=cha_cha_start+offset,group="Root")

moonwalk_start = 3245
pet_clip("moonwalk", moonwalk_start, 420,
         [(35,(-4,-3,-5)),(105,(1,-4,0)),(180,(-4,3,5)),(245,(1,4,0)),
          (324,(-4,0,-3)),(363,(-7,0,0)),(390,(-7,0,0))],
         [(35,(-3,-3,-15)),(105,(1,-4,-6)),(180,(-3,3,15)),(245,(1,4,6)),
          (324,(-3,0,-12)),(363,(-5,0,0))],
         eyes=[(321,0),(328,1),(390,1),(406,0)])
for side, suffix in [(-1,"R"),(1,"L")]:
    angles = [(0,38,0),(35,38+side*8,side*19),(105,38-side*11,-side*21),
              (180,38-side*8,-side*19),(245,38+side*11,side*21),
              (324,38+side*7,side*15),(363,side*15+24,0),(390,side*15+24,0),
              (420,38,0)]
    animate(f"Shoulder.{suffix}",
            [(moonwalk_start+offset,(0,side*angle,aim)) for offset,angle,aim in angles])
for offset, x, y in [(0,0,0),(35,-.07,-.14),(105,-.22,.28),(139,-.22,.28),
                     (180,.09,.18),(245,.22,-.25),(279,.22,-.25),
                     (324,-.04,.17),(363,0,0),(420,0,0)]:
    root.location = (x,y,0)
    root.keyframe_insert("location",frame=moonwalk_start+offset,group="Root")

victory_start = 3667
pet_clip("arcadevictory", victory_start, 300,
         [(22,(6,0,0)),(38,(-7,0,0)),(65,(4,0,0)),(90,(-4,5,-3)),
          (125,(-4,-5,3)),(160,(-3,0,0)),(184,(6,0,0)),(204,(-8,0,0)),
          (226,(4,0,0)),(247,(-6,0,0)),(275,(-6,0,0))],
         [(22,(6,0,0)),(38,(-5,0,0)),(65,(4,0,0)),(90,(0,-6,-8)),
          (125,(0,6,8)),(160,(0,0,0)),(184,(6,0,0)),(204,(-5,0,0)),
          (226,(4,0,0)),(247,(-4,0,0))],
         lift=[(23,0),(38,.11),(58,0),(184,0),(204,.25),(226,0)],
         eyes=[(23,0),(30,1),(269,1),(286,0)])
for side, suffix in [(-1,"R"),(1,"L")]:
    lead, follow = (90,125) if side == -1 else (125,90)
    angles = [(0,38),(22,53),(38,-14),(65,34),(lead,-26),(follow,48),
              (160,30),(184,57),(204,-24),(226,21),(247,-13),(275,-13),(300,38)]
    animate(f"Shoulder.{suffix}",
            [(victory_start+offset,(0,side*angle,0)) for offset,angle in sorted(angles)])
    animate(f"Wrist.{suffix}",
            [(victory_start+offset,(0,-side*angle,0)) for offset,angle in
             [(0,1),(38,20),(65,1),(125,-9),(160,1),(204,23),(226,1),(247,14),(275,14),(300,1)]])

gamepad_start = 3969
gamepad_length = 360
pet_clip("gamepad", gamepad_start, gamepad_length,
         [(0,(4,0,0)),(58,(5,0,1)),(119,(2,-2,-2)),(170,(4,0,0)),
          (239,(5,2,2)),(288,(2,0,0)),(359,(4,0,0))],
         [(0,(3,0,0)),(65,(4,0,0)),(124,(2,-1,0)),(183,(3,0,0)),
          (240,(4,1,0)),(300,(2,0,0)),(359,(3,0,0))],
         eyes=[(110,0),(115,1),(124,1),(130,0),(266,0),(270,1),(279,1),(284,0)])
# Keep the victory dance's ending neutral before the controller lean begins.
animate("Head",[(gamepad_start-1,(0,0,0)),(gamepad_start+gamepad_length,(4,0,0))])
animate("Body",[(gamepad_start-1,(0,0,0)),(gamepad_start+gamepad_length,(3,0,0))])
for side,suffix,presses in [(-1,"R",(36,90,153,224,307)),(1,"L",(64,126,183,257,330))]:
    shoulder = rig.pose.bones[f"Shoulder.{suffix}"]
    # Keep this translation out of the preceding victory dance.
    for offset, reach in [(-2,0),(0,-.355),(gamepad_length,-.355)]:
        shoulder.location = (0,reach,0)
        shoulder.keyframe_insert("location",frame=gamepad_start+offset,group=shoulder.name)
    for offset in (-2,0,gamepad_length):
        angle = side*38 if offset < 0 else side*16
        yaw = 0 if offset < 0 else -side*79
        animate(shoulder.name,[(gamepad_start+offset,(0,angle,yaw))])
    wrist = [(gamepad_start-2,(0,-side,0)),(gamepad_start,(0,-side*7,0))]
    for press in presses:
        wrist.extend((gamepad_start+press+delta,(pitch,side*angle,0))
                     for delta,pitch,angle in [(-7,0,-7),(0,5,1),(9,0,-7)])
    wrist.append((gamepad_start+gamepad_length,(0,-side*7,0)))
    animate(f"Wrist.{suffix}",wrist)

popcorn_start = gamepad_start + gamepad_length + 2
popcorn_length = 420
pet_clip("popcorn", popcorn_start, popcorn_length,
         [(70,(4,0,0)),(88,(-4,2,-3)),(109,(-2,0,0)),(155,(0,0,0)),
          (247,(4,0,0)),(272,(-5,-2,3)),(301,(-2,0,0)),(350,(0,0,0))],
         eyes=[(104,0),(108,1),(117,1),(122,0),(280,0),(284,1),(294,1),(300,0)])
for side,suffix in [(-1,"R"),(1,"L")]:
    shoulder = rig.pose.bones[f"Shoulder.{suffix}"]
    beats = [(0,22,79,-.32),(popcorn_length,22,79,-.32)]
    if side == -1:
        beats[1:1] = [(56,26,88,-.32),(74,23,92,-.31),(100,-9,109,-.09),
                      (115,-6,108,-.10),(140,22,79,-.32),(230,22,79,-.32),
                      (253,27,90,-.32),(281,-9,108,-.09),(297,-6,109,-.10),
                      (327,22,79,-.32)]
    animate(shoulder.name,[(popcorn_start+frame,(0,side*angle,-side*yaw)) for frame,angle,yaw,_ in beats])
    animate(f"Wrist.{suffix}",[(popcorn_start+frame,(0,side*(-9 if angle < 0 else 7),0))
                               for frame,angle,_,_ in beats])
    for frame,_,_,reach in beats:
        shoulder.location = (0,reach,0)
        shoulder.keyframe_insert("location",frame=popcorn_start+frame,group=shoulder.name)

rig["Controller keys"] = 0.0
for offset, value in [(-2,0),(0,1),(90,2),(101,1),(183,3),(193,1),(307,2),(316,1),
                      (330,3),(341,1),(gamepad_length,1)]:
    rig["Controller keys"] = value
    rig.keyframe_insert(data_path='["Controller keys"]',frame=gamepad_start+offset,group="Gamepad")
for offset,value in [(0,4),(100,5),(105,4),(111,5),(119,4),(280,5),(286,4),(292,5),(301,4),(420,4)]:
    rig["Controller keys"] = value
    rig.keyframe_insert(data_path='["Controller keys"]',frame=popcorn_start+offset,group="Gamepad")
action = rig.animation_data
for curve in action.action.layers[0].strips[0].channelbag(action.action_slot).fcurves:
    if curve.data_path == '["Controller keys"]':
        for key in curve.keyframe_points:
            key.interpolation = "CONSTANT"
for part,channel in controller_parts:
    for axis in range(3):
        driver = part.driver_add("scale",axis).driver
        flag = driver.variables.new()
        flag.name = "keys"
        flag.targets[0].id = rig
        flag.targets[0].data_path = '["Controller keys"]'
        if channel == 43:
            driver.expression = "keys >= 4"
        elif channel == 40:
            driver.expression = "0 < keys < 4"
        else:
            driver.expression = f"keys == {channel-39}"

scene.frame_end = popcorn_start + popcorn_length
rig.animation_data.action.name = "EX-PAL | Desktop motion library (60 fps)"
for name, clip in clips.items():
    scene.timeline_markers.new(name.upper(),frame=clip["start"])
(OUTPUT/"clips.json").write_text(json.dumps(clips,indent=2)+"\n",encoding="utf-8")


def camera(name, position, look, lens):
    data = bpy.data.cameras.new(name)
    obj = bpy.data.objects.new(name,data)
    studio.objects.link(obj)
    obj.location = position
    obj.rotation_euler = (Vector(look)-obj.location).to_track_quat("-Z","Y").to_euler()
    data.lens = lens
    return obj


def light(name, position, power, size, rgb):
    data = bpy.data.lights.new(name,"AREA")
    obj = bpy.data.objects.new(name,data)
    studio.objects.link(obj)
    obj.location = position
    obj.rotation_euler = (Vector((0,0,1.25))-obj.location).to_track_quat("-Z","Y").to_euler()
    data.energy = power
    data.shape = "DISK"
    data.size = size
    data.color = rgb


floor = block("Checkered stage",(0,0,.005),(200,200,.1),
              material("Stage • checker",(.24,.25,.26),0,.63),width=0)
nodes = floor.active_material.node_tree.nodes
links = floor.active_material.node_tree.links
checker = nodes.new("ShaderNodeTexChecker")
coordinates = nodes.new("ShaderNodeTexCoord")
checker.inputs["Color1"].default_value = (.34,.36,.39,1)
checker.inputs["Color2"].default_value = (.105,.117,.133,1)
checker.inputs["Scale"].default_value = 1.2
links.new(coordinates.outputs["Object"],checker.inputs["Vector"])
links.new(checker.outputs["Color"],next(n for n in nodes if n.type=="BSDF_PRINCIPLED").inputs["Base Color"])
scene.world = bpy.data.worlds.new("Neutral studio world")
scene.world.use_nodes = True
background = next(n for n in scene.world.node_tree.nodes if n.type == "BACKGROUND")
background.inputs["Color"].default_value = (.26,.30,.36,1)
background.inputs["Strength"].default_value = .38
light("Key softbox",(-3,-4,6),580,4,(1,.95,.88))
light("Fill softbox",(4,-2,3.6),360,3,(.87,.93,1))
light("Rim softbox",(1.5,3.5,5.1),620,3,(1,.94,.88))
main = camera("Front three-quarter",(-3.14,-8.3,3.66),(0,0,1.31),70)
camera("Front reference",(0,-9.3,2.05),(0,0,1.35),75)
camera("Rear three-quarter",(-3.4,8.6,3.32),(0,0,1.33),73)
camera("Profile reference",(-8.8,-1.35,2.97),(0,-.2,1.31),71)
pet_camera = camera("Desktop framing",(-3.45,-9.8,3.57),(0,-.20,1.43),70)
pet_camera.data.type = "ORTHO"
pet_camera.data.ortho_scale = 4.36
pet_camera.data.shift_x = -.025
scene.camera = main
scene.render.engine = "CYCLES"
scene.cycles.samples = 20
scene.cycles.use_denoising = True
scene.render.resolution_x = 1100
scene.render.resolution_y = 940
scene.render.resolution_percentage = 100
scene.render.filepath = "//EX-PAL.png"
scene.render.image_settings.file_format = "PNG"
scene.view_settings.view_transform = "AgX"

guide = bpy.data.texts.new("EX-PAL • 使用说明")
guide.write("""EX-PAL / 盖亚奥特曼
参考视频：https://www.bilibili.com/video/BV1VN41177VT/
从空场景重建。参考 01:44–01:51 和用户提供的四张截图。
对照截图重做胸甲双舱门、黑色履带与红色斜挡板、膝轴与侧筒孔。
隐藏几何按可见结构推定。

项目以 60 fps 播放。每个动作从同名时间轴标记开始。
桌宠从这个工程导出网格和骨骼姿态，支持运行时旋转朝向。
手动摆姿势：打开视口叠加层，选择 EX-PAL • Pose controls，进入姿态模式，选择并旋转骨骼。
可在 Dope Sheet / Action Editor 中编辑关键帧。Smile eyes 自定义属性控制笑眼。
项目含默认红灰外壳。片尾单独出现的蓝色睡帽、睡枕与布景道具未包含在角色网格内。
""")

scene.frame_set(1)
bpy.ops.object.select_all(action="DESELECT")
bpy.context.view_layer.objects.active = rig
rig.select_set(True)
for screen in bpy.data.screens:
    for area in screen.areas:
        if area.type == "VIEW_3D":
            space = area.spaces.active
            space.region_3d.view_perspective = "CAMERA"
            space.shading.color_type = "MATERIAL"
            space.overlay.show_overlays = False
bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT / "EX-PAL.blend"))
