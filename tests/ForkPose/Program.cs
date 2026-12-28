using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

// The built plugin's own posing (ForkPoseBody, ForkPoseFoot) on a skeleton made here, no game needed.
// DALAMUD_HOME=... dotnet run -c Release --project tests/ForkPose -- <the plugin's dll> [a csv for the poses | bench | print: only the poses' fingerprint, for any build]
var home = Environment.GetEnvironmentVariable("DALAMUD_HOME") ?? "";
var dll = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (context, name) => {
    foreach(var folder in new[] { Path.GetDirectoryName(dll)!, home }) {
        var file = Path.Combine(folder, name.Name + ".dll");
        if(File.Exists(file)) return context.LoadFromAssemblyPath(file);
    }
    return null;
};
var tests = new Tests(AssemblyLoadContext.Default.LoadFromAssemblyPath(dll), args.Length > 1 && args[1] is not ("bench" or "print") ? args[1] : null);
return args.Contains("bench") ? tests.Bench() : tests.Run(!args.Contains("print"));

unsafe sealed partial class Tests(Assembly plugin, string? csv) {
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const float Deg = MathF.PI / 180f;
    private readonly Type P = plugin.GetType("GrabbySlappy.Plugin")!, M = plugin.GetType("GrabbySlappy.BodyMath")!;
    private object me = null!, body = null!;
    private hkaPose* pose;
    private hkaSkeleton* skeleton;
    private float unit;
    private int ran, failed;
    private readonly Dictionary<string, (int Times, float Worst)> said = new();
    private readonly Random random = new(11);
    private readonly List<string> lines = new() { "pose,bone,parent,x,y,z" };

    // ---- a skeleton: a grown body's proportions, the game's bone names, +X its left

    private static (string Name, string? Parent, Vector3 At)[] Bones = MakeBones();
    private Quaternion[] restTurn = new Quaternion[Bones.Length];

    private static (string, string?, Vector3)[] MakeBones() {
        var made = new List<(string, string?, Vector3)> {
            ("n_root", null, new(0, 0, 0)), ("n_hara", "n_root", new(0, .95f, 0)), ("j_kosi", "n_hara", new(0, .93f, 0)),
            ("j_sebo_a", "n_hara", new(0, .98f, 0)), ("j_sebo_b", "j_sebo_a", new(0, 1.10f, -.01f)), ("j_sebo_c", "j_sebo_b", new(0, 1.24f, -.02f)),
            ("j_kubi", "j_sebo_c", new(0, 1.42f, -.01f)), ("j_kao", "j_kubi", new(0, 1.50f, .01f)), ("top", "j_kao", new(0, 1.68f, .02f)),
        };
        foreach(var (s, x) in new[] { ("l", 1f), ("r", -1f) }) {
            made.Add(("j_asi_a_" + s, "j_kosi", new(.08f * x, .87f, 0)));
            made.Add(("j_asi_b_" + s, "j_asi_a_" + s, new(.085f * x, .47f, .012f)));
            made.Add(("j_asi_d_" + s, "j_asi_b_" + s, new(.085f * x, .085f, -.03f)));
            made.Add(("j_asi_e_" + s, "j_asi_d_" + s, new(.09f * x, .02f, .08f)));
            made.Add(("j_sako_" + s, "j_sebo_c", new(.02f * x, 1.38f, 0)));
            made.Add(("j_ude_a_" + s, "j_sako_" + s, new(.14f * x, 1.36f, -.02f)));
            made.Add(("j_ude_b_" + s, "j_ude_a_" + s, new(.24f * x, 1.12f, -.03f)));
            made.Add(("j_te_" + s, "j_ude_b_" + s, new(.30f * x, .90f, .02f)));
        }
        return made.ToArray();
    }

