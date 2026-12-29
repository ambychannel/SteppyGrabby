using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

/// <summary>What stands in for one of Dalamud's services: nothing's there, nothing's on - but for what's told it.</summary>
public class Nobody : DispatchProxy {
    public Dictionary<string, Func<object?[], object?>> Says = new();
    protected override object? Invoke(MethodInfo? method, object?[]? with) {
        if(Says.TryGetValue(method!.Name, out var says)) return says(with ?? Array.Empty<object?>());
        var back = method.ReturnType;
        for(var i = 0; with != null && i < with.Length; i++) if(method.GetParameters()[i].IsOut) { var t = method.GetParameters()[i].ParameterType.GetElementType()!; with[i] = t.IsValueType ? Activator.CreateInstance(t) : null; }
        return back == typeof(void) || !back.IsValueType ? back == typeof(string) ? string.Empty : null : Activator.CreateInstance(back);
    }
}

// Two bodies, skin and all, and the plugin's own way from a click to a posed hand: TryStartHands, then the hands posed frame after frame (ApplyHandSet).
// The game's few answers it needs are made up here. Runs on a build from before any of it too: then only what both have is looked at.
unsafe sealed partial class Tests {
    private sealed class Someone { public nint Address; public nint Pose, Skeleton; public Skeleton* Drawn; public object Cloud = null!; public object Object = null!; public Vector3 At; public float Facing; public float[] Idle = Array.Empty<float>(); }

    [UnmanagedCallersOnly] private static int IsCharacterBase(nint self) => (int)ObjectType.CharacterBase;
    [UnmanagedCallersOnly] private static int IsHuman(nint self) => (int)CharacterBase.ModelType.Human;
    [UnmanagedCallersOnly] private static hkQsTransformf* BoneThere(hkaPose* on, int index, hkaPose.PropagateOrNot how) => on->ModelPose.Data + index;

    private Someone you = null!, them = null!;
    private object fork = null!, settings = null!;
    private int frame = 1000;
    private bool Has(string type, string field) => (type.Length == 0 ? P : P.GetNestedType(type, All))?.GetField(field, All) != null;
    private Type? Its(string name) => plugin.GetType("GrabbySlappy." + name);

    private object Stand_in(Type service, params (string Name, Func<object?[], object?> Says)[] says) {
        var made = DispatchProxy.Create(service, typeof(Nobody));
        foreach(var (name, what) in says) ((Nobody)made).Says[name] = what;
        return made;
    }

    // ---- arms as the game has them: the plugin knows their ranges, about their own axes and from their own rest

    private bool armsKnown;
    private const float ArmsHang = 27f;      // (degrees: spread at rest by so much more than they hang, stood still)
    private static bool OnArm(string bone, out float x) {
        x = bone.EndsWith("_l") ? 1f : -1f;
        for(var at = Of(bone); at >= 0; at = Bones[at].Parent is { } up ? Of(up) : -1) if(Bones[at].Name.StartsWith("j_ude_a_")) return true;
        return false;
    }

