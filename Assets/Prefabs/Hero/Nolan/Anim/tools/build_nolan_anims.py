#!/usr/bin/env python3
"""
Nolan animation generator. Writes Unity .anim clips (+ .meta) and NolanPrefab.controller.
Rig assumptions (same as your Idle clips): BodyVisual / BodyAnchor / Head / WeaponAnchor,
rest rotation = identity, rest scale = 1, BodyVisual rest local position = (0,0,0), forward = +X.
Weapon sign convention: NEGATIVE z = clockwise on screen = "left -> right" swing.
Flip SIGN below if your spear swings the other way.
"""
import math, uuid, os, sys
OUT = sys.argv[1] if len(sys.argv) > 1 else "."
FPS = 60
SIGN = 1          # set to -1 to mirror every weapon/body rotation
BV, BA, WA, HD = "BodyVisual", "BodyVisual/BodyAnchor", "BodyVisual/WeaponAnchor", "BodyVisual/BodyAnchor/Head"

def fr(t): return round(t * FPS) / FPS
def n(v):
    if abs(v) < 1e-9: v = 0
    s = f"{v:.6f}".rstrip("0").rstrip(".")
    return s if s not in ("", "-0") else "0"

EASE = {
 "lin": lambda u: u, "io": lambda u: u*u*(3-2*u), "sin": lambda u: 0.5-0.5*math.cos(math.pi*u),
 "in2": lambda u: u**2, "in3": lambda u: u**3, "in4": lambda u: u**4,
 "out2": lambda u: 1-(1-u)**2, "out3": lambda u: 1-(1-u)**3, "out4": lambda u: 1-(1-u)**4,
 "snap": lambda u: 1-(1-u)**5,
 "back": lambda u: 1 + 2.70158*(u-1)**3 + 1.70158*(u-1)**2,
 "hold": lambda u: 1.0 if u >= 1 else 0.0,
}

class Clip:
    def __init__(s, name, dur, loop=False):
        s.name, s.dur, s.loop = name, fr(dur), loop
        s.ch = {}      # (path, chan) -> keys
        s.events = []
    def c(s, path, chan, keys):
        s.ch[(path, chan)] = [(fr(t), v, e) for (t, v, e) in keys]
    def rz(s, path, keys): s.c(path, "rz", [(t, SIGN*v, e) for t, v, e in keys])
    def sc(s, path, keys):  # (t, sx, sy, ease)
        s.c(path, "sx", [(t, a, e) for t, a, b, e in keys]); s.c(path, "sy", [(t, b, e) for t, a, b, e in keys])
    def pos(s, path, keys):  # (t, px, py, ease)
        s.c(path, "px", [(t, a, e) for t, a, b, e in keys]); s.c(path, "py", [(t, b, e) for t, a, b, e in keys])
    def ev(s, t, fn, data="", f=0.0): s.events.append((t, fn, data, f))

def sample(keys, t):
    if t <= keys[0][0]: return keys[0][1]
    for i in range(len(keys)-1):
        t0, v0, _ = keys[i]; t1, v1, e = keys[i+1]
        if t <= t1:
            u = (t - t0) / (t1 - t0) if t1 > t0 else 1
            return v0 + (v1 - v0) * EASE[e](u)
    return keys[-1][1]

W3 = "0.33333334"
def key3(t, v, i, o):  # vector key
    ks = "xyzw"[:len(v)]
    f = lambda d: "{" + ", ".join(f"{k}: {n(x)}" for k, x in zip(ks, d)) + "}"
    w = "{" + ", ".join(f"{k}: {W3}" for k in ks) + "}"
    return (f"      - serializedVersion: 3\n        time: {n(t)}\n        value: {f(v)}\n        inSlope: {f(i)}\n        outSlope: {f(o)}\n"
            f"        tangentMode: 0\n        weightedMode: 0\n        inWeight: {w}\n        outWeight: {w}\n")
def key1(t, v, i, o):
    return (f"      - serializedVersion: 3\n        time: {n(t)}\n        value: {n(v)}\n        inSlope: {n(i)}\n        outSlope: {n(o)}\n"
            f"        tangentMode: 0\n        weightedMode: 0\n        inWeight: {W3}\n        outWeight: {W3}\n")
TAIL = "      m_PreInfinity: 2\n      m_PostInfinity: 2\n      m_RotationOrder: 4\n"

def slopes(times, vals):
    N = len(times); out = []
    for k in range(N):
        a, b = max(k-1, 0), min(k+1, N-1)
        dt = times[b] - times[a]
        out.append(tuple((vals[b][j] - vals[a][j]) / dt if dt else 0 for j in range(len(vals[k]))))
    return out

