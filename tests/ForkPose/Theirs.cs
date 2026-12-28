using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

// The original's own hands and arms, on a skeleton with fingers: nothing told right or wrong here, only written down to the last bit -
// so a change under them (how bones are found, say) can be told to have changed nothing: `print` on the build before and the one after.
unsafe sealed partial class Tests {
    /// <summary>The same body with fingers, and the little bones an arm's skin hangs on.</summary>
    private void Fingers() {
        FingerBones();
        methods.Clear();
        Start();
        foreach(var field in P.GetFields(All).Where(f => !f.IsStatic && f.GetValue(me) == null && f.FieldType is { IsAbstract: false } t && (t.IsGenericType || t.Name == "Settings") && t.GetConstructor(Type.EmptyTypes) != null)) field.SetValue(me, Activator.CreateInstance(field.FieldType));
    }

    private void FingerBones() {
        var more = Bones.ToList();
        foreach(var (s, x) in new[] { ("l", 1f), ("r", -1f) }) {
            Vector3 On(float out_, float down, float ahead) => new((.30f + out_) * x, .90f - down, .02f + ahead);
            var across = .03f;
            foreach(var finger in new[] { "hito", "naka", "kusu", "ko" }) {
                more.Add(($"j_{finger}_a_{s}", "j_te_" + s, On(.01f, .085f, across)));
                more.Add(($"j_{finger}_b_{s}", $"j_{finger}_a_{s}", On(.012f, .125f, across)));
                more.Add(($"iv_{finger}_c_{s}", $"j_{finger}_b_{s}", On(.010f, .150f, across)));
                across -= .02f;
            }
            more.Add(("j_oya_a_" + s, "j_te_" + s, On(-.01f, .03f, .035f)));
            more.Add(("j_oya_b_" + s, "j_oya_a_" + s, On(-.012f, .065f, .045f)));
            more.Add(("n_hte_" + s, "j_ude_b_" + s, On(0, -.02f, 0)));
            more.Add(("n_hhiji_" + s, "j_ude_b_" + s, new(.24f * x, 1.12f, -.03f)));
            more.Add(("n_hkata_" + s, "j_ude_a_" + s, new(.14f * x, 1.36f, -.02f)));
        }
        Bones = more.ToArray();
        restTurn = new Quaternion[Bones.Length];
    }

    private void Theirs() {
        (print, prints) = (14695981039346656037, 0);
        var (keptBones, keptTurn, keptMe, keptBody, keptUnit) = (Bones, restTurn, me, body, unit);
        var (keptPose, keptSkeleton) = ((nint)pose, (nint)skeleton);
        Fingers();
        var ran_ = new SortedDictionary<string, int>();
        void Mix(object? value) {
            switch(value) {
                case null: print = (print ^ 7) * 1099511628211; break;
                case float f: print = (print ^ BitConverter.SingleToUInt32Bits(f)) * 1099511628211; break;
                case Vector3 v: Mix(v.X); Mix(v.Y); Mix(v.Z); break;
                case Quaternion q: Mix(q.X); Mix(q.Y); Mix(q.Z); Mix(q.W); break;
                case bool or int or short: print = (print ^ (uint)Convert.ToInt32(value)) * 1099511628211; break;
                case HashSet<int> set: foreach(var one in set.Order()) Mix(one); break;
                default: if(value.GetType().DeclaringType == P) foreach(var f in value.GetType().GetFields(All)) if(f.FieldType == typeof(float) || f.FieldType == typeof(Vector3) || f.FieldType == typeof(Quaternion) || f.FieldType == typeof(int)) Mix(f.GetValue(value)); break;
            }
        }
        void Do(string name, params object?[] with) {
            try { Mix(Call(name, with)); foreach(var one in with) Mix(one); Print(); ran_[name] = ran_.GetValueOrDefault(name) + 1; }
            catch(TargetInvocationException ex) { Mix(ex.InnerException!.GetType().Name.Length); ran_[name + " (" + ex.InnerException!.GetType().Name + ")"] = ran_.GetValueOrDefault(name + " (" + ex.InnerException!.GetType().Name + ")") + 1; }
        }
        for(var i = 0; i < 1500; i++) {
            var side = i & 1; var s = side == 0 ? "l" : "r";
            Stand(i < 2 ? 0 : 5 + i % 50, R(180));
            int upper = Of("j_ude_a_" + s), fore = Of("j_ude_b_" + s), hand = Of("j_te_" + s);
            Do("PalmNormal", body, null, side, null, null, null);
            Do("GripFrame", body, null, side, (i & 2) == 0, null, null, null, null, null);
            Do("FingerTip", body, null, side, null);
            Do("ArmTop", body, null, side, upper);
            Do("PalmCentre", body, null, side, Where("j_te_" + s));
            Do("JointOver", body, null, "j_ude_a_" + s, R(15));
            Do("JointOver", body, null, "j_sako_" + s, 0f);
            Do("JointOver", body, null, "j_te_" + s, 0f);
            Do("NaturalArmRest", body, null, side, upper, fore, hand);
            Do("ArmShoulderHelper", body, null, side, upper, new HashSet<int>());
            Do("ArmElbowHelper", body, null, side, upper, fore, new HashSet<int>());
            Do("ArmWristHelper", body, null, side, R(1.5f), new HashSet<int>());
            Do("CupHand", body, null, side, Vector3.Normalize(new Vector3(R(1), R(1), R(1) + .01f)), new HashSet<int>());
            Do("LeashGripFingers", body, null, side, new HashSet<int>());
            Do("PoseSignFingers", body, null, side, Enumerable.Range(0, 64).Select(_ => R(40)).ToArray(), new HashSet<int>());
        }
        Console.WriteLine("        the original's: " + string.Join(", ", ran_.Select(r => $"{r.Key} {r.Value}")));
        (Bones, restTurn, me, body, unit) = (keptBones, keptTurn, keptMe, keptBody, keptUnit);
        pose = (hkaPose*)keptPose; skeleton = (hkaSkeleton*)keptSkeleton;
        methods.Clear();
        var preview = P.GetField("handPreviewPose", All)!;
        preview.SetValue(null, Pointer.Box(pose, preview.FieldType));
    }
}
