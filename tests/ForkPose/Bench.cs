using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

// What the fork's per-frame work costs: time and garbage, one call at a time, on a skeleton as big as a modded character's.
unsafe sealed partial class Tests {
    private static hkQsTransformf* benchPose, benchKept;
    private static int benchBones;
    public static void BenchReset() => Unsafe.CopyBlock(benchPose, benchKept, (uint)(benchBones * sizeof(hkQsTransformf)));

    private delegate void Many(object?[] with, int times);

    /// <summary>A loop calling one of the plugin's private methods directly: no reflection in what's measured.</summary>
    private Many Loop(MethodInfo method, bool reset) {
        var made = new DynamicMethod("bench", typeof(void), new[] { typeof(object[]), typeof(int) }, P, true);
        var il = made.GetILGenerator();
        var takes = method.GetParameters();
        var kept = new LocalBuilder[takes.Length + 1];
        for(var i = 0; i <= takes.Length; i++) {
            var type = i == takes.Length ? P : takes[i].ParameterType;
            if(type.IsByRef) type = type.GetElementType()!;
            kept[i] = il.DeclareLocal(type.IsPointer ? typeof(nint) : type);
            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4, i); il.Emit(OpCodes.Ldelem_Ref);
            var none = il.DefineLabel();
            var on = il.DefineLabel();
            il.Emit(OpCodes.Dup); il.Emit(OpCodes.Brfalse, none);
            il.Emit(OpCodes.Unbox_Any, kept[i].LocalType); il.Emit(OpCodes.Stloc, kept[i]); il.Emit(OpCodes.Br, on);
            il.MarkLabel(none); il.Emit(OpCodes.Pop);
            il.MarkLabel(on);
        }
        var count = il.DeclareLocal(typeof(int));
        Label again = il.DefineLabel(), check = il.DefineLabel();
        il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Stloc, count); il.Emit(OpCodes.Br, check);
        il.MarkLabel(again);
        if(reset) il.Emit(OpCodes.Call, typeof(Tests).GetMethod(nameof(BenchReset))!);
        if(!method.IsStatic) il.Emit(OpCodes.Ldloc, kept[takes.Length]);
        for(var i = 0; i < takes.Length; i++) il.Emit(takes[i].ParameterType.IsByRef ? OpCodes.Ldloca : OpCodes.Ldloc, kept[i]);
        il.Emit(OpCodes.Call, method);
        if(method.ReturnType != typeof(void)) il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ldloc, count); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stloc, count);
        il.MarkLabel(check);
        il.Emit(OpCodes.Ldloc, count); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Blt, again);
        il.Emit(OpCodes.Ret);
        return made.CreateDelegate<Many>();
    }

    private void Time(string what, string name, object?[] with, bool reset = false, int calls = 1) {
        var method = P.GetMethods(All).FirstOrDefault(m => m.Name == name && m.GetParameters().Length == with.Length);
        if(method == null) { Console.WriteLine($"  {what,-52} (not in this build)"); return; }
        var all = with.Append(me).ToArray();
        var takes = method.GetParameters();
        for(var i = 0; i < takes.Length; i++) if(takes[i].ParameterType.IsPointer) all[i] = (nint)pose;
        var many = Loop(method, reset);
        try {
            many(all, 200);
            var one = Stopwatch.StartNew(); many(all, 200); one.Stop();
            var times = Math.Clamp((int)(200 * 60.0 / Math.Max(one.Elapsed.TotalMilliseconds, .001)), 200, 3_000_000);
            many(all, Math.Min(times, 40000));   // (long enough for the fast build of it)
            System.Threading.Thread.Sleep(120);
            var best = double.MaxValue; var bytes = 0L;
            for(var round = 0; round < 5; round++) {
                var before = GC.GetAllocatedBytesForCurrentThread();
                var watch = Stopwatch.GetTimestamp();
                many(all, times);
                best = Math.Min(best, Stopwatch.GetElapsedTime(watch).TotalMicroseconds / times);
                bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / times;
            }
            Console.WriteLine($"  {what,-52} {best * calls,9:0.00} us {bytes * calls,9:N0} B");
        } catch(Exception ex) { Console.WriteLine($"  {what,-52} can't run here: {(ex.InnerException ?? ex).GetType().Name}"); }
    }

    /// <summary>A body's skin, about a point a centimetre - a rounded torso and two thighs, following the bones near it.</summary>
    private object Skin() {
        var cloud = Make("SkinCloud");
        var vertexType = P.GetNestedType("SkinVertex", All)!;
        var names = (IList)Get(cloud, "BoneNames");
        foreach(var b in Bones) names.Add(b.Name);
        var verts = (IList)Get(cloud, "Vertices");
        void Tube(Vector3 from, Vector3 to, float wide, string bone, string near) {
            var length = Vector3.Distance(from, to);
            for(var a = 0f; a < length; a += .010f) for(var r = 0f; r < MathF.Tau; r += .010f / wide) {
                var v = Activator.CreateInstance(vertexType, true)!;
                var out_ = new Vector3(MathF.Cos(r), 0, MathF.Sin(r));
                Set(v, "Rest", Vector3.Lerp(from, to, a / length) + out_ * wide); Set(v, "RestNormal", out_);
                Set(v, "Bones", new[] { Of(bone), Of(near), Of("n_hara") }); Set(v, "Weights", new[] { .6f, .3f, .1f }); Set(v, "Index", verts.Count);
                Set(v, "PartBone", bone);
                verts.Add(v);
            }
        }
        Tube(new(0, .95f, 0), new(0, 1.42f, 0), .13f, "j_sebo_b", "j_sebo_c");
        Tube(new(.09f, .47f, 0), new(.09f, .88f, 0), .075f, "j_asi_a_l", "j_asi_b_l");
        Tube(new(-.09f, .47f, 0), new(-.09f, .88f, 0), .075f, "j_asi_a_r", "j_asi_b_r");
        Set(cloud, "RestGrid", P.GetMethod("MakeRestGrid", All)!.Invoke(null, new[] { cloud }));
        Set(cloud, "Done", true);
        return cloud;
    }

    private struct Puff { public Vector3 At; public float A, B, C, D, E, F, G, H, I; }
    /// <summary>What handing sprites over costs, sorted furthest first as RpSmokePublish does it.</summary>
    private static void Sorts(int many) {
        var dice = new Random(3); var from = new Puff[many]; for(var i = 0; i < many; i++) from[i].At = new(dice.NextSingle(), dice.NextSingle(), dice.NextSingle());
        var work = new Puff[many]; var eye = new Vector3(3, 1, 2); var best = double.MaxValue;
        for(var round = 0; round < 400; round++) {
            Array.Copy(from, work, many);
            var watch = Stopwatch.GetTimestamp();
            Array.Sort(work, 0, many, Comparer<Puff>.Create((a, b) => Vector3.DistanceSquared(b.At, eye).CompareTo(Vector3.DistanceSquared(a.At, eye))));
            best = Math.Min(best, Stopwatch.GetElapsedTime(watch).TotalMicroseconds);
        }
        Console.WriteLine($"  {"handing over " + many + " sprites (each time)",-52} {best,9:0.00} us");
    }

    public int Bench() {
        // (a body with hair, clothes, physics and more fingers: some 230 bones)
        var more = Bones.ToList();
        var dice = new Random(5);
        for(var i = 0; i < 205; i++) { var on = more[dice.Next(2, 26)]; more.Add(($"x_{i}", on.Name, on.At + new Vector3(dice.NextSingle() * .1f, dice.NextSingle() * .1f, .02f))); }
        Bones = more.ToArray();
        restTurn = new Quaternion[Bones.Length];
        Start();
        Stand(0, 0);
        benchBones = Bones.Length; benchPose = pose->ModelPose.Data; benchKept = New<hkQsTransformf>(benchBones);
        Unsafe.CopyBlock(benchKept, benchPose, (uint)(benchBones * sizeof(hkQsTransformf)));
        Console.WriteLine($"{plugin.GetName().Name} {plugin.GetName().Version}, {Bones.Length} bones. A frame at 60 fps: 16,667 us");

        var s = Make("ForkShown"); Set(s, "Curl", .3f); Set(s, "LookUp", .35f); Set(s, "Legs", true);
        Time("bent over (each frame, each body)", "ForkPoseBody", new object?[] { body, null, Bones.Length, unit, s, 80f, .12f, 0f, null }, true);
        var b = Make("ForkShown"); Set(b, "Curl", .3f); Set(b, "Legs", true); Set(b, "Depth", .6f); Set(b, "Lungs", .8f);
        Time("breathing (each frame, each body)", "ForkPoseBody", new object?[] { body, null, Bones.Length, unit, b, 0f, 0f, 0f, null }, true);
        var legs = new object?[] { body, null, Bones.Length, 0, null };
        Call("ForkLegsAt", legs);
        SoleOf(0);
        var foot = Make("FootShown"); Set(foot, "Weight", 1f);
        var plant = Make("FootPlant", (nint)0, -1, new Vector3(.06f, .26f, .32f), Vector3.UnitY, 0f, 0f, .6f);
        Time("a foot on its spot (each frame, each foot)", "ForkPoseFoot", new object?[] { body, null, unit, 0, legs[4], foot, plant, SoleOf(0), new Vector3(.06f, .26f, .32f), Vector3.UnitY, 100f, Quaternion.Identity, .016f, 0f }, true);

        var cloud = Skin();
        var verts = (IList)Get(cloud, "Vertices");
        Console.WriteLine($"  (skin: {verts.Count:N0} points)");
        int At(Vector3 spot) { var best = 0; var far = float.MaxValue; for(var i = 0; i < verts.Count; i++) { var d = Vector3.Distance((Vector3)Get(verts[i]!, "Rest"), spot); if(d < far) (far, best) = (d, i); } return best; }
        object Mark(bool scratch, int[] path) { var m = Make("SkinMark"); Set(m, "Scratch", scratch); Set(m, "Path", path); return m; }
        Time("a bite's shape (once a bite)", "MarkShape", new[] { Mark(false, new[] { At(new(0, 1.3f, .13f)) }), cloud });
        var path9 = Enumerable.Range(0, 9).Select(i => At(new(0, 1.32f - .025f * i, -.13f))).ToArray();
        Time("a long scratch's shape (up to 12 a second, sliding)", "MarkShape", new[] { Mark(true, path9), cloud });
        // drawn: a point of it found on the skin, as many as the most there can be
        var shape = (Array)P.GetMethod("MarkShape", All)!.Invoke(null, new[] { Mark(true, path9), cloud })!;
        var dabs = shape.Cast<Array>().Sum(l => l.Length);
        Console.WriteLine($"  (a long scratch: {dabs} points in {shape.Length} lines)");

        foreach(var name in new[] { "bodies", "skins", "crouchShift" }) Set(me, name, Activator.CreateInstance(Field(me, name).FieldType));
        Set(me, "renderFrame", 1000);
        P.GetField("inBoneUpdate", All)!.SetValue(null, true);
        Time("the bones noted and put back (each frame, each body)", "ForkStart", new object?[] { (nint)77, body, null, true, null, null, null });
        var own = shape.Cast<Array>().First().GetValue(0)!;
        Time("640 mark points placed (each frame, the most there is)", "OwnPointNow", new object?[] { body, null, cloud, own.GetType().GetProperty("Own", All)!.GetValue(own), null, null }, calls: 640);
        foreach(var many in new[] { 100, 640, 1280 }) Sorts(many);
        Set(me, "forkWindow", RuntimeHelpers.GetUninitializedObject(P.GetNestedType("ForkWindow", All)!));
        Time("a Moves button looked up", "QuickMoveFind", new object?[] { "move:window" });
        Time("a Keys button looked up", "QuickKeyFind", new object?[] { "key:toystop" });
        Time("the frame's steps listed (1.0.1 and before: each frame)", "FrameSteps", Array.Empty<object?>());
        // the original's hands: each of these some times a frame for every hand on someone
        Bones = MakeBones(); restTurn = new Quaternion[Bones.Length]; methods.Clear(); fields.Clear();
        Fingers();
        Stand(20, 30);
        benchBones = Bones.Length; benchPose = pose->ModelPose.Data; benchKept = New<hkQsTransformf>(benchBones);
        Unsafe.CopyBlock(benchKept, benchPose, (uint)(benchBones * sizeof(hkQsTransformf)));
        Time("which way a palm faces", "PalmNormal", new object?[] { body, null, 0, null, null, null }, true);
        Time("a fingertip found", "FingerTip", new object?[] { body, null, 0, null }, true);
        Time("a hand cupped", "CupHand", new object?[] { body, null, 0, Vector3.UnitZ, new HashSet<int>() }, true);
        Time("a hand round a leash", "LeashGripFingers", new object?[] { body, null, 0, new HashSet<int>() }, true);
        Time("a hand sign", "PoseSignFingers", new object?[] { body, null, 0, Enumerable.Range(0, 64).Select(i => i * 1.3f % 40).ToArray(), new HashSet<int>() }, true);
        Time("a shoulder against its range", "JointOver", new object?[] { body, null, "j_ude_a_l", 15f }, true);
        return 0;
    }
}