    private static int Of(string name) => Array.FindIndex(Bones, b => b.Name == name);
    private static T* New<T>(int count = 1) where T : unmanaged => (T*)NativeMemory.AllocZeroed((nuint)count, (nuint)sizeof(T));
    private static hkQsTransformf Bone(Vector3 at, Quaternion turn) {
        var t = default(hkQsTransformf);
        (t.Translation.X, t.Translation.Y, t.Translation.Z) = (at.X, at.Y, at.Z);
        (t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W) = (turn.X, turn.Y, turn.Z, turn.W);
        (t.Scale.X, t.Scale.Y, t.Scale.Z) = (1, 1, 1);
        return t;
    }
    private static Vector3 At(in hkQsTransformf t) => new(t.Translation.X, t.Translation.Y, t.Translation.Z);
    private static Quaternion Turn(in hkQsTransformf t) => new(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W);
    private Vector3 Where(string bone) => At(pose->ModelPose.Data[Of(bone)]);
    /// <summary>How a bone's turned from its rest.</summary>
    private Quaternion Off(string bone) => Quaternion.Normalize(Turn(pose->ModelPose.Data[Of(bone)]) * Quaternion.Inverse(restTurn[Of(bone)]));

    private void Build() {
        var n = Bones.Length;
        skeleton = New<hkaSkeleton>();
        pose = New<hkaPose>();
        skeleton->Bones.Data = New<hkaBone>(n); skeleton->Bones.Length = n;
        skeleton->ParentIndices.Data = New<short>(n); skeleton->ParentIndices.Length = n;
        skeleton->ReferencePose.Data = New<hkQsTransformf>(n); skeleton->ReferencePose.Length = n;
        pose->ModelPose.Data = New<hkQsTransformf>(n); pose->ModelPose.Length = n;
        pose->LocalPose.Data = New<hkQsTransformf>(n); pose->LocalPose.Length = n;
        pose->Skeleton = skeleton;
        pose->ModelInSync = 1;
        for(var i = 0; i < n; i++) {
            skeleton->Bones.Data[i].Name.StringAndFlag = (byte*)Marshal.StringToHGlobalAnsi(Bones[i].Name);
            var parent = Bones[i].Parent is { } p ? Of(p) : -1;
            skeleton->ParentIndices.Data[i] = (short)parent;
            // (every bone's own axes any way at all, as the game's are: nothing may count on them)
            restTurn[i] = i < 2 ? Quaternion.Identity : Quaternion.Normalize(new Quaternion(random.NextSingle() - .5f, random.NextSingle() - .5f, random.NextSingle() - .5f, random.NextSingle() - .5f));
            if(ArmTurn(i) is { } own) restTurn[i] = own;   // (Held.cs)
            var back = parent < 0 ? Quaternion.Identity : Quaternion.Inverse(restTurn[parent]);
            skeleton->ReferencePose.Data[i] = Bone(Vector3.Transform(Bones[i].At - (parent < 0 ? Vector3.Zero : Bones[parent].At), back), Quaternion.Normalize(back * restTurn[i]));
        }
    }

    /// <summary>Stood as an idle animation might have them: every joint up to so far off its rest (degrees), facing that way.</summary>
    private void Stand(float loose, float facing) {
        for(var i = 0; i < Bones.Length; i++) {
            int parent = skeleton->ParentIndices.Data[i];
            var local = skeleton->ReferencePose.Data[i];
            var bend = Quaternion.CreateFromYawPitchRoll(R(loose) * Deg, R(loose) * Deg, R(loose) * Deg);
            if(Bones[i].Name == "n_root") bend = Quaternion.Identity;
            if(Bones[i].Name == "n_hara") bend = Quaternion.CreateFromAxisAngle(Vector3.UnitY, facing * Deg);
            pose->LocalPose.Data[i] = Bone(At(local), Quaternion.Normalize(Turn(local) * bend));
            var from = parent < 0 ? Bone(Vector3.Zero, Quaternion.Identity) : pose->ModelPose.Data[parent];
            pose->ModelPose.Data[i] = Bone(At(from) + Vector3.Transform(At(local), Turn(from)), Quaternion.Normalize(Turn(from) * Turn(pose->LocalPose.Data[i])));
        }
    }
    private float R(float most) => (random.NextSingle() * 2 - 1) * most;