def build(clip):
    N = round(clip.dur * FPS)
    times = [k / FPS for k in range(N + 1)]
    paths = []
    for (p, _) in clip.ch:
        if p not in paths: paths.append(p)
    rot, scl, pos, ed, eul = "", "", "", "", ""
    for p in paths:
        g = lambda ch, d: [sample(clip.ch[(p, ch)], t) if (p, ch) in clip.ch else d for t in times]
        if (p, "rz") in clip.ch:
            z = g("rz", 0)
            q = [(0, 0, math.sin(math.radians(a)/2), math.cos(math.radians(a)/2)) for a in z]
            sl = slopes(times, q)
            rot += "  - curve:\n      serializedVersion: 2\n      m_Curve:\n" + "".join(key3(t, q[k], sl[k], sl[k]) for k, t in enumerate(times)) + TAIL + f"    path: {p}\n"
            ev3 = [(0, 0, a) for a in z]; sl = slopes(times, ev3)
            for j, ax in enumerate("xyz"):
                eul += ("  - serializedVersion: 2\n    curve:\n      serializedVersion: 2\n      m_Curve:\n" +
                        "".join(key1(t, ev3[k][j], sl[k][j], sl[k][j]) for k, t in enumerate(times)) + TAIL +
                        f"    attribute: localEulerAnglesRaw.{ax}\n    path: {p}\n    classID: 4\n    script: {{fileID: 0}}\n")
        for kind, chans, dflt, store, attr in (("scale", ("sx", "sy"), (1, 1), "scl", "m_LocalScale"), ("pos", ("px", "py"), (0, 0), "pos", "m_LocalPosition")):
            if not any((p, c) in clip.ch for c in chans): continue
            a, b = g(chans[0], dflt[0]), g(chans[1], dflt[1])
            v3 = [(a[k], b[k], 1 if kind == "scale" else 0) for k in range(N + 1)]
            sl = slopes(times, v3)
            blk = "  - curve:\n      serializedVersion: 2\n      m_Curve:\n" + "".join(key3(t, v3[k], sl[k], sl[k]) for k, t in enumerate(times)) + TAIL + f"    path: {p}\n"
            if kind == "scale": scl += blk
            else: pos += blk
            for j, ax in enumerate("xyz"):
                ed += ("  - serializedVersion: 2\n    curve:\n      serializedVersion: 2\n      m_Curve:\n" +
                       "".join(key1(t, v3[k][j], sl[k][j], sl[k][j]) for k, t in enumerate(times)) + TAIL +
                       f"    attribute: {attr}.{ax}\n    path: {p}\n    classID: 4\n    script: {{fileID: 0}}\n")
    evs = "".join(f"  - time: {n(t)}\n    functionName: {fn}\n    data: {d}\n    objectReferenceParameter: {{fileID: 0}}\n    floatParameter: {n(f)}\n    intParameter: 0\n    messageOptions: 0\n"
                  for t, fn, d, f in sorted(clip.events, key=lambda e: e[0]))
    return f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!74 &7400000
AnimationClip:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: {clip.name}
  serializedVersion: 7
  m_Legacy: 0
  m_Compressed: 0
  m_UseHighQualityCurve: 1
  m_RotationCurves:{(chr(10) + rot.rstrip(chr(10))) if rot else ' []'}
  m_CompressedRotationCurves: []
  m_EulerCurves: []
  m_PositionCurves:{(chr(10) + pos.rstrip(chr(10))) if pos else ' []'}
  m_ScaleCurves:{(chr(10) + scl.rstrip(chr(10))) if scl else ' []'}
  m_FloatCurves: []
  m_PPtrCurves: []
  m_SampleRate: {FPS}
  m_WrapMode: 0
  m_Bounds:
    m_Center: {{x: 0, y: 0, z: 0}}
    m_Extent: {{x: 0, y: 0, z: 0}}
  m_ClipBindingConstant:
    genericBindings: []
    pptrCurveMapping: []
  m_AnimationClipSettings:
    serializedVersion: 2
    m_AdditiveReferencePoseClip: {{fileID: 0}}
    m_AdditiveReferencePoseTime: 0
    m_StartTime: 0
    m_StopTime: {n(clip.dur)}
    m_OrientationOffsetY: 0
    m_Level: 0
    m_CycleOffset: 0
    m_HasAdditiveReferencePose: 0
    m_LoopTime: {1 if clip.loop else 0}
    m_LoopBlend: 0
    m_LoopBlendOrientation: 0
    m_LoopBlendPositionY: 0
    m_LoopBlendPositionXZ: 0
    m_KeepOriginalOrientation: 0
    m_KeepOriginalPositionY: 1
    m_KeepOriginalPositionXZ: 0
    m_HeightFromFeet: 0
    m_Mirror: 0
  m_EditorCurves:{(chr(10) + ed.rstrip(chr(10))) if ed else ' []'}
  m_EulerEditorCurves:{(chr(10) + eul.rstrip(chr(10))) if eul else ' []'}
  m_HasGenericRootTransform: 0
  m_HasMotionFloatCurves: 0
  m_Events:{(chr(10) + evs.rstrip(chr(10))) if evs else ' []'}
