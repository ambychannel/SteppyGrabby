using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;

// Grab, on the two bodies of Held.cs: whatever's taken hold of comes along - a head, an arm, a leg, all of them - and goes back when it's let go of.
unsafe sealed partial class Tests {
    private float strideMost;

    /// <summary>That many frames, the body that's held posed before the hands, as the plugin has it.</summary>
    private void Pulled(int many, Action<int>? each = null) {
        for(var i = 0; i < many; i++) {
            each?.Invoke(i);
            Still();
            Set(me, "renderFrame", ++frame);
            Set(me, "lastDt", 1f / 60); Set(me, "lastDtReal", 1f / 60);
            foreach(var one in new[] { you, them }) { var stamps = (int[])Get(one.Cloud, "FrameStamp"); Array.Fill(stamps, -1); }
            Call("ApplyForkGrabs");
            var apply = P.GetMethods(All).First(m => m.Name == "ApplyHandSet" && m.GetParameters().Length == 6);
            apply.Invoke(me, new object[] { you.Address, Hands, true, new List<nint>(), true, false });
        }
        On(you);
    }

    /// <summary>Where what that hand holds is now (from your feet - you're stood at the middle of everything).</summary>
    private Vector3 HeldNow(int side) { var with = new object?[] { you.Address, Hands[side], null }; return (bool)P.GetMethod("ForkPullNow", All)!.Invoke(me, with)! ? World(you, (Vector3)with[2]!) : new(float.NaN); }
    private void Pull(int side, Vector3 to) => Set(Get(Hold(side), "Pull"), "At", Vector3.Transform(to - you.At, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -you.Facing * Deg)));
    private Vector3 Theirs(string bone) { On(them); var at = World(them, Where(bone)); On(you); return at; }

    private bool Takes(Someone who, Vector3 spot, int side) {
        var vertex = Spot(who, (p, n) => Vector3.Distance(p, spot));
        if(!Grab(who, vertex, side)) return false;
        Pulled(30);
        Set(Hold(side), "Pull", Make("Pulling"));
        Pull(side, HeldNow(side));
        return true;
    }

    private static Vector3 OnBone(string from, string to, float along) => Vector3.Lerp(Bones[Of(from)].At, Bones[Of(to)].At, along) + new Vector3(0, 0, .03f);
    private Vector3[] Pose(Someone who) { On(who); var all = Enumerable.Range(0, Bones.Length).Select(i => At(pose->ModelPose.Data[i])).ToArray(); On(you); return all; }

    private void Grabs() {
        foreach(var (name, value) in new (string, object)[] { ("GrabWeight", .35f), ("GrabLoose", .5f), ("GrabStays", true), ("MoveMe", true) }) Set(fork, name, value);
        Stands(them, new(0, 0, .46f), 180);
        Still(); var neutral = Pose(them); var length = Lengths(them);
        var say = new List<string>();
        foreach(var (what, spot, by) in new[] {
            ("the back of the head", new Vector3(0, 1.66f, -.07f), new Vector3(.02f, -.04f, -.15f)), ("a cheek", new(-.06f, 1.58f, .08f), new(.10f, 0, .02f)), ("the top of the head", new(0, 1.71f, .02f), new(0, -.25f, -.05f)),
            ("the neck", new(-.03f, 1.45f, .05f), new(.05f, -.03f, -.10f)), ("a shoulder", new(-.12f, 1.36f, .03f), new(.05f, 0, -.12f)), ("the waist", new(-.12f, 1.02f, .05f), new(-.12f, 0, -.05f)),
            ("an upper arm", OnBone("j_ude_a_r", "j_ude_b_r", .6f), new(.05f, .05f, -.08f)), ("an elbow", OnBone("j_ude_a_r", "j_ude_b_r", .95f), new(.05f, .15f, -.12f)), ("a forearm", OnBone("j_ude_b_r", "j_te_r", .5f), new(.10f, .30f, -.10f)), ("a wrist", OnBone("j_ude_b_r", "j_te_r", .95f), new(-.05f, .45f, -.15f)),
            ("a thigh", new(-.10f, .70f, .06f), new(.02f, .12f, -.12f)), ("a shin", new(-.10f, .35f, .05f), new(.02f, .25f, -.15f)) }) {
            const int side = 1;
            if(!Takes(them, spot, side)) { Is(false, $"{what}: taken hold of"); continue; }
            Vector3 from = HeldNow(side); var palm = Vector3.Distance(Palm(side), from);
            Pulled(40);
            Is(Vector3.Distance(HeldNow(side), from) < .004f, $"{what}: held still, nothing moves", Vector3.Distance(HeldNow(side), from));
            // dragged there over two thirds of a second, and kept there
            float jump = 0, off = 0, slid = 0; var last = Pose(them);
            void Look(int _) { }
            for(var i = 0; i < 160; i++) {
                Pull(side, from + by * Math.Clamp(i / 40f, 0f, 1f));
                Pulled(1, Look);
                var now = Pose(them);
                for(var b = 0; b < now.Length; b++) { var by2 = Vector3.Distance(now[b], last[b]); if(by2 > .06f) Console.WriteLine($"          JUMP {what} frame {i}: {Bones[b].Name} {by2 * 1000:0} mm"); jump = MathF.Max(jump, by2); }
                foreach(var foot in new[] { "j_asi_d_l", "j_asi_d_r" }) { var f = Of(foot); if(MathF.Abs(now[f].Y - neutral[f].Y) < .0005f && MathF.Abs(last[f].Y - neutral[f].Y) < .0005f) slid = MathF.Max(slid, Vector3.Distance(now[f], last[f])); }
                last = now;
                off = MathF.Max(off, Vector3.Distance(Palm(side), HeldNow(side)));
            }
            var there = Vector3.Distance(HeldNow(side), from + by);
            Is(there < .035f, $"{what}: comes to where it's pulled", there);
            Is(off < palm + .03f, $"{what}: the hand stays on it", off - palm);
            Is(jump < .06f, $"{what}: no jump", jump);
            Is(slid < .002f, $"{what}: no foot slides", slid);
            var worst = Lengths(them).Zip(length, (a, b) => MathF.Abs(a - b)).Max();
            Is(worst < .001f, $"{what}: every bone as long as it was", worst);
            say.Add($"{what} {there * 100:0.0}");
            // the hand gone: back as it was, every bone of it
            Set(Hold(side), "Pull", null); Set(Hold(side), "Releasing", true);
            jump = 0; var frames = 0; last = Pose(them);
            for(; frames < 600 && ((ICollection)Get(me, "forkPulled")).Count > 0; frames++) { Pulled(1); var now = Pose(them); for(var b = 0; b < now.Length; b++) { var by2 = Vector3.Distance(now[b], last[b]); if(by2 > .075f) Console.WriteLine($"          SNAP {what} frame {frames}: {Bones[b].Name} {by2 * 1000:0} mm"); jump = MathF.Max(jump, by2); } last = now; }
            Is(frames is > 10 and < 500, $"{what}: over after a while", frames);
            Is(Pose(them).Zip(neutral, Vector3.Distance).Max() < 1e-4f, $"{what}: as they were", Pose(them).Zip(neutral, Vector3.Distance).Max());
            Is(jump < .075f, $"{what}: let go, no snap", jump);
        }
        Console.WriteLine("        grabbed and pulled, how far off where it's wanted (cm): " + string.Join(", ", say));

        // walked off with, by the head and by a wrist: they come after, on their feet
        foreach(var (what, spot) in new[] { ("the head", new Vector3(0, 1.66f, -.07f)), ("a wrist", OnBone("j_ude_b_r", "j_te_r", .95f)) }) {
            Stands(you, Vector3.Zero, 0);
            Is(Takes(them, spot, 1), $"{what}, to walk off with");
            Pulled(20);
            float jump = 0, behind = 0, tall = 9; var last = Pose(them); var ankle = Of("j_asi_d_l"); int steps = 0; var up = false;
            for(var i = 0; i < 360; i++) {
                // (backwards, a metre and a half in two seconds)
                Stands(you, new(0, 0, -1.5f * Math.Clamp(i / 120f, 0, 1)), 0);
                Pulled(1);
                var now = Pose(them);
                for(var b = 0; b < now.Length; b++) jump = MathF.Max(jump, Vector3.Distance(now[b], last[b]));
                var lifted = now[ankle].Y > neutral[ankle].Y + .01f; if(lifted && !up) steps++; up = lifted;
                last = now;
                if(i > 20) behind = MathF.Max(behind, Vector3.Distance(World(you, (Vector3)Get(Get(Hold(1), "Pull"), "At")), HeldNow(1)));
                tall = MathF.Min(tall, now[Of("j_kosi")].Y);
            }
            var went = Theirs("j_kosi").Z - World(them, neutral[Of("j_kosi")]).Z;
            Is(went < -.95f && went > -1.75f, $"{what}: they come along", went);
            Is(steps >= 2, $"{what}: stepping", steps); Is(behind < .35f, $"{what}: not left behind", behind); Is(jump < .09f, $"{what}: walked off with, no jump", jump); Is(tall > .66f, $"{what}: on their feet", tall);
            Is(!Off(1), "the hand's still on them");
            Console.WriteLine($"        walked off 1.5 m with {what}: they came {-went:0.00} m, {steps} steps of the left foot, what's held {behind * 100:0} cm behind the hand at most, {jump * 1000:0} mm a frame at most");
            Set(Hold(1), "Pull", null); Set(Hold(1), "Releasing", true);
            Pulled(420);
            Is(Pose(them).Zip(neutral, Vector3.Distance).Max() < 1e-4f, $"{what}: back in their own place", Pose(them).Zip(neutral, Vector3.Distance).Max());
            Stands(you, Vector3.Zero, 0);
        }

        // much too far: it slips
        Is(Takes(them, new(0, 1.66f, -.07f), 1), "a head, to be lost"); Pulled(10);
        Stands(you, new(0, 0, -7f), 0); Pulled(60);
        Is(((ICollection)Get(me, "forkSlips")).Count == 1 || (bool)Get(Hold(1), "Away"), "pulled much too far: it slips");
        Get(me, "forkSlips").GetType().GetMethod("Clear")!.Invoke(Get(me, "forkSlips"), null);
        Hands[1] = null; Stands(you, Vector3.Zero, 0); Pulled(500);

        // by both hands; your own head by your own hand; sat down, only what can does
        Is(Takes(them, new(0, 1.66f, -.07f), 1), "two hands: a head"); var other = Hold(1);
        var arm = Spot(them, (p, n) => Vector3.Distance(p, new(.30f, 1.0f, .02f)));
        var pullsHead = Hands[1]; Grab(them, arm, 0); Hands[1] = pullsHead; Pulled(20);
        Set(Hold(0), "Pull", Make("Pulling")); Pull(0, HeldNow(0)); Vector3 a0 = HeldNow(0), h0 = HeldNow(1);
        Pull(0, a0 + new Vector3(-.05f, .25f, -.05f)); Pull(1, h0 + new Vector3(0, -.05f, -.12f)); Pulled(150);
        Is(Vector3.Distance(HeldNow(0), a0 + new Vector3(-.05f, .25f, -.05f)) < .03f && Vector3.Distance(HeldNow(1), h0 + new Vector3(0, -.05f, -.12f)) < .03f, "a head and an arm at once", MathF.Max(Vector3.Distance(HeldNow(0), a0 + new Vector3(-.05f, .25f, -.05f)), Vector3.Distance(HeldNow(1), h0 + new Vector3(0, -.05f, -.12f))));
        Hands[0] = Hands[1] = null; Pulled(500);
        Is(Takes(you, new(.05f, 1.60f, .10f), 1), "your own face"); var own = HeldNow(1); Pull(1, own + new Vector3(-.08f, -.05f, 0)); Pulled(120);
        Is(Vector3.Distance(HeldNow(1), own + new Vector3(-.08f, -.05f, 0)) < .03f && !Off(1), "your own head turned by your own hand", Vector3.Distance(HeldNow(1), own + new Vector3(-.08f, -.05f, 0)));
        Hands[1] = null; Pulled(500);

        // what may be pulled by, and what not
        var joint = P.GetMethods(All).First(m => m.Name == "PullPart");
        foreach(var (bone, part) in new[] { ("j_kao", 5), ("j_f_mab_l", 5), ("j_kami_a", 5), ("j_kubi", 4), ("j_sako_l", 3), ("j_ude_a_l", 6), ("j_ude_a_r", 8), ("j_te_r", 9), ("n_hte_l", 7), ("j_asi_a_l", 10), ("j_asi_d_r", 13), ("j_kosi", 0), ("iv_ochinko_a", -1), ("j_sippo_a", -1), ("n_sippo_c", -1), ("j_buki_kosi_l", -1), ("j_sk_f_a_l", -1) })
            Is((int)joint.Invoke(null, new object[] { bone })! == part, $"{bone} goes with {part}", (int)joint.Invoke(null, new object[] { bone })!);

        // sent and read again, and nonsense
        Is(Takes(them, new(0, 1.66f, -.07f), 1), "a grab to send"); Pull(1, new(.123f, 1.456f, .789f));
        var text = (string)Call("ForkState")!;
        var json = System.Text.Json.JsonDocument.Parse("{\"x\":1" + text + "}").RootElement.GetProperty("sgx");
        var to = Make("BodyExtras"); var receive = P.GetMethod("ReceiveForkPulls", All)!;
        receive.Invoke(null, new[] { to, json });
        Is(((Array)Get(to, "Pulls")).GetValue(1) is Vector3 sent && Vector3.Distance(sent, new(.123f, 1.456f, .789f)) < .005f && !(bool)Get(to, "NotMoved"), "sent and read: " + text);
        Set(fork, "MoveMe", false); json = System.Text.Json.JsonDocument.Parse("{\"x\":1" + (string)Call("ForkState")! + "}").RootElement.GetProperty("sgx"); receive.Invoke(null, new[] { to, json }); Is((bool)Get(to, "NotMoved"), "nobody moves them: said"); Set(fork, "MoveMe", true);
        foreach(var bad in new[] { "{\"g\":[[1,1e30,0,0]]}", "{\"g\":[[1,9999999,0,0]]}", "{\"g\":[[2,0,0,0]]}", "{\"g\":[1,2]}", "{\"g\":[[1,\"a\",0,0]]}", "{\"g\":7}", "{}" }) { receive.Invoke(null, new[] { to, System.Text.Json.JsonDocument.Parse(bad).RootElement }); Is(((Array)Get(to, "Pulls")).GetValue(1) == null, "nonsense from a pair: nothing pulled " + bad); }
        Hands[1] = null; Pulled(500);

        // a pair's hand on your head, as their game says it: you go along - unless you've said nobody moves you, or they may not touch you
        {
            var remotes = (IDictionary)Get(me, "remotes");
            var remote = Make("RemotePlayer"); Set(remote, "Uid", "PAIR"); Set(remote, "Owner", them.Address);
            remotes["PAIR"] = remote;
            Still(); var mine = Pose(you);
            var vertex = Spot(you, (p, n) => Vector3.Distance(p, new(0, 1.66f, -.07f)));
            float Goes(bool may, bool touch) {
                ((IDictionary)Get(me, "forkPulled")).Clear();
                Set(fork, "MoveMe", may);
                var hold = Make("HandHold"); Set(hold, "Side", 1); Set(hold, "Actor", you.Address); Set(hold, "Zone", Its("ZoneDef")!.GetField("SkinZone", All)!.GetValue(null)); Set(hold, "ClickedVertex", vertex); Set(hold, "ClickedCloud", you.Cloud); Set(hold, "Weight", 1f);
                ((Array)Get(remote, "Hands")).SetValue(hold, 1);
                var head = World(you, new(0, 1.66f, -.07f));
                ((Array)Get(Get(remote, "Extras"), "Pulls")).SetValue(Vector3.Transform(head + new Vector3(0, -.10f, .20f) - them.At, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -them.Facing * Deg)), 1);
                TouchFor(touch);
                Pulled(120);
                return Vector3.Distance(Pose(you)[Of("j_kao")], mine[Of("j_kao")]);
            }
            var moved = Goes(true, true); var kept = Goes(false, true); var refused = Goes(true, false); TouchFor(true);
            Is(moved > .12f, "a pair pulls your head: it goes", moved); Is(kept < 1e-4f, "...not if nobody moves you", kept); Is(refused < 1e-4f, "...nor if they may not touch you", refused);
            Console.WriteLine($"        a pair's grab: your head goes {moved * 100:0} cm with it; with \"Pairs can move me\" off {kept * 100:0}, without their touch {refused * 100:0}");
            remotes.Clear(); Set(fork, "MoveMe", true); ((IDictionary)Get(me, "forkPulled")).Clear(); Pulled(5);
        }

        // what it costs
        Is(Takes(them, new(0, 1.66f, -.07f), 1), "a grab to time"); Pull(1, HeldNow(1) + new Vector3(0, -.1f, -.2f)); Pulled(60);
        var clock = System.Diagnostics.Stopwatch.StartNew(); double all = 0;
        for(var i = 0; i < 200; i++) { Still(); Set(me, "renderFrame", ++frame); clock.Restart(); Call("ApplyForkGrabs"); all += clock.Elapsed.TotalMilliseconds; }
        Console.WriteLine($"        a body pulled about: {all / 200:0.000} ms a frame"); Is(all / 200 < 1, "light enough for every frame", (float)(all / 200));
        Hands[1] = null; Pulled(500);
    }

    /// <summary>Whether pairs may touch you.</summary>
    private void TouchFor(bool may) => Set(settings, "DefTouchOk", may);

    /// <summary>How far each bone is from the one it hangs on.</summary>
    private float[] Lengths(Someone who) { var at = Pose(who); return Enumerable.Range(0, Bones.Length).Select(i => Bones[i].Parent is { } up && up != "n_root" ? Vector3.Distance(at[i], at[Of(up)]) : 0f).ToArray(); }
}