    // ---- the plugin's own, called from here

    private readonly Dictionary<string, (MethodInfo Method, ParameterInfo[] Takes)> methods = new();
    private object? Call(string name, params object?[] with) {
        if(!methods.TryGetValue(name, out var found)) {
            var method = P.GetMethods(All).First(m => m.Name == name && m.GetParameters().Length == with.Length);
            methods[name] = found = (method, method.GetParameters());
        }
        for(var i = 0; i < with.Length; i++) if(found.Takes[i].ParameterType.IsPointer) with[i] = Pointer.Box(pose, found.Takes[i].ParameterType);
        return found.Method.Invoke(found.Method.IsStatic ? null : me, with);
    }

    private readonly Dictionary<(Type, string), FieldInfo> fields = new();
    private FieldInfo Field(object on, string name) => fields.TryGetValue((on.GetType(), name), out var f) ? f : fields[(on.GetType(), name)] = on.GetType().GetField(name, All) ?? throw new MissingFieldException(on.GetType().Name, name);
    private void Set(object on, string field, object? value) => Field(on, field).SetValue(on, value);
    private object Get(object on, string field) => Field(on, field).GetValue(on)!;

    private readonly Dictionary<string, Type> types = new();
    private object Make(string type, params object?[] with) {
        if(!types.TryGetValue(type, out var t)) types[type] = t = P.GetNestedType(type, All)!;
        return Activator.CreateInstance(t, All, null, with, null)!;
    }

    // ---- told apart