"""

# ------------------------------------------------------------------ CLIPS
clips = []
def add(c): clips.append(c); return c

def basic_swing(name, d):
    """d=+1 : left->right.  d=-1 : right->left.  Fast strike, heavy drag at the end."""
    c = add(Clip(name, 0.52))
    c.rz(WA, [(0,0,"lin"),(0.12,100*d,"out3"),(0.15,100*d,"lin"),(0.22,-108*d,"in3"),(0.30,-94*d,"out3"),(0.52,0,"io")])
    c.rz(BA, [(0,0,"lin"),(0.12,10*d,"out2"),(0.15,11*d,"lin"),(0.22,-15*d,"in3"),(0.32,-10*d,"out2"),(0.52,0,"io")])
    c.rz(HD, [(0,0,"lin"),(0.12,6*d,"out2"),(0.22,-10*d,"in2"),(0.32,-4*d,"out2"),(0.52,0,"io")])
    c.sc(BA, [(0,1,1,"lin"),(0.12,1.05,0.93,"out2"),(0.22,1.1,0.95,"in3"),(0.32,0.98,1.02,"out2"),(0.52,1,1,"io")])
    c.sc(WA, [(0,1,1,"lin"),(0.15,1,1,"lin"),(0.22,1.12,1.12,"in3"),(0.34,1,1,"io")])
    c.pos(BV, [(0,0,0,"lin"),(0.12,-0.08,-0.03,"out2"),(0.22,0.26,0.0,"in3"),(0.30,0.2,0.0,"out2"),(0.52,0,0,"io")])
    c.ev(0.14,"AE_Trail","on"); c.ev(0.21,"AnimHit"); c.ev(0.36,"AE_Trail","off"); c.ev(0.46,"AnimEnd")
    return c
basic_swing("Attack1", +1)
basic_swing("Attack2", -1)

c = add(Clip("Attack3", 0.6))   # upswing from ground
c.rz(WA, [(0,0,"lin"),(0.14,-118,"out3"),(0.17,-118,"lin"),(0.25,78,"in3"),(0.33,64,"out3"),(0.6,0,"io")])
c.rz(BA, [(0,0,"lin"),(0.14,-9,"out2"),(0.17,-9,"lin"),(0.25,15,"in3"),(0.34,8,"out2"),(0.6,0,"io")])
c.rz(HD, [(0,0,"lin"),(0.14,-8,"out2"),(0.25,12,"in2"),(0.6,0,"io")])
c.sc(BA, [(0,1,1,"lin"),(0.14,1.1,0.82,"out2"),(0.17,1.1,0.82,"lin"),(0.25,0.9,1.18,"in3"),(0.36,1,1,"io")])
c.sc(WA, [(0,1,1,"lin"),(0.17,1,1,"lin"),(0.25,1.14,1.14,"in3"),(0.38,1,1,"io")])
c.pos(BV, [(0,0,0,"lin"),(0.14,-0.1,-0.2,"out2"),(0.17,-0.1,-0.22,"lin"),(0.25,0.3,0.15,"in3"),(0.34,0.2,0.0,"out2"),(0.6,0,0,"io")])
c.ev(0.16,"AE_Trail","on"); c.ev(0.24,"AnimHit"); c.ev(0.40,"AE_Trail","off"); c.ev(0.53,"AnimEnd")

c = add(Clip("Special", 1.0))   # enhanced NSkill attack: whirl, gather, then rush + heavy slash
c.rz(WA, [(0,0,"lin"),(0.18,80,"out3"),(0.44,-330,"io"),(0.54,-460,"in3"),(0.66,-435,"out3"),(1.0,-360,"io")])
c.rz(BA, [(0,0,"lin"),(0.18,16,"out2"),(0.30,-6,"io"),(0.44,-10,"io"),(0.54,-32,"in3"),(0.66,-22,"out2"),(1.0,0,"io")])
c.rz(HD, [(0,0,"lin"),(0.18,8,"out2"),(0.44,-6,"io"),(0.54,-14,"in2"),(1.0,0,"io")])
c.sc(BA, [(0,1,1,"lin"),(0.18,1.08,0.86,"out2"),(0.30,0.94,1.1,"io"),(0.44,1.06,0.9,"io"),(0.54,1.24,0.86,"in3"),(0.66,0.96,1.04,"out2"),(1.0,1,1,"io")])
c.sc(WA, [(0,1,1,"lin"),(0.44,1,1,"lin"),(0.54,1.2,1.2,"in3"),(0.72,1,1,"io")])
c.pos(BV, [(0,0,0,"lin"),(0.18,-0.2,-0.12,"out2"),(0.30,-0.15,0.1,"out2"),(0.44,-0.1,0.0,"io"),(0.54,0.85,0.0,"in3"),(0.66,0.68,0.0,"out2"),(1.0,0,0,"io")])
c.ev(0.18,"AE_Trail","on")
c.ev(0.44,"AE_CameraShake","slight"); c.ev(0.53,"AnimHit"); c.ev(0.66,"AE_Trail","off"); c.ev(0.9,"AnimEnd")

def heavy(name, d):
    c = add(Clip(name, 0.88))
    c.rz(WA, [(0,0,"lin"),(0.26,125*d,"out2"),(0.30,128*d,"lin"),(0.40,-142*d,"in4"),(0.52,-128*d,"out3"),(0.88,0,"io")])
    c.rz(BA, [(0,0,"lin"),(0.26,20*d,"out2"),(0.30,21*d,"lin"),(0.40,-27*d,"in3"),(0.52,-20*d,"out2"),(0.88,0,"io")])
    c.rz(HD, [(0,0,"lin"),(0.26,10*d,"out2"),(0.40,-16*d,"in2"),(0.88,0,"io")])
    c.sc(BA, [(0,1,1,"lin"),(0.26,1.1,0.8,"out2"),(0.30,1.1,0.8,"lin"),(0.40,1.2,0.92,"in3"),(0.52,0.95,1.05,"out2"),(0.88,1,1,"io")])
    c.sc(WA, [(0,1,1,"lin"),(0.30,1,1,"lin"),(0.40,1.16,1.16,"in3"),(0.56,1,1,"io")])
    c.pos(BV, [(0,0,0,"lin"),(0.26,-0.35,-0.15,"out2"),(0.30,-0.36,-0.16,"lin"),(0.40,0.72,-0.04,"in3"),(0.52,0.6,0,"out2"),(0.88,0,0,"io")])
    c.ev(0.28,"AE_Trail","on")
    c.ev(0.30,"AE_CameraShake","slight")   # slight shake on cast
    c.ev(0.39,"AnimHit"); c.ev(0.54,"AE_Trail","off"); c.ev(0.8,"AnimEnd")
heavy("Heavy1", +1)
heavy("Heavy2", -1)

c = add(Clip("NSkillCast", 0.72))   # activates speed-up
c.rz(WA, [(0,0,"lin"),(0.10,40,"out2"),(0.38,-330,"io"),(0.72,-360,"io")])
c.rz(BA, [(0,0,"lin"),(0.10,12,"out2"),(0.38,-16,"io"),(0.56,-10,"out2"),(0.72,0,"io")])
c.rz(HD, [(0,0,"lin"),(0.10,6,"out2"),(0.38,-8,"io"),(0.72,0,"io")])
c.sc(BA, [(0,1,1,"lin"),(0.10,1.04,0.9,"out2"),(0.38,1.08,0.92,"io"),(0.50,0.96,1.07,"back"),(0.72,1,1,"io")])
c.pos(BV, [(0,0,0,"lin"),(0.10,-0.06,-0.1,"out2"),(0.38,0.08,-0.14,"io"),(0.50,0.05,0.04,"out2"),(0.72,0,0,"io")])
c.ev(0.10,"AE_Trail","on"); c.ev(0.38,"AnimHit"); c.ev(0.38,"AE_CameraShake","slight"); c.ev(0.42,"AE_Trail","off"); c.ev(0.64,"AnimEnd")

c = add(Clip("SkillRun", 0.4, loop=True))   # speed-up runner: deep lean, spear trailing behind
c.rz(BA, [(0,-26,"lin"),(0.1,-28,"sin"),(0.2,-22,"sin"),(0.3,-24,"sin"),(0.4,-26,"sin")])
c.rz(WA, [(0,60,"lin"),(0.1,68,"sin"),(0.2,74,"sin"),(0.3,64,"sin"),(0.4,60,"sin")])
c.rz(HD, [(0,14,"lin"),(0.2,18,"sin"),(0.4,14,"sin")])
c.sc(BA, [(0,1.06,0.93,"lin"),(0.1,0.96,1.06,"sin"),(0.2,1.06,0.93,"sin"),(0.3,0.96,1.06,"sin"),(0.4,1.06,0.93,"sin")])
c.sc(WA, [(0,1,1,"lin"),(0.1,1.06,1.06,"sin"),(0.2,1,1,"sin"),(0.3,1.06,1.06,"sin"),(0.4,1,1,"sin")])
c.pos(BV, [(0,0.1,0,"lin"),(0.1,0.12,0.13,"sin"),(0.2,0.1,0,"sin"),(0.3,0.12,0.13,"sin"),(0.4,0.1,0,"sin")])
c.ev(0.0,"AE_Step"); c.ev(0.2,"AE_Step")

c = add(Clip("Sprint", 0.5, loop=True))
c.rz(BA, [(0,-16,"lin"),(0.125,-17,"sin"),(0.25,-12,"sin"),(0.375,-13,"sin"),(0.5,-16,"sin")])
c.rz(WA, [(0,25,"lin"),(0.125,30,"sin"),(0.25,25,"sin"),(0.375,19,"sin"),(0.5,25,"sin")])
c.rz(HD, [(0,8,"lin"),(0.25,10,"sin"),(0.5,8,"sin")])
c.sc(BA, [(0,1.04,0.95,"lin"),(0.125,0.98,1.04,"sin"),(0.25,1.04,0.95,"sin"),(0.375,0.98,1.04,"sin"),(0.5,1.04,0.95,"sin")])
c.pos(BV, [(0,0.05,0,"lin"),(0.125,0.06,0.08,"sin"),(0.25,0.05,0,"sin"),(0.375,0.06,0.08,"sin"),(0.5,0.05,0,"sin")])
c.ev(0.0,"AE_Step"); c.ev(0.25,"AE_Step")

c = add(Clip("BurstJump", 0.6))   # crouch, launch, hang with spear pointing at target
c.rz(WA, [(0,0,"lin"),(0.14,45,"out2"),(0.30,-80,"out3"),(0.38,-76,"sin"),(0.46,-84,"sin"),(0.54,-78,"sin"),(0.6,-82,"sin")])
c.rz(BA, [(0,0,"lin"),(0.14,12,"out2"),(0.32,-34,"out3"),(0.6,-38,"out2")])
c.rz(HD, [(0,0,"lin"),(0.14,6,"out2"),(0.32,12,"out3"),(0.6,12,"lin")])
c.sc(BA, [(0,1,1,"lin"),(0.14,1.12,0.8,"out2"),(0.32,0.88,1.2,"out3"),(0.6,0.95,1.08,"out2")])
c.sc(WA, [(0,1,1,"lin"),(0.3,1.1,1.1,"out3"),(0.6,1.06,1.06,"out2")])
c.pos(BV, [(0,0,0,"lin"),(0.14,-0.1,-0.22,"out2"),(0.32,0.35,1.5,"out3"),(0.6,0.5,1.65,"out2")])
c.ev(0.16,"AE_Trail","on")

c = add(Clip("BurstStrike", 0.62))   # swift powerful dive
c.rz(WA, [(0,-82,"lin"),(0.06,-100,"out2"),(0.16,-122,"in3"),(0.24,-110,"out3"),(0.40,-110,"lin"),(0.62,0,"io")])
c.rz(BA, [(0,-38,"lin"),(0.06,-20,"out2"),(0.16,-52,"in3"),(0.24,-30,"out3"),(0.40,-22,"lin"),(0.62,0,"io")])
c.rz(HD, [(0,12,"lin"),(0.16,18,"in2"),(0.4,6,"io"),(0.62,0,"io")])
c.sc(BA, [(0,0.95,1.08,"lin"),(0.06,0.92,1.12,"out2"),(0.16,0.8,1.38,"in3"),(0.24,1.32,0.68,"snap"),(0.34,1.1,0.9,"out2"),(0.62,1,1,"io")])
c.sc(WA, [(0,1.06,1.06,"lin"),(0.16,1.22,1.22,"in3"),(0.30,1,1,"io"),(0.62,1,1,"lin")])
c.pos(BV, [(0,0.5,1.65,"lin"),(0.06,0.3,1.82,"out2"),(0.16,0.9,0,"in3"),(0.24,0.85,-0.18,"snap"),(0.34,0.85,-0.12,"out2"),(0.40,0.85,-0.1,"lin"),(0.62,0,0,"io")])
c.ev(0.16,"AnimHit"); c.ev(0.30,"AE_Trail","off"); c.ev(0.55,"AnimEnd")

c = add(Clip("Dash", 0.36))   # distort -> vanish -> reappear
c.sc(BA, [(0,1,1,"lin"),(0.05,1.7,0.5,"in2"),(0.08,0,0,"in3"),(0.20,0,0,"lin"),(0.23,1.45,0.65,"out3"),(0.28,0.9,1.1,"out2"),(0.36,1,1,"io")])
c.sc(WA, [(0,1,1,"lin"),(0.05,2.0,0.6,"in2"),(0.08,0,0,"in3"),(0.20,0,0,"lin"),(0.23,1.5,0.7,"out3"),(0.28,0.92,1.06,"out2"),(0.36,1,1,"io")])
c.rz(WA, [(0,0,"lin"),(0.05,35,"out2"),(0.20,35,"lin"),(0.23,-40,"out3"),(0.36,0,"io")])
c.rz(BA, [(0,0,"lin"),(0.05,-22,"out2"),(0.20,-22,"lin"),(0.28,8,"out2"),(0.36,0,"io")])
c.pos(BV, [(0,0,0,"lin"),(0.05,-0.2,0,"out2"),(0.20,-0.2,0,"lin"),(0.23,0.15,0,"out3"),(0.36,0,0,"io")])


c = add(Clip("Hurt", 0.32))
c.rz(BA, [(0,0,"lin"),(0.05,20,"out2"),(0.15,8,"io"),(0.32,0,"io")])
c.rz(WA, [(0,0,"lin"),(0.06,25,"out2"),(0.32,0,"io")])
c.rz(HD, [(0,0,"lin"),(0.05,14,"out2"),(0.32,0,"io")])
c.sc(BA, [(0,1,1,"lin"),(0.04,0.88,1.1,"out2"),(0.12,1.06,0.94,"out2"),(0.32,1,1,"io")])
c.pos(BV, [(0,0,0,"lin"),(0.04,-0.32,0,"out3"),(0.12,-0.2,0,"out2"),(0.32,0,0,"io")])

c = add(Clip("Death", 1.0))
c.rz(BA, [(0,0,"lin"),(0.06,24,"out2"),(0.50,92,"in3"),(0.58,84,"out2"),(0.9,90,"io"),(1.0,90,"lin")])
c.rz(WA, [(0,0,"lin"),(0.08,30,"out2"),(0.50,150,"in2"),(0.60,120,"out2"),(1.0,130,"io")])
c.rz(HD, [(0,0,"lin"),(0.08,20,"out2"),(1.0,30,"io")])
c.pos(BV, [(0,0,0,"lin"),(0.08,-0.3,0.15,"out2"),(0.50,-0.9,-0.45,"in2"),(0.58,-0.95,-0.4,"out2"),(0.9,-1.0,-0.45,"io"),(1.0,-1.0,-0.45,"lin")])


# ------------------------------------------------------------------ GUIDS / METAS
EXISTING = {"Idle0":"38e5368162ef9ea46b9b8ef04fa63502","Idle1":"2e0a87d4e84b46059a1dec7084975e01","Idle2":"4c22a353e29b43f7a9c399c6555479fe"}
GUID = dict(EXISTING)
for cl in clips: GUID[cl.name] = uuid.uuid5(uuid.NAMESPACE_DNS, "nolan." + cl.name).hex
META = "fileFormatVersion: 2\nguid: {g}\nNativeFormatImporter:\n  externalObjects: {{}}\n  mainObjectFileID: {m}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"
os.makedirs(OUT, exist_ok=True)
for cl in clips:
    open(f"{OUT}/{cl.name}.anim", "w", newline="\n").write(build(cl))
    open(f"{OUT}/{cl.name}.anim.meta", "w", newline="\n").write(META.format(g=GUID[cl.name], m=7400000))

# ------------------------------------------------------------------ CONTROLLER
PARAMS = [("IdleVariant",3),("IsMoving",4),("SkillActive",4),("Empowered",4),("Dead",4),("AttackIndex",3),("HeavyIndex",3),
          ("Attack",9),("Heavy",9),("NSkill",9),("Burst",9),("Dash",9),("Hurt",9)]
IF, IFNOT, EQ = 1, 2, 6
STATES = [  # name, fileID, x, y
 ("Idle0",10,200,120),("Idle1",11,200,210),("Idle2",12,200,300),
 ("Sprint",20,450,120),("SkillRun",21,450,210),
 ("Attack1",22,720,60),("Attack2",23,720,150),("Attack3",24,720,240),("Special",25,720,330),("Heavy1",26,720,420),("Heavy2",27,720,510),
 ("NSkillCast",28,990,120),("BurstJump",29,990,230),("BurstStrike",30,990,320),("Dash",31,990,410),("Hurt",32,990,500),("Death",33,990,590)]
SID = {s[0]: 1100000000 + s[1] for s in STATES}
trans, tid, out_of = {}, [1100001000], {}
TXT = []
def mk(dst, conds, dur=0.05, exit=None):
    i = tid[0]; tid[0] += 1
    cs = "".join(f"  - m_ConditionMode: {m}\n    m_ConditionEvent: {e}\n    m_EventTreshold: {t}\n" for m, e, t in conds)
    TXT.append(f"""--- !u!1101 &{i}