    /// <summary>The arms out to the sides, half way down: how the game's skeletons rest.</summary>
    private void ArmsSpread() {
        var from = Bones.ToArray();
        for(var i = 0; i < Bones.Length; i++) {
            if(!OnArm(Bones[i].Name, out var x)) continue;
            var shoulder = from[Of(x > 0 ? "j_ude_a_l" : "j_ude_a_r")].At;
            Bones[i].At = shoulder + Vector3.Transform(from[i].At - shoulder, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, x * ArmsHang * Deg));
        }
        armsKnown = true;
    }

    /// <summary>An arm bone's own axes at rest: X along it, Y behind it, so an elbow bends about Z. Null: any way at all will do.</summary>
    private Quaternion? ArmTurn(int bone) {
        if(!armsKnown || !OnArm(Bones[bone].Name, out var x) && !Bones[bone].Name.StartsWith("j_sako_")) return null;
        var name = Bones[bone].Name;
        x = name.EndsWith("_l") ? 1f : -1f;
        var s = x > 0 ? "l" : "r";
        // (the hand's: toward the middle finger; the last joint of a finger: on as the one before; the helpers: as what they hang on)
        var (a, b) = name.StartsWith("j_te_") ? (name, "j_naka_a_" + s) : name.StartsWith("n_") ? ("j_ude_b_" + s, "j_te_" + s) :
            Bones.FirstOrDefault(c => c.Parent == name && !c.Name.StartsWith("n_")) is { Name: { } child } ? (name, child) : (Bones[bone].Parent!, name);
        var along = Vector3.Normalize(Bones[Of(b)].At - Bones[Of(a)].At);
        var behind = Vector3.Normalize(-Vector3.UnitZ + along * along.Z);
        var up = Vector3.Cross(along, behind);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(along.X, along.Y, along.Z, 0, behind.X, behind.Y, behind.Z, 0, up.X, up.Y, up.Z, 0, 0, 0, 0, 1)));
    }

    /// <summary>...and hanging by their sides, stood still.</summary>
    private void ArmsDown() {
        foreach(var (s, x) in new[] { ("l", 1f), ("r", -1f) }) {
            var shoulder = Where("j_ude_a_" + s);
            var by = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -x * ArmsHang * Deg);
            for(var i = 0; i < Bones.Length; i++) {
                if(!OnArm(Bones[i].Name, out var its) || its != x) continue;
                ref var t = ref pose->ModelPose.Data[i];
                t = Bone(shoulder + Vector3.Transform(At(t) - shoulder, by), Quaternion.Normalize(by * Turn(t)));
            }
        }
    }

    private Someone Body(int index, Vector3 at, float facing) {
        Build();
        var one = new Someone { Pose = (nint)pose, Skeleton = (nint)skeleton, At = at, Facing = facing };
        var game = (Character*)NativeMemory.AllocZeroed(0x8000);
        var draw = (CharacterBase*)NativeMemory.AllocZeroed(0x4000);
        var table = (nint*)NativeMemory.AllocZeroed(0x2000);
        table[2] = (nint)(delegate* unmanaged<nint, int>)&IsCharacterBase;
        table[50] = (nint)(delegate* unmanaged<nint, int>)&IsHuman;
        *(nint**)draw = table;
        var part = (PartialSkeleton*)NativeMemory.AllocZeroed((nuint)sizeof(PartialSkeleton) * 2);
        part->HavokPoses[0] = (ulong)(nint)pose;
        one.Drawn = (Skeleton*)NativeMemory.AllocZeroed((nuint)sizeof(Skeleton) + 64);
        one.Drawn->PartialSkeletons = part;
        one.Drawn->PartialSkeletonCount = 1;
        one.Drawn->Transform.Position = at;
        one.Drawn->Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, facing * Deg);
        one.Drawn->Transform.Scale = Vector3.One;
        draw->Skeleton = one.Drawn;
        game->GameObject.DrawObject = (DrawObject*)draw;
        one.Address = (nint)game;
        var type = P.GetProperty("Objects", All)!.PropertyType.Assembly.GetType("Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter")!;
        one.Object = Stand_in(type, ("get_Address", _ => one.Address), ("get_ObjectIndex", _ => (ushort)index), ("get_Position", _ => at), ("get_EntityId", _ => (uint)(index + 1)), ("get_IsDead", _ => false), ("get_Name", _ => Called(type.Assembly, "Someone " + index)));
        one.Cloud = SkinMade();
        return one;
    }

    private static object Called(Assembly dalamud, string name) {
        var text = dalamud.GetType("Dalamud.Game.Text.SeStringHandling.SeString")!;
        var part = dalamud.GetType("Dalamud.Game.Text.SeStringHandling.Payloads.TextPayload")!;
        var parts = Array.CreateInstance(dalamud.GetType("Dalamud.Game.Text.SeStringHandling.Payload")!, 1);
        parts.SetValue(Activator.CreateInstance(part, name), 0);
        return Activator.CreateInstance(text, parts)!;
    }

    private void Game() {
        me = RuntimeHelpers.GetUninitializedObject(P);
        // (its constructor sets up every field, then asks for the plugins there are - and there's an end to it)
        try { P.GetConstructor(Type.EmptyTypes)!.Invoke(me, null); } catch(TargetInvocationException) { }
        fields.Clear(); types.Clear(); methods.Clear();
        settings = Activator.CreateInstance(Its("Settings")!)!;
        Set(me, "mainConfig", settings);
        fork = Get(settings, "Fork");
        if(Its("ForkSettings")?.GetField("ArmStretch", All) != null) Set(fork, "ArmStretch", .5f);   // (these look at arms that may get longer: it comes with them off)
        body = Make("Body");
    }

    private bool Bodies() {
        (Bones, restTurn) = (Bones.ToArray(), (Quaternion[])restTurn.Clone());
        ((Nobody)Service("RawLog")).Says.Clear();
        var addresses = typeof(hkaPose).GetNestedType("Addresses", All)!;
        var access = addresses.GetField("AccessBoneModelSpace", All)!.GetValue(null)!;
        access.GetType().GetField("Value")!.SetValue(access, (nint)(delegate* unmanaged<hkaPose*, int, hkaPose.PropagateOrNot, hkQsTransformf*>)&BoneThere);
        Game();
        body = Make("Body");
        // (a camera, a metre and a half off to the side of them)
        var camera = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera*)NativeMemory.AllocZeroed(0x1000);
        ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)camera)->Position = new Vector3(1.5f, 1.5f, .25f);
        var cameras = (CameraManager*)NativeMemory.AllocZeroed(0x1000);
        cameras->Cameras[0] = camera;
        var where = (nint*)NativeMemory.AllocZeroed(16); *where = (nint)cameras;
        var instance = typeof(CameraManager).GetNestedType("Addresses", All)!.GetField("Instance", All)!.GetValue(null)!;
        instance.GetType().GetField("Value")!.SetValue(instance, (nint)where);
        var preview = P.GetField("handPreviewPose", All)!;
        preview.SetValue(null, null);
        you = Body(0, Vector3.Zero, 0);
        them = Body(1, new(0, 0, .48f), 180);
        body = Make("Body");
        var skins = Get(me, "skins");
        foreach(var one in new[] { you, them }) skins.GetType().GetProperty("Item")!.SetValue(skins, one.Cloud, new object[] { one.Address });
        var game = P.GetProperty("Objects", All)!.PropertyType;
        var item = game.Assembly.GetType("Dalamud.Game.ClientState.Objects.Types.IGameObject")!;
        var list = Array.CreateInstance(item, 2); list.SetValue(you.Object, 0); list.SetValue(them.Object, 1);
        Service("Objects", ("get_LocalPlayer", _ => you.Object), ("GetEnumerator", _ => typeof(IEnumerable<>).MakeGenericType(item).GetMethod("GetEnumerator")!.Invoke(list, null)), ("get_Length", _ => 819),
            ("get_Item", a => (int)a[0]! < 2 ? list.GetValue((int)a[0]!) : null), ("GetObjectAddress", a => (int)a[0]! switch { 0 => you.Address, 1 => them.Address, _ => 0 }));
        Service("GameGui", ("WorldToScreen", a => { var at = (Vector3)a[0]!; a[1] = new Vector2(960 - at.X * 900, 1100 - at.Y * 600); if(a.Length > 2) a[2] = true; return true; }));
        P.GetField("inBoneUpdate", All)!.SetValue(null, true);
        return true;
    }

    private object Service(string name, params (string, Func<object?[], object?>)[] says) {
        var property = P.GetProperty(name, All)!;
        var made = Stand_in(property.PropertyType, says);
        property.GetSetMethod(true)!.Invoke(null, new[] { made });
        return made;
    }

    // ---- skin: tubes and balls of points on the bones

    private bool horned;
    private object SkinMade() {
        var cloud = Make("SkinCloud");
        var names = (List<string>)Get(cloud, "BoneNames");
        var points = (IList)Get(cloud, "Vertices");
        var rest = (IDictionary)Get(cloud, "Rest");
        for(var i = 0; i < Bones.Length; i++) { names.Add(Bones[i].Name); rest[Bones[i].Name] = (Bones[i].At, restTurn[i], Vector3.One); }
        var kinds = Its("ZoneKind")!;
        void Point(Vector3 at, Vector3 out_, string kind, string part, params (string Bone, float Weight)[] on) {
            var v = Make("SkinVertex");
            Set(v, "Rest", at); Set(v, "RestNormal", Vector3.Normalize(out_)); Set(v, "Kind", Enum.Parse(kinds, kind)); Set(v, "PartBone", part); Set(v, "OwnSkin", true); Set(v, "Model", 1);
            Set(v, "Bones", Array.ConvertAll(on, o => Of(o.Bone))); Set(v, "Weights", Array.ConvertAll(on, o => o.Weight));
            points.Add(v);
        }
        void Tube(Vector3 from, Vector3 to, float a, float b, float deep, string kind, string part, Func<float, (string, float)[]> on) {
            var way = Vector3.Normalize(to - from);
            var x = Vector3.Normalize(Vector3.Cross(way, Vector3.UnitZ)); var y = Vector3.Cross(x, way);
            var rows = (int)(Vector3.Distance(from, to) / .012f) + 1;
            for(var r = 0; r <= rows; r++) {
                var t = r / (float)rows; var wide = a + (b - a) * t;
                var around = Math.Max(6, (int)(MathF.Tau * wide / .012f));
                for(var c = 0; c < around; c++) {
                    var angle = MathF.Tau * (c + (r & 1) * .5f) / around;
                    var out_ = x * MathF.Cos(angle) * deep + y * MathF.Sin(angle);
                    Point(Vector3.Lerp(from, to, t) + (x * MathF.Cos(angle) + y * MathF.Sin(angle) * deep) * wide, out_, kind, part, on(t));
                }
            }
        }
        Vector3 B(string bone) => Bones[Of(bone)].At;
        var torso = new[] { ("j_kosi", .90f), ("j_sebo_a", 1.02f), ("j_sebo_b", 1.14f), ("j_sebo_c", 1.30f) };
        Tube(new(0, .88f, 0), new(0, 1.40f, 0), .155f, .125f, .66f, "Body", "", t => {
            var y = .88f + .52f * t;
            var i = 0; while(i < 2 && y > torso[i + 1].Item2) i++;
            var by = Math.Clamp((y - torso[i].Item2) / (torso[i + 1].Item2 - torso[i].Item2), 0f, 1f);
            return by <= .02f ? new[] { (torso[i].Item1, 1f) } : by >= .98f ? new[] { (torso[i + 1].Item1, 1f) } : new[] { (torso[i].Item1, 1 - by), (torso[i + 1].Item1, by) };
        });
        foreach(var s in new[] { "l", "r" }) {
            Tube(B("j_asi_a_" + s), B("j_asi_b_" + s), .080f, .055f, 1f, "Thighs", "j_asi_a_" + s, t => new[] { ("j_asi_a_" + s, 1f) });
            Tube(B("j_asi_b_" + s), B("j_asi_d_" + s), .054f, .036f, 1f, "Skin", "j_asi_b_" + s, t => new[] { ("j_asi_b_" + s, 1f) });
            Tube(B("j_ude_a_" + s), B("j_ude_b_" + s), .045f, .038f, 1f, "Skin", "j_ude_a_" + s, t => new[] { ("j_ude_a_" + s, 1f) });
            Tube(B("j_ude_b_" + s), B("j_te_" + s), .037f, .026f, 1f, "Skin", "j_ude_b_" + s, t => new[] { ("j_ude_b_" + s, 1f) });
        }
        Tube(new(0, 1.40f, -.005f), new(0, 1.49f, .005f), .055f, .052f, 1f, "Skin", "j_kubi", t => new[] { ("j_kubi", 1f) });
        var head = new Vector3(0, 1.60f, .02f);
        for(var r = 1; r < 24; r++) for(var c = 0; c < 36; c++) {
            float a = MathF.PI * r / 24, b = MathF.Tau * c / 36;
            var out_ = new Vector3(MathF.Sin(a) * MathF.Sin(b), MathF.Cos(a), MathF.Sin(a) * MathF.Cos(b));
            Point(head + out_ * new Vector3(.078f, .115f, .098f), out_ / new Vector3(.078f, .115f, .098f), "Skin", "j_kao", ("j_kao", 1f));
        }
        if(horned) Horned(cloud);
        for(var i = 0; i < points.Count; i++) Set(points[i]!, "Index", i);
        Set(cloud, "RestGrid", P.GetMethod("MakeRestGrid", All)!.Invoke(null, new[] { cloud }));
        Set(cloud, "Row", Make("SkinFlat", cloud));
        Set(cloud, "CheckedAt", long.MaxValue / 2);   // (no outfit to look at again for: what they wear is made here)
        Set(cloud, "Done", true);
        return cloud;
    }

    /// <summary>A pair of horns on that head, read as they'd be out of a face's own model: HornsIn, AddHorns.</summary>
    private void Horned(object cloud) {
        var reader = Its("MdlReader")!;
        var mesh = Activator.CreateInstance(reader.GetNestedType("MeshData", All)!)!;
        Set(mesh, "Bones", new[] { "j_kao", "j_mimi_l", "j_kubi" }); Set(mesh, "Material", "/mt_c1401f0001_etc_b.mtrl");
        var points = (IList)Get(mesh, "Vertices");
        var triangles = new List<int>();
        var (slots, weights) = (reader.GetNestedType("Slots", All)!, reader.GetNestedType("SlotWeights", All)!);
        object slot = Activator.CreateInstance(slots, 0UL, 4)!, weight = Activator.CreateInstance(weights, 255UL, 4)!;
        var tuple = points.GetType().GetGenericArguments()[0];
        foreach(var x in new[] { 1f, -1f }) {
            // (one hangs on the head's bone, one on the ear's)
            slot = Activator.CreateInstance(slots, x > 0 ? 0x01UL : 0UL, 4)!;
            Vector3 Middle(float t) => new(x * (.068f + .045f * t), 1.62f + .02f * t - .05f * t * t, .01f - .13f * t);
            const int rows = 14, around = 9;
            var first = points.Count;
            for(var r = 0; r <= rows; r++) for(var c = 0; c < around; c++) {
                var t = r / (float)rows;
                var way = Vector3.Normalize(Middle(t + .01f) - Middle(t - .01f));
                var up = Vector3.Normalize(Vector3.UnitY - way * way.Y); var side = Vector3.Cross(way, up);
                var out_ = up * MathF.Cos(MathF.Tau * c / around) + side * MathF.Sin(MathF.Tau * c / around);
                points.Add(Activator.CreateInstance(tuple, Middle(t) + out_ * HornRound(t), out_, slot, weight));
            }
            for(var r = 0; r < rows; r++) for(var c = 0; c < around; c++) {
                int a = first + r * around + c, b = first + r * around + (c + 1) % around;
                triangles.AddRange(new[] { a, b, a + around, b, b + around, a + around });
            }
        }
        Set(mesh, "Triangles", triangles);
        Set(cloud, "Race", (ushort)1401);
        var found = P.GetMethod("HornsIn", All)!.Invoke(null, new object?[] { cloud, "face#1", "fac", (ushort)1401, mesh, null });
        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(P.GetNestedType("HornMesh", All)!))!;
        if(found != null) list.Add(found);
        P.GetMethod("AddHorns", All)!.Invoke(null, new object[] { cloud, list, (Func<string, int>)Of });
    }
    private static float HornRound(float t) => .015f * (1 - .72f * t);

    // ---- a hand put on them, frame after frame

    private object?[] Hands => (object?[])Get(me, "handsOwn");
    private void On(Someone who) { pose = (hkaPose*)who.Pose; skeleton = (hkaSkeleton*)who.Skeleton; }

    private int Spot(Someone on, Func<Vector3, Vector3, float> how) {
        var (best, at) = (float.MaxValue, -1);
        var points = (IList)Get(on.Cloud, "Vertices");
        for(var i = 0; i < points.Count; i++) { var d = how((Vector3)Get(points[i]!, "Rest"), (Vector3)Get(points[i]!, "RestNormal")); if(d < best) (best, at) = (d, i); }
        return at;
    }

    /// <summary>A click there with that hand's button: it takes hold, or it doesn't.</summary>
    private bool Grab(Someone on, int vertex, int side) {
        for(var s = 0; s < 2; s++) Hands[s] = null;
        Still();
        On(on);
        // (the spot as a click has it - SkinTarget's own, but for how big it is on the screen: that asks the game's window)
        var (at, out_) = SkinAt(on, vertex);
        var v = ((IList)Get(on.Cloud, "Vertices"))[vertex]!;
        var made = P.GetNestedType("Target", All)!.GetConstructors(All).First(c => c.GetParameters().Length > 10);
        var facing = Vector3.Normalize((Vector3)Get(v, "RestNormal"));
        var target = made.Invoke(new object?[] { on.Address, Its("ZoneDef")!.GetField("SkinZone", All)!.GetValue(null), at, Vector2.Zero, 8f, facing, facing, 1f, Quaternion.CreateFromAxisAngle(Vector3.UnitY, on.Facing * Deg), Vector3.One, Vector3.Zero, Vector3.UnitY, float.NaN, 0f, null });
        Set(me, "handsMissWhy", "");
        return (bool)P.GetMethod("TryStartHands", All)!.Invoke(me, new[] { target, null, side, vertex, 1f })!;
    }

    /// <summary>Both as the game has them this frame: stood still.</summary>
    private void Still() { foreach(var one in new[] { you, them }) { On(one); Stand(0, 0); ArmsDown(); } }

    /// <summary>That many frames of the bone update's hands.</summary>
    private void Frames(int many, bool legs = true) {
        for(var i = 0; i < many; i++) {
            Still();
            Set(me, "renderFrame", ++frame);
            Set(me, "lastDt", 1f / 60); Set(me, "lastDtReal", 1f / 60);
            foreach(var one in new[] { you, them }) { var stamps = (int[])Get(one.Cloud, "FrameStamp"); Array.Fill(stamps, -1); }
            var apply = P.GetMethods(All).First(m => m.Name == "ApplyHandSet" && m.GetParameters().Length == 6);
            apply.Invoke(me, new object[] { you.Address, Hands, true, new List<nint>(), legs, false });
        }
        On(you);
    }

    private static Vector3 World(Someone who, Vector3 model) => who.At + Vector3.Transform(model, Quaternion.CreateFromAxisAngle(Vector3.UnitY, who.Facing * Deg));
    private Vector3 Drawn(string bone) { On(you); return World(you, Where(bone)); }
    private Vector3 Palm(int side) { var s = side == 0 ? "l" : "r"; On(you); var with = new object?[] { Its2("HandBody", you.Address), null, side, Where("j_te_" + s) }; return World(you, (Vector3)Call("PalmCentre", with)!); }
    private object Its2(string method, params object[] with) => P.GetMethod(method, All)!.Invoke(me, with)!;
    private (Vector3 Face, Vector3 Fingers) HandWay(int side) {
        On(you);
        var with = new object?[] { Its2("HandBody", you.Address), null, side, null, null, null };
        Call("PalmNormal", with);
        return (Vector3.Normalize((Vector3)with[3]!), Vector3.Normalize((Vector3)with[4]!));
    }
    /// <summary>Where a skin point of theirs is, and which way it faces: in the world.</summary>
    private (Vector3 At, Vector3 Out) SkinAt(Someone who, int vertex) {
        var v = ((IList)Get(who.Cloud, "Vertices"))[vertex]!;
        Vector3 at = (Vector3)Get(v, "Rest"), out_ = (Vector3)Get(v, "RestNormal");
        var bones = (int[])Get(v, "Bones");
        if(bones.Length == 1 && OnArm(Bones[bones[0]].Name, out var x)) {
            var shoulder = Bones[Of(x > 0 ? "j_ude_a_l" : "j_ude_a_r")].At;
            var by = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -x * ArmsHang * Deg);
            (at, out_) = (shoulder + Vector3.Transform(at - shoulder, by), Vector3.Transform(out_, by));
        }
        return (World(who, at), Vector3.Transform(out_, Quaternion.CreateFromAxisAngle(Vector3.UnitY, who.Facing * Deg)));
    }

    /// <summary>Plain grabs, on a build with none of the fork's reaching and on this one with it off: the same hand to the last bit.</summary>
    private void Held() {
        var (keptBones, keptTurn, keptMe, keptBody, keptUnit, keptPrint, keptPrints) = (Bones, restTurn, me, body, unit, print, prints);
        var (keptPose, keptSkeleton) = ((nint)pose, (nint)skeleton);
        foreach(var service in P.GetProperties(All).Where(p => p.PropertyType.IsInterface && p.GetMethod!.IsStatic && p.CanWrite)) Service(service.Name);
        // (asked for by the plugin's constructor before anything else is done: no further than that, and no file of its is touched)
        Service("Interface", ("GetPluginConfig", _ => throw new InvalidOperationException("a test")));
        FingerBones();
        ArmsSpread();
        Bones = Bones.Concat(new (string, string?, Vector3)[] { ("j_mimi_l", "j_kao", new(.07f, 1.60f, 0)), ("j_mimi_r", "j_kao", new(-.07f, 1.60f, 0)) }).ToArray();
        restTurn = new Quaternion[Bones.Length];
        Bodies();
        (print, prints) = (14695981039346656037, 0);
        foreach(var name in new[] { "GripHorns", "FreeReach", "ExactSpot", "HoldHead", "WheelTurns" }) if(Its("ForkSettings")!.GetField(name) != null) Set(fork, name, false);
        int took = 0, tried = 0; var near = 0f;
        foreach(var side in new[] { 0, 1 })
            foreach(var (on, spot) in new[] { (them, new Vector3(.10f, 1.30f, .08f)), (them, new(-.10f, 1.10f, .08f)), (them, new(.0f, 1.00f, -.1f)), (them, new(.10f, .75f, .07f)), (them, new(.06f, 1.62f, .08f)), (them, new(.0f, 1.45f, .05f)), (them, new(-.2f, 1.2f, 0)),
                (you, new(.0f, 1.10f, .1f)), (you, new(.10f, .80f, .07f)), (you, new(0f, 1.70f, .02f)), (you, new(-.07f, 1.30f, .07f)) }) {
                tried++;
                var vertex = Spot(on, (p, n) => Vector3.Distance(p, spot));
                if(!Grab(on, vertex, side)) { print = (print ^ 3) * 1099511628211; prints++; continue; }
                took++;
                Is((int)Get(Hands[side]!, "ClickedVertex") == vertex, "the hand's on the point that was clicked");
                for(var part = 0; part < 6; part++) { Frames(12); Print(); }
                near = MathF.Max(near, Vector3.Distance(Palm(side), SkinAt(on, vertex).At));
            }
        Console.WriteLine($"        plain grabs: {took} of {tried} took hold, the palm {near * 100:0.0} cm from its spot at most; {prints} poses, fingerprint {print:x16}");
        if(Its("HornShape") != null) { horned = true; Bodies(); Placed(); horned = false; }
        armsKnown = false;
        (Bones, restTurn, me, body, unit, print, prints) = (keptBones, keptTurn, keptMe, keptBody, keptUnit, keptPrint, keptPrints);
        pose = (hkaPose*)keptPose; skeleton = (hkaSkeleton*)keptSkeleton;
        methods.Clear(); fields.Clear();
        var preview = P.GetField("handPreviewPose", All)!;
        preview.SetValue(null, Pointer.Box(pose, preview.FieldType));
    }
}