    private void Is(bool ok, string what, float off = 0) {
        ran++;
        if(ok) return;
        failed++;
        var had = said.GetValueOrDefault(what);
        said[what] = (had.Times + 1, MathF.Max(had.Worst, off));
    }
    private static float Between(Quaternion a, Quaternion b) => 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(a, b)), 0, 1)) / Deg;
    private void Keep(string name) { foreach(var (b, p, _) in Bones) lines.Add(FormattableString.Invariant($"{name.Replace(",", ":")},{b},{p},{Where(b).X},{Where(b).Y},{Where(b).Z}")); }
    private void Lengths() {
        foreach(var (name, parent, at) in Bones) {
            if(parent is null or "n_root") continue;
            var off = MathF.Abs(Vector3.Distance(Where(name), Where(parent)) - Vector3.Distance(at, Bones[Of(parent)].At));
            Is(off < .0012f, "every bone keeps its length (m)", off);
        }
    }

    private bool Bend(float over, float side = 0, float twist = 0, float curl = .3f, float knees = .12f, float look = .35f, float hand = 0, float depth = 0, float lungs = 0, bool legs = true, Vector3 hips = default) {
        var s = Make("ForkShown");
        Set(s, "Side", side); Set(s, "Twist", twist); Set(s, "Curl", curl); Set(s, "LookUp", look); Set(s, "Depth", depth); Set(s, "Lungs", lungs); Set(s, "Legs", legs); Set(s, "Hips", hips);
        ((HashSet<int>)Get(me, "kissTouched")).Clear();
        var done = (bool)Call("ForkPoseBody", body, null, Bones.Length, unit, s, over, knees, hand, null)!;
        Print();
        return done;
    }

    // (every bone of every pose tried, down to the last bit: two builds that print the same pose the same)
    private ulong print = 14695981039346656037; private int prints;
    private void Print() {
        prints++;
        foreach(var part in new ReadOnlySpan<uint>(pose->ModelPose.Data, Bones.Length * sizeof(hkQsTransformf) / 4)) print = (print ^ part) * 1099511628211;
    }

    private void Start() {
        me = RuntimeHelpers.GetUninitializedObject(P);   // (the plugin, never started: only what the posing keeps its notes in)
        foreach(var name in new[] { "kissTouched", "kissBefore", "restTurns", "reachTouched" }) Set(me, name, Activator.CreateInstance(Field(me, name).FieldType));
        Set(me, "armsWere", new Quaternion[2]);
        Set(me, "armsHad", new bool[2]);
        Set(me, "armsHang", 1f);
        body = Make("Body");
        Build();
        var preview = P.GetField("handPreviewPose", All)!;   // (a pose that's read and written as it lies, not through the game)
        preview.SetValue(null, Pointer.Box(pose, preview.FieldType));
        unit = (float)Call("KissUnit", body, null, Bones.Length)!;
    }

    public int Run(bool whole) {
        Start();
        Is(unit is > .7f and < 1.4f, "the body's size", unit);
        Kept();
        Bends();
        Feet();
        if(whole) { Bar(); Claws(); }
        var (ours, oursTimes) = (print, prints);
        Theirs();
        (var theirs, var theirsTimes, print, prints) = (print, prints, ours, oursTimes);
        Held();
        foreach(var (name, over) in new[] { ("standing", 0f), ("bend 45", 45f), ("bend 80", 80f), ("bend 110", 110f) }) { Stand(0, 0); if(over > 0) Bend(over); Keep(name); }
        if(csv != null) File.WriteAllLines(csv, lines);
        foreach(var (what, (times, worst)) in said) Console.WriteLine($"FAILED  {what}: {times} times, worst {worst:0.####}");
        Console.WriteLine($"        {prints:N0} poses, fingerprint {print:x16}; the original's hands and arms: {theirsTimes:N0}, {theirs:x16}");
        Console.WriteLine($"{ran - failed} of {ran} passed");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>What's kept: the bar's slots, and Slappy & Grabby's settings taken over.</summary>
    private void Kept() {
        var barType = plugin.GetType("GrabbySlappy.QuickBarSettings")!;
        var bar = Activator.CreateInstance(barType)!;
        object? Do(string name, params object[] with) => barType.GetMethod(name, All)!.Invoke(bar, with);
        foreach(var across in new[] { 1, 5, 8, 12, 99 }) foreach(var rows in new[] { 0, 1, 3, 5, 9 }) foreach(var upright in new[] { false, true }) {
            Set(bar, "Across", across); Set(bar, "Rows", rows); Set(bar, "Vertical", upright);
            Do("Tidy");
            var (columns, down) = ((int, int))barType.GetProperty("Grid", All)!.GetValue(bar)!;
            var shown = (int)barType.GetProperty("Shown", All)!.GetValue(bar)!;
            var places = new HashSet<(int, int)>();
            for(var i = 0; i < shown; i++) { var (c, r) = ((int, int))Do("Cell", i)!; Is(c >= 0 && r >= 0 && c < columns && r < down && places.Add((c, r)), "every slot of the bar its own place on it"); }
            Is(shown == columns * down && shown <= ((string?[])Get(bar, "Slots")).Length, "as many slots as places");
        }
        // an older bar: ten slots, one row of five - all kept
        Set(bar, "Slots", new string?[] { "main:kiss", " ", "prop:rp_wine", null, null, null, null, null, null, "sign:Peace" });
        Do("Tidy");
        var slots = (string?[])Get(bar, "Slots");
        Is(slots.Length == 60 && slots[0] == "main:kiss" && slots[1] == null && slots[9] == "sign:Peace", "an older bar's slots are kept");

        var json = AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName("Newtonsoft.Json"));
        Type J(string name) => json.GetType("Newtonsoft.Json." + name)!;
        object How(string types, string? metadata) {
            var how = Activator.CreateInstance(J("JsonSerializerSettings"))!;
            how.GetType().GetProperty("TypeNameHandling")!.SetValue(how, Enum.Parse(J("TypeNameHandling"), types));
            if(metadata != null) how.GetType().GetProperty("MetadataPropertyHandling")!.SetValue(how, Enum.Parse(J("MetadataPropertyHandling"), metadata));
            return how;
        }
        var settings = plugin.GetType("GrabbySlappy.Settings")!;
        var had = Activator.CreateInstance(settings)!;
        Set(had, "SyncKey", "a-secret"); Set(had, "MaxDistance", 7.5f); Set(had, "KissKey", 0x24B);
        var pair = Activator.CreateInstance(plugin.GetType("GrabbySlappy.SyncPair")!)!;
        Set(pair, "Uid", "friend"); Set(pair, "KissOk", true);
        ((System.Collections.IList)Get(had, "SyncPairs")).Add(pair);
        var convert = J("JsonConvert");
        // (as Dalamud writes a plugin's settings, the other plugin's name in it)
        var text = (string)convert.GetMethod("SerializeObject", new[] { typeof(object), J("Formatting"), J("JsonSerializerSettings") })!.Invoke(null, new[] { had, Enum.Parse(J("Formatting"), "Indented"), How("Objects", null) })!;
        text = text.Replace(", " + plugin.GetName().Name + "\"", ", GrabbySlappy\"");
        Is(text.Contains("GrabbySlappy.Settings, GrabbySlappy"), "written as the other plugin's");
        var read = convert.GetMethod("DeserializeObject", new[] { typeof(string), typeof(Type), J("JsonSerializerSettings") })!.Invoke(null, new[] { text, settings, How("None", null) })!;
        var pairs = (System.Collections.IList)Get(read, "SyncPairs");
        Is((string)Get(read, "SyncKey") == "a-secret" && (float)Get(read, "MaxDistance") == 7.5f && (int)Get(read, "KissKey") == 0x24B, "taken over: your code and settings");
        Is(pairs.Count == 1 && (string)Get(pairs[0]!, "Uid") == "friend" && (bool)Get(pairs[0]!, "KissOk"), "taken over: your pairs and what they may do");
        Is(Get(read, "Fork") != null, "the fork's own settings are there too");
        // a settings file with nonsense in it
        var fork = Activator.CreateInstance(plugin.GetType("GrabbySlappy.ForkSettings")!)!;
        Set(fork, "BreathRate", float.NaN); Set(fork, "BendTo", 9000f); Set(fork, "MarkColour", new Vector3(float.PositiveInfinity, -4, 2)); Set(fork, "Commands", new List<string> { "/hug", "rm -rf", "", null! }); Set(fork, "BitePairs", null);
        fork.GetType().GetMethod("Tidy", All)!.Invoke(fork, null);
        var colour = (Vector3)Get(fork, "MarkColour");
        Is((float)Get(fork, "BreathRate") == 24 && (float)Get(fork, "BendTo") == 110 && colour is { Y: 0, Z: 1 } && float.IsFinite(colour.X) && ((List<string>)Get(fork, "Commands")).SequenceEqual(new[] { "/hug" }) && Get(fork, "BitePairs") != null, "nonsense in the file put right");
    }

    private float Const(string name) => (float)M.GetField(name, All)!.GetValue(null)!;

    private void Bends() {
        // bent every way: the feet don't move, no bone's stretched, the arms hang as they hung, the back goes as far as asked
        for(var i = 0; i < 4000; i++) {
            Stand(i % 5 == 0 ? 0 : 4, i % 3 == 0 ? 0 : R(180));
            var plain = i % 2 == 0;
            float over = i % 7 == 0 ? 110 : random.NextSingle() * 130 - 20, side = plain ? 0 : R(30), twist = plain ? 0 : R(45);
            Vector3 left = Where("j_asi_d_l"), right = Where("j_asi_d_r"), hips = Where("n_hara");
            Quaternion leftTurn = Off("j_asi_d_l"), rightTurn = Off("j_asi_d_r"), arm = Off("j_ude_a_l"), chest = Off("j_sebo_c");
            Is(Bend(over, side, twist, random.NextSingle(), random.NextSingle(), random.NextSingle()), "a body that can be bent");
            Is(Vector3.Distance(left, Where("j_asi_d_l")) < .002f, "left foot stays (m)", Vector3.Distance(left, Where("j_asi_d_l")));
            Is(Vector3.Distance(right, Where("j_asi_d_r")) < .002f, "right foot stays (m)", Vector3.Distance(right, Where("j_asi_d_r")));
            Is(Between(leftTurn, Off("j_asi_d_l")) < .6f && Between(rightTurn, Off("j_asi_d_r")) < .6f, "feet stay flat (deg)", Between(leftTurn, Off("j_asi_d_l")));
            Is(Between(arm, Off("j_ude_a_l")) < .6f, "arms hang as they hung (deg)", Between(arm, Off("j_ude_a_l")));
            if(plain) { var off = MathF.Abs(Between(chest, Off("j_sebo_c")) - MathF.Abs(over)); Is(off < 1.2f, "the chest's bent as far as asked (deg)", off); }
            Is(hips.Y - Where("n_hara").Y < .42f, "the hips don't drop out (m)", hips.Y - Where("n_hara").Y);
            Lengths();
        }
        // not bent at all: nothing's changed
        Stand(3, 40);
        var before = Bones.Select(b => Where(b.Name)).ToArray();
        Bend(0, knees: 0);
        for(var i = 0; i < Bones.Length; i++) Is(Vector3.Distance(before[i], Where(Bones[i].Name)) < .0025f, "no bend, no change (m)", Vector3.Distance(before[i], Where(Bones[i].Name)));
        // forward's forward, whichever way they face
        foreach(var facing in new[] { 0f, 90f, 200f }) {
            Stand(0, facing);
            Bend(80);
            var ahead = Vector3.Transform(Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitY, facing * Deg));
            Is(Vector3.Dot(Where("j_kao") - Where("n_hara"), ahead) > .3f && Where("j_kao").Y < 1.25f, "bent over: the head's ahead of the hips and down (m)", Where("j_kao").Y);
            Is(Vector3.Dot(Where("j_asi_a_l"), ahead) < Vector3.Dot(Where("j_asi_d_l"), ahead), "bent over: the hips go back behind the feet");
            Is(Where("j_te_l").Y - Where("j_ude_a_l").Y < -.4f, "bent over: the hands hang down");
        }
        Stand(0, 0); Bend(0, side: 30, knees: 0, look: 0);
        Is(Where("j_kao").X < -.1f, "sideways: to the right (m)", Where("j_kao").X);
        Stand(0, 0); Bend(Const("PickOver"), knees: Const("PickKnees"), hand: 1);
        Is(Where("j_te_r").Y < .21f, "picking up: the wrist a hand's length off the floor (m)", Where("j_te_r").Y);
        Lengths(); Keep("pick up");
        Stand(0, 0); Bend(0, knees: 0, look: 0, depth: 1, lungs: 1);
        var full = Where("j_ude_a_l").Y;
        Is(Vector3.Distance(Where("j_asi_d_l"), Bones[Of("j_asi_d_l")].At) < .002f, "breathing: the feet stay");
        Stand(0, 0); Bend(0, knees: 0, look: 0, depth: 1, lungs: 0);
        Is(full - Where("j_ude_a_l").Y is > .004f and < .05f, "breathing: the shoulders go up and down (m)", full - Where("j_ude_a_l").Y);
        Stand(0, 0);
        var knee = Where("j_asi_b_l");
        Bend(40, curl: .5f, legs: false);
        Is(Where("j_asi_b_l") == knee, "sat down: the legs stay");
        Lengths();
    }

    private Type? soleType;
    private float needs;
    private object SoleOf(int side) {
        var x = side == 0 ? 1f : -1f;
        return Activator.CreateInstance(soleType ??= M.GetNestedType("Sole", All)!, new Vector3(.085f * x, .085f, -.03f), new Vector3(.085f * x, 0, -.065f), new Vector3(.09f * x, 0, .08f))!;
    }

    /// <summary>A foot put there: how far that bit of its sole ends up from the spot, how short the leg was, how far off flat it lies (degrees).</summary>
    private (float Off, float Short, float Flat) Put(int side, Vector3 spot, Vector3 normal, float yaw = 0, float along = .6f, float press = 0, float stomp = 100, float weight = 1, bool stand = true, float dropped = 0) {
        if(stand) Stand(0, 0);
        var foot = Make("FootShown");
        Set(foot, "Weight", weight);
        var plant = Make("FootPlant", (nint)0, -1, spot, normal, yaw, press, along);
        var legs = new object?[] { body, null, Bones.Length, side, null };
        Is((bool)Call("ForkLegsAt", legs)!, "legs to put");
        ((HashSet<int>)Get(me, "kissTouched")).Clear();
        var sole = SoleOf(side);
        Call("ForkPoseFoot", body, null, unit, side, legs[4], foot, plant, sole, spot, normal, stomp, Quaternion.Identity, 1f, dropped);
        Print();
        needs = (float)Get(foot, "Needs");
        Vector3 Bit(string name) => (Vector3)soleType!.GetProperty(name, All)!.GetValue(sole)!;
        var ankle = "j_asi_d_" + (side == 0 ? "l" : "r");
        var turned = Off(ankle);
        var touches = Where(ankle) + Vector3.Transform(Vector3.Lerp(Bit("Heel"), Bit("Ball"), along) - Bit("Ankle"), turned);
        Lengths();
        return (Vector3.Distance(touches, spot), (float)Get(foot, "Short"), MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Transform(Vector3.UnitY, turned), normal), -1, 1)) / Deg);
    }

    /// <summary>More than an ankle bends: the sole's let off lying flat there.</summary>
    private bool Bent(int side, Vector3 spot, Vector3 normal) => Vector3.Dot(normal, Vector3.Normalize(Where(side == 0 ? "j_asi_a_l" : "j_asi_a_r") - spot)) < MathF.Cos(51 * Deg);

    private void Feet() {
        for(var i = 0; i < 3000; i++) {
            var side = i & 1;
            // the floor and low things, ahead and to the side
            var spot = new Vector3((side == 0 ? 1 : -1) * (.02f + random.NextSingle() * .25f), random.NextSingle() * .35f, .05f + random.NextSingle() * .35f);
            var (off, lacks, flat) = Put(side, spot, Vector3.UnitY, R(30), random.NextSingle());
            if(lacks <= 0) { Is(off < .002f, "sole on its spot, level (m)", off); Is(Bent(side, spot, Vector3.UnitY) || flat < .6f, "sole flat on it (deg)", flat); }
            // tilted, within what an ankle does
            var slope = Vector3.Transform(Vector3.UnitY, Quaternion.CreateFromYawPitchRoll(random.NextSingle() * 6.28f, random.NextSingle() * .5f, 0));
            (off, lacks, flat) = Put(side, spot + Vector3.UnitY * .1f, slope);
            if(lacks <= 0) { Is(off < .002f, "sole on its spot, tilted (m)", off); Is(Bent(side, spot + Vector3.UnitY * .1f, slope) || flat < 1f, "sole flat on a slope (deg)", flat); }
        }
        // a long step: the hips come down for it, frame by frame - and stay there, no bobbing
        foreach(var spot in new[] { new Vector3(.10f, 0, .42f), new Vector3(.24f, 0, .36f), new Vector3(.08f, .05f, .24f) }) {
            var hips = Vector3.Zero;
            float lowest = 0, rose = 0; (float Off, float Short, float Flat) got = default;
            for(var frame = 0; frame < 180; frame++) {
                Stand(0, 0);
                Bend(0, knees: 0, look: 0, hips: hips);
                got = Put(0, spot, Vector3.UnitY, stand: false, dropped: -hips.Y * unit);
                var to = (Vector3)M.GetMethod("FeetHips", All)!.Invoke(null, new object[] { (1f, needs), (0f, 0f) })!;
                hips += (to - hips) * (1 - MathF.Exp(-7f / 60));
                lowest = MathF.Min(lowest, hips.Y);
                rose = MathF.Max(rose, hips.Y - lowest);
            }
            Is(got.Off < .003f && got.Short <= 0, "a long step: the foot gets there (m)", got.Off);
            Is(rose < .002f, "a long step: the hips settle, no bobbing (m)", rose);
            Is(Vector3.Distance(Where("j_asi_d_r"), Bones[Of("j_asi_d_r")].At) < .002f, "a long step: the other foot stays");
            if(spot.Z > .4f) Keep("long step");
        }
        // someone lying in front, someone stood in front, a wall
        foreach(var (name, spot, normal) in new[] {
            ("step on someone lying down", new Vector3(.06f, .26f, .32f), Vector3.UnitY), ("foot on a thigh", new Vector3(.05f, .62f, .42f), Vector3.Normalize(new Vector3(0, .5f, -1))),
            ("foot on a chest", new Vector3(.03f, .95f, .50f), Vector3.Normalize(new Vector3(0, .15f, -1))), ("foot on a wall", new Vector3(.08f, .55f, .55f), -Vector3.UnitZ) }) {
            var (off, lacks, flat) = Put(0, spot, normal);
            Console.WriteLine($"        {name}: sole {off * 1000:0.0} mm off its spot, leg {lacks * 100:0.0} cm short, {flat:0} deg from flat");
            Is(off < .004f && lacks <= 0, name + " (m)", off);
            Is(Vector3.Dot(Where("j_asi_b_l") - Vector3.Lerp(Where("j_asi_a_l"), Where("j_asi_d_l"), .5f), new Vector3(0, .4f, 1)) > 0, name + ": the knee's up and ahead");
            Keep(name);
        }
        Is(Put(0, new Vector3(0, 0, 2), Vector3.UnitY).Short > .5f, "far away: said to be out of reach");
        var pressed = Put(0, new Vector3(.08f, .2f, .2f), Vector3.UnitY, press: 1).Off;
        Is(pressed is > .008f and < .014f, "pressed: a centimetre in (m)", pressed);
        Put(0, new Vector3(.08f, 0, .24f), Vector3.UnitY, stomp: .30f);
        var up = Where("j_asi_d_l").Y;
        Keep("stomp, knee up");
        Put(0, new Vector3(.08f, 0, .24f), Vector3.UnitY, stomp: .40f);
        Is(up - Where("j_asi_d_l").Y > .2f, "a stomp comes from well above (m)", up - Where("j_asi_d_l").Y);
        Keep("stomp, landed");
        // from where it stood to its spot: no jumps
        var last = Vector3.Zero;
        for(var step = 0; step <= 50; step++) {
            Put(0, new Vector3(.1f, .3f, .3f), Vector3.UnitY, weight: step / 50f);
            var now = Where("j_asi_d_l");
            if(step > 0) Is(Vector3.Distance(now, last) < .035f, "goes there smoothly (m a step)", Vector3.Distance(now, last));
            last = now;
        }
        // bent over with a foot on someone at the same time
        Stand(0, 0);
        Bend(50, hips: new Vector3(-.045f, 0, 0));
        var stands = Where("j_asi_d_r");
        var both = Put(0, new Vector3(.06f, .26f, .32f), Vector3.UnitY, stand: false);
        Is(both.Off < .004f, "bent over, a foot on someone (m)", both.Off);
        Is(Vector3.Distance(stands, Bones[Of("j_asi_d_r")].At) < .002f, "...and the other stays");
        Keep("bent over, foot on someone");
    }
}