AnimatorStateTransition:
  m_ObjectHideFlags: 1
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: 
  m_Conditions:{chr(10) + cs.rstrip(chr(10)) if cs else ' []'}
  m_DstStateMachine: {{fileID: 0}}
  m_DstState: {{fileID: {SID[dst]}}}
  m_Solo: 0
  m_Mute: 0
  m_IsExit: 0
  serializedVersion: 3
  m_TransitionDuration: {dur}
  m_TransitionOffset: 0
  m_ExitTime: {exit if exit is not None else 0.75}
  m_HasExitTime: {1 if exit is not None else 0}
  m_HasFixedDuration: 1
  m_InterruptionSource: 0
  m_OrderedInterruption: 1
  m_CanTransitionToSelf: 0
""")
    return i
def link(src, *a, **k): out_of.setdefault(src, []).append(mk(*a, **k))
any_t = []
def anyt(*a, **k): any_t.append(mk(*a, **k))

IDLES = ["Idle0","Idle1","Idle2"]; LOCO = IDLES + ["Sprint","SkillRun"]
ATK = ["Attack1","Attack2","Attack3","Special","Heavy1","Heavy2"]
CHAIN = ATK + ["Dash"]; CHAIN_EXIT = {"Attack1":0.5,"Attack2":0.5,"Attack3":0.55,"Special":0.72,"Heavy1":0.7,"Heavy2":0.7,"Dash":0.7}

# existing idle-variant transitions (kept 1:1 with ids 1100000100-105)
fixed = {"Idle0":[(100,1,"Idle1"),(101,2,"Idle2")],"Idle1":[(102,0,"Idle0"),(103,2,"Idle2")],"Idle2":[(104,0,"Idle0"),(105,1,"Idle1")]}
FIXED_TXT = []
for src, lst in fixed.items():
    for fid, v, dst in lst:
        FIXED_TXT.append(f"""--- !u!1101 &{1100000000+fid}
