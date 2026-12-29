using System;
using System.Collections;
using System.Linq;
using System.Numerics;
using System.Reflection;

// Locked in place, and what's left on skin: slapped red, lipstick, bites that bleed. On the two bodies of Held.cs.
unsafe sealed partial class Tests {
    /// <summary>A record's or a mark's: whichever it has it as.</summary>
    private object Of_(object on, string name) => on.GetType().GetProperty(name, All) is { } p ? p.GetValue(on)! : Get(on, name);
    private void Lock(Someone who) => Call("ForkLockToggle", who.Address);
    private void LocksNow() => Call("UpdateForkLocks");
    private object? LockOf(Someone who) => ((Array)Get(me, "forkLocks")).Cast<object>().FirstOrDefault(l => (nint)Of_(l, "Who") == who.Address);
    private static System.Text.Json.JsonElement Sgx(string text) => System.Text.Json.JsonDocument.Parse("{\"x\":1" + text + "}").RootElement.GetProperty("sgx");
    private float Far(Vector3[] a, Vector3[] b) => a.Zip(b, Vector3.Distance).Max();

    private void Locks() {
        Stands(you, Vector3.Zero, 0); Stands(them, new(0, 0, .46f), 180); Hands[0] = Hands[1] = null; ((IDictionary)Get(me, "forkPulled")).Clear();
        Still(); Pulled(5); var neutral = Pose(them);
        foreach(var (what, spot, by) in new[] { ("the head", new Vector3(0, 1.66f, -.07f), new Vector3(.02f, -.12f, -.22f)), ("the waist", new(-.12f, 1.02f, .05f), new(-.25f, 0, -.10f)),
            ("a wrist", OnBone("j_ude_b_r", "j_te_r", .95f), new(.05f, .35f, -.20f)), ("an upper arm", OnBone("j_ude_a_r", "j_ude_b_r", .6f), new(.05f, .05f, -.08f)), ("a shin", new(-.10f, .35f, .05f), new(.02f, .30f, -.15f)) }) {
            Is(Takes(them, spot, 1), $"{what}: taken hold of, to be locked"); var from = HeldNow(1);
            for(var i = 0; i < 120; i++) { Pull(1, from + by * Math.Clamp(i / 40f, 0, 1)); Pulled(1); }
            var put = Pose(them);
            Lock(them); Pulled(3); LocksNow();
            Is(Far(Pose(them), put) < .004f, $"{what}: locked, nothing jumps", Far(Pose(them), put));
            Set(Hold(1), "Pull", null); Set(Hold(1), "Releasing", true);
            float jump = 0; var last = Pose(them); for(var i = 0; i < 400; i++) { Pulled(1); var now = Pose(them); jump = MathF.Max(jump, Far(now, last)); last = now; }
            Hands[1] = null; LocksNow();
            Is(Far(last, put) < .035f, $"{what}: let go, they stay as they were put", Far(last, put)); Is(jump < .05f, $"{what}: no snap", jump);
            Is(Far(last, neutral) > .05f, $"{what}: ...and that's not how they'd stand", Far(last, neutral));
            var stays = Far(last, put);
            if(Environment.GetEnvironmentVariable("WHO") != null) Console.WriteLine("   " + string.Join(" ", Enumerable.Range(0, put.Length).Where(b => Vector3.Distance(put[b], last[b]) > .004f).OrderByDescending(b => Vector3.Distance(put[b], last[b])).Take(14).Select(b => $"{Bones[b].Name}:{(last[b] - put[b]) * 1000:0}")));
            // sent to somebody else: their screen puts them the same
            var said = (string)Of_(LockOf(them)!, "Put"); var read = P.GetMethod("LockRead", All)!.Invoke(null, new object[] { said });
            Is(read != null && said.Length <= 180, $"{what}: how they're put is sent ({said?.Length} letters)");
            ((IDictionary)Get(me, "forkPulled")).Clear(); Pulled(400);
            Is(Far(Pose(them), last) < .03f, $"{what}: somebody else sees the same", Far(Pose(them), last));
            // moved on while it's locked: they stay there then
            if(what == "the head") {
                Is(Takes(them, spot, 1), "locked, and taken hold of again"); from = HeldNow(1); Pulled(1);
                Is(Far(Pose(them), last) < .03f, "taken hold of again: nothing jumps", Far(Pose(them), last));
                for(var i = 0; i < 120; i++) { Pull(1, from + new Vector3(.12f, 0, .05f) * Math.Clamp(i / 40f, 0, 1)); Pulled(1); }
                var again = Pose(them); var number = (int)Of_(LockOf(them)!, "Number");
                Is(Far(again, last) > .06f, "locked, they can still be moved", Far(again, last));
                Set(Hold(1), "Pull", null); Set(Hold(1), "Releasing", true); Pulled(400); Hands[1] = null; LocksNow();
                Is(Far(Pose(them), again) < .045f, "...and stay where they're let go of", Far(Pose(them), again)); Is((int)Of_(LockOf(them)!, "Number") > number, "...said anew");
            }
            Console.WriteLine($"        locked in place by {what}: {stays * 1000:0} mm off where they were put, {said!.Length} letters sent");
            Lock(them); jump = 0; last = Pose(them); for(var i = 0; i < 500; i++) { Pulled(1); var now = Pose(them); jump = MathF.Max(jump, Far(now, last)); last = now; }
            Is(Far(last, neutral) < 1e-4f, $"{what}: unlocked, back as they were", Far(last, neutral)); Is(jump < .075f, $"{what}: unlocked, no snap", jump);
            Is(((IDictionary)Get(me, "forkPulled")).Count == 0, "...and nothing goes on with them");
            Set(me, "forkLocks", Array.CreateInstance(P.GetNestedType("BodyLock", All)!, 0));
        }

        // a pair locks you: you're locked, you say so too, you can undo it - and not if nobody moves you or they may not touch you
        var remotes = (IDictionary)Get(me, "remotes"); var remote = Make("RemotePlayer"); Set(remote, "Uid", "PAIR"); Set(remote, "Owner", them.Address); remotes["PAIR"] = remote;
        var mine = (string)Call("MyIdent")!;
        if(mine.Length > 0) {
            Still(); Pulled(3); var before = Pose(you);
            var numbers = new byte[51]; numbers[4 * 3 * 2] = 200;   // (the neck, bent ahead)
            var receive = P.GetMethod("ReceiveForkLocks", All)!;
            void Says(int number, string put) => receive.Invoke(null, new[] { Get(remote, "Extras"), Sgx($",\"sgx\":{{\"lk\":[[\"{mine}\",{number},\"{put}\"]]}}") });
            foreach(var (may, touch) in new[] { (false, true), (true, false) }) { Set(fork, "MoveMe", may); TouchFor(touch); Says(50, Convert.ToBase64String(numbers)); LocksNow(); Is(LockOf(you) == null, "not locked by a pair who may not"); }
            Set(fork, "MoveMe", true); TouchFor(true); LocksNow();
            Is(LockOf(you) is { } on && (bool)Of_(on, "On") && (bool)Of_(on, "Mine"), "a pair locks you, and you say so too");
            Pulled(200); Is(Vector3.Distance(Pose(you)[Of("j_kao")], before[Of("j_kao")]) > .005f, "...as they've put you", Vector3.Distance(Pose(you)[Of("j_kao")], before[Of("j_kao")]));
            Is(((string)Call("ForkState")!).Contains("\"lk\":[[\"" + mine), "...in what you send");
            Lock(you); LocksNow(); LocksNow(); Is(LockOf(you) is { } off && !(bool)Of_(off, "On") && (int)Of_(off, "Number") > 50, "undone by you, though they still say it");
            Pulled(400); Is(Far(Pose(you), before) < 1e-4f, "...and as you were", Far(Pose(you), before));
            Says(60 + (int)Of_(LockOf(you)!, "Number"), Convert.ToBase64String(numbers)); LocksNow(); Is((bool)Of_(LockOf(you)!, "On"), "locked again by them");
            Says(70 + (int)Of_(LockOf(you)!, "Number"), ""); LocksNow(); Is(!(bool)Of_(LockOf(you)!, "On"), "undone by them");
            foreach(var bad in new[] { "[1,2,3]", "[[\"x\",1e30,\"\"]]", "[[\"x\",5,\"AAAA\"]]", "[[\"x\",-5,\"\"]]", "[[5,5,5]]", "7", "[[\"x\",5,\"" + new string('A', 400) + "\"]]" }) { receive.Invoke(null, new[] { Get(remote, "Extras"), Sgx(",\"sgx\":{\"lk\":" + bad + "}") }); Is(((Array)Get(Get(remote, "Extras"), "Locks")).Length == 0, "nonsense locks nobody: " + bad[..Math.Min(20, bad.Length)]); }
        } else Console.WriteLine("        (no name of your own on the bench: a pair's lock isn't looked at)");
        remotes.Clear(); Set(me, "forkLocks", Array.CreateInstance(P.GetNestedType("BodyLock", All)!, 0)); ((IDictionary)Get(me, "forkPulled")).Clear(); Pulled(5);
    }

