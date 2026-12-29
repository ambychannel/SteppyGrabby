using System;
using System.Collections;
using System.Linq;
using System.Numerics;

// Walked along by a grab: who may, what's said, and a body that bends without being slid off its spot. (The walking itself is the original's - the game's.)
unsafe sealed partial class Tests {
    private void Walked() {
        Stands(you, Vector3.Zero, 0); Stands(them, new(0, 0, .46f), 180); Hands[0] = Hands[1] = null; ((IDictionary)Get(me, "forkPulled")).Clear(); Still(); Pulled(5);
        var remotes = (IDictionary)Get(me, "remotes"); var remote = Make("RemotePlayer"); Set(remote, "Uid", "PAIR"); Set(remote, "Owner", them.Address); remotes["PAIR"] = remote;
        var extras = Get(remote, "Extras"); object? Ask(string name, params object?[] with) => Call(name, with);
        Set(settings, "LeadByHand", true); Set(settings, "Enabled", true); Set(fork, "GrabWalks", true); TouchFor(true); Set(fork, "MoveMe", true);

        // yours on them: only once they take it, know how, and may be moved
        Is(Takes(them, new(0, 1.66f, -.07f), 1), "a head, to be walked by");
        foreach(var (ok, no, still, version, walks) in new[] { (true, false, false, 2, true), (false, false, false, 2, false), (true, true, false, 2, false), (true, false, true, 2, false), (true, false, false, 1, false) }) {
            Set(remote, "LeashAcceptsMe", ok); Set(remote, "LeashDeniesMe", no); Set(extras, "NotMoved", still); Set(extras, "Version", version);
            Is((bool)Ask("GrabWalkAgreed", remote)! == walks, $"walked along: accepts {ok}, denies {no}, not to be moved {still}, version {version}");
        }
        Set(remote, "LeashAcceptsMe", true); Set(remote, "LeashDeniesMe", false); Set(extras, "NotMoved", false); Set(extras, "Version", 2);
        Is(((string)Call("ForkState")!).Contains("\"gw\":2") && ((string)Call("ForkState")!).Contains("{\"v\":2"), "said: that hand walks them");
        Set(fork, "GrabWalks", false); Is(!(bool)Ask("GrabWalkAgreed", remote)! && !((string)Call("ForkState")!).Contains("\"gw\""), "switched off: as it was"); Set(fork, "GrabWalks", true);

        // they bend after the hand, and aren't slid off their spot
        var hips = Theirs("j_kosi"); var from = HeldNow(1); var led = new System.Collections.Generic.HashSet<nint> { them.Address };
        Vector3 Went(bool walked) {
            Set(me, "grabLedNow", walked ? led : new System.Collections.Generic.HashSet<nint>());
            ((IDictionary)Get(me, "forkPulled")).Clear();
            for(var i = 0; i < 200; i++) { Pull(1, from + new Vector3(0, -.05f, -.45f) * Math.Clamp(i / 60f, 0, 1)); Pulled(1); }
            return Theirs("j_kosi") - hips;
        }
        var slid = Went(false); var kept = Went(true); var head = Vector3.Distance(HeldNow(1), from);
        Is(MathF.Abs(kept.X) + MathF.Abs(kept.Z) < .5f * (MathF.Abs(slid.X) + MathF.Abs(slid.Z)), "walked along, they aren't slid off their spot", MathF.Abs(kept.Z)); Is(head > .15f, "...but they bend after it", head);
        Console.WriteLine($"        pulled 45 cm: drawn along {slid.Length() * 100:0} cm at the hips as it was, {kept.Length() * 100:0} when they walk; what's held {head * 100:0} cm");
        Hands[1] = null; Set(me, "grabLedNow", new System.Collections.Generic.HashSet<nint>()); Pulled(400);

        // theirs on you: asked, taken once you've said yes - and not when you've said nobody moves you, or slipped off
        var hold = Make("HandHold"); Set(hold, "Side", 1); Set(hold, "Actor", you.Address); Set(hold, "Zone", Its("ZoneDef")!.GetField("SkinZone", All)!.GetValue(null)); Set(hold, "Weight", 1f);
        ((Array)Get(remote, "Hands")).SetValue(hold, 1); ((Array)Get(extras, "Pulls")).SetValue(new Vector3(0, 1.5f, .5f), 1); Set(extras, "PullWalks", 2);
        var once = Get(me, "leashOnce"); var add = once.GetType().GetMethod("Add")!; var clear = once.GetType().GetMethod("Clear")!; clear.Invoke(once, null);
        Is((bool)Ask("GrabWalkAsks", remote, you.Address)! && !(bool)Ask("GrabWalksMe", remote)!, "a pair's grab asks before it walks you");
        add.Invoke(once, new object[] { "PAIR" }); Is((bool)Ask("GrabWalksMe", remote)! && (bool)Ask("GrabWalkAgreed", remote)! && !(bool)Ask("GrabWalkAsks", remote, you.Address)!, "said yes: it does");
        Set(fork, "MoveMe", false); Is(!(bool)Ask("GrabWalksMe", remote)! && !(bool)Ask("GrabWalkAsks", remote, you.Address)!, "nobody moves you: it doesn't, and doesn't ask"); Set(fork, "MoveMe", true);
        TouchFor(false); Is(!(bool)Ask("GrabWalksMe", remote)!, "nor without their touch"); TouchFor(true);
        Is((bool)Ask("SlipLeashes")! && !(bool)Ask("GrabWalksMe", remote)!, "let go of everything: free of it, whatever they still say");
        Is(!(bool)Ask("GrabWalkAsks", remote, you.Address)! || Get(me, "leashDenied") is IDictionary { Count: > 0 }, "...and not asked again right away");
        ((IDictionary)Get(me, "leashSlipped")).Clear(); ((IDictionary)Get(me, "leashDenied")).Clear(); clear.Invoke(once, null);
        Set(extras, "PullWalks", 0); add.Invoke(once, new object[] { "PAIR" }); Is(!(bool)Ask("GrabWalksMe", remote)!, "a plain grab walks nobody"); clear.Invoke(once, null);
        remotes.Clear(); ((IDictionary)Get(me, "forkPulled")).Clear(); Pulled(5);
    }
}