AnimatorStateTransition:
  m_ObjectHideFlags: 1
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: 
  m_Conditions:
  - m_ConditionMode: 6
    m_ConditionEvent: IdleVariant
    m_EventTreshold: {v}
  m_DstStateMachine: {{fileID: 0}}
  m_DstState: {{fileID: {SID[dst]}}}
  m_Solo: 0
  m_Mute: 0
  m_IsExit: 0
  serializedVersion: 3
  m_TransitionDuration: 0.15
  m_TransitionOffset: 0
  m_ExitTime: 0.75
  m_HasExitTime: 0
  m_HasFixedDuration: 1
  m_InterruptionSource: 0
  m_OrderedInterruption: 1
  m_CanTransitionToSelf: 0
""")

def exits(src, t, dur=0.08):
    link(src, "Sprint",  [(IF,"IsMoving",0),(IFNOT,"SkillActive",0)], dur, t)
    link(src, "SkillRun",[(IF,"IsMoving",0),(IF,"SkillActive",0)], dur, t)
    link(src, "Idle0", [], dur, min(0.97, t + 0.2))

# 1) combat entries (highest priority)
for src in LOCO + ATK + ["Dash"]:
    ex = CHAIN_EXIT.get(src); d = 0.03 if ex is None else 0.05
    for hv, dst in ((0,"Heavy1"),(1,"Heavy2")):
        if dst != src: link(src, dst, [(IF,"Heavy",0),(EQ,"HeavyIndex",hv)], d, ex)
    for k, dst in enumerate(["Attack1","Attack2","Attack3"]):
        if dst != src: link(src, dst, [(IF,"Attack",0),(IFNOT,"Empowered",0),(EQ,"AttackIndex",k)], d, ex)
    if src != "Special": link(src, "Special", [(IF,"Attack",0),(IF,"Empowered",0)], d, ex)
# 2) locomotion + exits
for s in IDLES:
    link(s, "Sprint",  [(IF,"IsMoving",0),(IFNOT,"SkillActive",0)], 0.08)
    link(s, "SkillRun",[(IF,"IsMoving",0),(IF,"SkillActive",0)], 0.08)
link("Sprint","SkillRun",[(IF,"SkillActive",0)],0.08); link("Sprint","Idle0",[(IFNOT,"IsMoving",0)],0.1)
link("SkillRun","Sprint",[(IFNOT,"SkillActive",0)],0.08); link("SkillRun","Idle0",[(IFNOT,"IsMoving",0)],0.1)
for s in ATK + ["Dash"]: exits(s, {"Attack1":0.78,"Attack2":0.78,"Attack3":0.8,"Special":0.85,"Heavy1":0.82,"Heavy2":0.82,"Dash":0.85}[s])
exits("NSkillCast", 0.88); exits("Hurt", 0.85)
link("BurstJump","BurstStrike",[],0.03,0.97); exits("BurstStrike", 0.88)
link("Death","Idle0",[(IFNOT,"Dead",0)],0.1)
# 3) Any State (interrupts)
anyt("Death",[(IF,"Dead",0)],0.05)
anyt("Hurt",[(IF,"Hurt",0),(IFNOT,"Dead",0)],0.02)
anyt("Dash",[(IF,"Dash",0),(IFNOT,"Dead",0)],0.02)
anyt("BurstJump",[(IF,"Burst",0),(IFNOT,"Dead",0)],0.04)
anyt("NSkillCast",[(IF,"NSkill",0),(IFNOT,"Dead",0)],0.04)

ctrl = """%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!91 &9100000
AnimatorController:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {fileID: 0}
  m_PrefabInstance: {fileID: 0}
  m_PrefabAsset: {fileID: 0}
  m_Name: NolanPrefab
  serializedVersion: 5
  m_AnimatorParameters:
""" + "".join(f"  - m_Name: {p}\n    m_Type: {t}\n    m_DefaultFloat: 0\n    m_DefaultInt: 0\n    m_DefaultBool: 0\n    m_Controller: {{fileID: 9100000}}\n" for p, t in PARAMS) + """  m_AnimatorLayers:
  - serializedVersion: 5
    m_Name: Base Layer
    m_StateMachine: {fileID: 1100000001}
    m_Mask: {fileID: 0}
    m_Motions: []
    m_Behaviours: []
    m_BlendingMode: 0
    m_SyncedLayerIndex: -1
    m_DefaultWeight: 0
    m_IsAdditive: 0
    m_SyncedLayerAffectsTiming: 0
    m_Controller: {fileID: 9100000}
"""
ctrl += "".join(FIXED_TXT) + "".join(TXT)
fixed_ids = {"Idle0":[1100000100,1100000101],"Idle1":[1100000102,1100000103],"Idle2":[1100000104,1100000105]}
for name, fid, x, y in STATES:
    tl = out_of.get(name, []) + ([] )
    if name in fixed_ids: tl = tl + fixed_ids[name]   # combat/locomotion first, idle-variant last
    tls = "".join(f"  - {{fileID: {i}}}\n" for i in tl)
    ctrl += f"""--- !u!1102 &{SID[name]}