    private object MarkMade(bool red, bool lips, int vertex) { var m = Make("SkinMark"); Set(m, "Red", red); Set(m, "Lips", lips); Set(m, "Path", new[] { vertex }); Set(m, "Who", them.Address); return m; }

    private void Prints() {
        Stands(you, Vector3.Zero, 0); Stands(them, new(0, 0, .46f), 180); Hands[0] = Hands[1] = null; Still();
        var shape = P.GetMethod("MarkShape", All)!;
        var skin = ((IList)Get(them.Cloud, "Vertices")).Cast<object>().Select(v => (Vector3)Get(v, "Rest")).ToArray();
        float Off(Vector3 p) => skin.Min(s => Vector3.Distance(s, p));
        foreach(var (what, red, lips, least) in new[] { ("slapped red", true, false, 40), ("lipstick", false, true, 60), ("a bite", false, false, 12) }) {
            var most = 0f; int fewest = 999;
            foreach(var spot in new Vector3[] { new(0, 1.3f, .13f), new(-.12f, 1.02f, .05f), new(-.10f, .70f, .06f), new(-.06f, 1.58f, .08f) }) {
                var mark = MarkMade(red, lips, Spot(them, (p, _) => Vector3.Distance(p, spot)));
                var dabs = ((Array)shape.Invoke(null, new[] { mark, them.Cloud })!).Cast<Array>().SelectMany(l => l.Cast<object>()).ToArray();
                fewest = Math.Min(fewest, dabs.Length);
                foreach(var dab in dabs) most = MathF.Max(most, Off((Vector3)Get(Of_(dab, "Own"), "Rest")));
            }
            Is(fewest >= least * .7f, $"{what}: there's enough of it", fewest); Is(most < .03f, $"{what}: on the skin", most);
            Console.WriteLine($"        {what}: {fewest} dabs at least");
        }

        // a bite, harder and harder: nothing, then blood - down, and more of it
        var on = MarkMade(false, false, Spot(them, (p, _) => Vector3.Distance(p, new(0, 1.3f, .13f)))); shape.Invoke(null, new[] { on, them.Cloud });
        var bleeds = P.GetMethod("ForkBleeds", All)!; var of = P.GetMethods(All).First(m => m.Name == "BodyFor" && m.GetParameters().Length == 1).Invoke(me, new object[] { them.Address });
        float Lowest() => ((Array)Get(on, "Trickles")).Cast<Array>().SelectMany(l => l.Cast<object>()).Select(d => ((Vector3)Get(Of_(d, "Own"), "Rest")).Y).DefaultIfEmpty(9).Min();
        void Bites(float hard, float holds) { Set(on, "Hard", hard); bleeds.Invoke(me, new[] { on, of, Pointer.Box((void*)them.Pose, typeof(FFXIVClientStructs.Havok.Animation.Rig.hkaPose*)), them.Cloud, holds, 5.0 }); }
        Bites(.6f, .65f); Is(!(bool)Get(on, "Bled"), "as hard as that skin takes: no blood");
        Bites(.95f, 1f); Is(!(bool)Get(on, "Bled"), "skin that's set to take anything: no blood");
        Bites(.70f, .65f); var little = Lowest(); Is((bool)Get(on, "Bled") && little < 1.28f, "harder: it bleeds, down the skin", little);
        Bites(1f, .65f); var much = Lowest(); Is(much < little - .02f, "harder still: more of it", little - much);
        Console.WriteLine($"        a bite: it runs {(1.3f - little) * 100:0} cm down where the skin has only just given, {(1.3f - much) * 100:0} cm at its hardest");

        // slapped: nothing at first, red after enough, and one spot's one mark
        Set(fork, "MarksOnMe", true); Set(me, "forkMarks", Array.CreateInstance(P.GetNestedType("SkinMark", All)!, 0)); ((IList)Get(me, "slapSpots")).Clear();
        var at = P.GetMethod("ForkSlapAt", All)!; int first = 0; float reddest = 0;
        for(var i = 1; i <= 20; i++) { at.Invoke(me, new object[] { them.Address, new Vector3(.02f * (i % 2), 1.0f, -.12f) }); var marks = (Array)Get(me, "forkMarks"); if(marks.Length > 0) { if(first == 0) first = i; reddest = (float)Get(marks.GetValue(0)!, "Hard"); Is(marks.Length == 1 && (bool)Get(marks.GetValue(0)!, "Red"), "one spot, one mark", marks.Length); } }
        Is(first is >= 5 and <= 7, "red after about six slaps", first); Is(reddest > .95f, "at its reddest by twenty", reddest);
        Is(!((string)Call("ForkState")!).Contains("\"m\":"), "slaps aren't sent");
        Set(me, "forkMarks", Array.CreateInstance(P.GetNestedType("SkinMark", All)!, 0)); ((IList)Get(me, "slapSpots")).Clear();

        // whose blood: whoever's skin it is
        var blood = P.GetMethod("ForkBloodOf", All)!; Vector3 Blood(Someone who) { var t = blood.Invoke(me, new object[] { who.Address })!; return (Vector3)t.GetType().GetField("Item1")!.GetValue(t)!; }
        Set(fork, "MarkColour", new Vector3(.1f, .2f, .9f)); Set(fork, "SkinHolds", .4f);
        var usual = (Vector3)Its("ForkSettings")!.GetField("Blood", All)!.GetValue(null)!;
        Is(Blood(you) == new Vector3(.1f, .2f, .9f) && Blood(them) == usual, "your colour's on you, not on them");
        var remotes = (IDictionary)Get(me, "remotes"); var remote = Make("RemotePlayer"); Set(remote, "Uid", "PAIR"); Set(remote, "Owner", them.Address); remotes["PAIR"] = remote;
        P.GetMethod("ReceiveFork", All)!.Invoke(me, new[] { remote, System.Text.Json.JsonDocument.Parse("{\"x\":1" + (string)Call("ForkState")! + "}").RootElement });
        Is(Vector3.Distance(Blood(them), new(.1f, .2f, .9f)) < .005f && MathF.Abs((float)Get(Get(remote, "Extras"), "SkinHolds") - .4f) < .001f, "a pair's colour, as they've set it, is on them");
        remotes.Clear(); Set(fork, "MarkColour", usual); Set(fork, "SkinHolds", .65f);

        // a settings file from 1.2.0: the arms put back, once
        var old = Activator.CreateInstance(Its("ForkSettings")!)!; Is((float)Get(old, "ArmStretch") == 0, "arms don't stretch as it comes");
        Set(old, "ArmStretch", .5f); var tidy = old.GetType().GetMethod("Tidy", All)!; tidy.Invoke(old, null); Is((float)Get(old, "ArmStretch") == 0, "1.2.0's stretch taken off");
        Set(old, "ArmStretch", .5f); tidy.Invoke(old, null); Is((float)Get(old, "ArmStretch") == .5f, "...and yours left alone after");
    }
}