AnimatorState:
  serializedVersion: 6
  m_ObjectHideFlags: 1
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: {name}
  m_Speed: 1
  m_CycleOffset: 0
  m_Transitions:{chr(10) + tls.rstrip(chr(10)) if tls else ' []'}
  m_StateMachineBehaviours: []
  m_Position: {{x: {x}, y: {y}, z: 0}}
  m_IKOnFeet: 0
  m_WriteDefaultValues: 1
  m_Mirror: 0
  m_SpeedParameterActive: 0
  m_MirrorParameterActive: 0
  m_CycleOffsetParameterActive: 0
  m_TimeParameterActive: 0
  m_Motion: {{fileID: 7400000, guid: {GUID[name]}, type: 2}}
  m_Tag: 
  m_SpeedParameter: 
  m_MirrorParameter: 
  m_CycleOffsetParameter: 
  m_TimeParameter: 
"""
ctrl += """--- !u!1107 &1100000001
AnimatorStateMachine:
  serializedVersion: 6
  m_ObjectHideFlags: 1
  m_CorrespondingSourceObject: {fileID: 0}
  m_PrefabInstance: {fileID: 0}
  m_PrefabAsset: {fileID: 0}
  m_Name: Base Layer
  m_ChildStates:
""" + "".join(f"  - serializedVersion: 1\n    m_State: {{fileID: {SID[nm]}}}\n    m_Position: {{x: {x}, y: {y}, z: 0}}\n" for nm, _, x, y in STATES) + \
"  m_ChildStateMachines: []\n  m_AnyStateTransitions:\n" + "".join(f"  - {{fileID: {i}}}\n" for i in any_t) + \
"""  m_EntryTransitions: []
  m_StateMachineTransitions: {}
  m_StateMachineBehaviours: []
  m_AnyStatePosition: {x: 50, y: 20, z: 0}
  m_EntryPosition: {x: 50, y: 120, z: 0}
  m_ExitPosition: {x: 1300, y: 120, z: 0}
  m_ParentStateMachinePosition: {x: 1300, y: 20, z: 0}
  m_DefaultState: {fileID: 1100000010}
"""
open(f"{OUT}/NolanPrefab.controller", "w", newline="\n").write(ctrl)
print(len(clips), "clips,", tid[0]-1100001000, "new transitions")
