using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Aftertouch.Render;

namespace GrabbySlappy;

/// <summary>What this fork keeps in the settings (Settings.Fork).</summary>
public sealed class ForkSettings {
    public int FeetKey, BiteKey, ScratchKey, BendKey;       // held: the mouse is the feet's, the teeth's, the nails'; with the wheel: bent over. 0 = not set
    public int LockKey;                                     // pressed: whoever you hold (or your target, or you) stays as they are
    public int GrabKey, PickKey;                            // held: the hands take along what they hold; pressed: whose body the mouse takes
    public bool FeetStay = true;                            // a foot let go of stays where it was put
    public float FootSpot = 0.6f;                           // which bit of the sole goes there: 0 the heel, 1 the ball of the foot
    public float StompStrength = 1f;
    public float BendTo = 80f, BendCurl = 0.3f, BendKnees = 0.12f, BendLookUp = 0.35f;
    public float BreathDepth = 0.55f, BreathRate = 24f, BreathRecovery = 45f;
    public bool BreathSound = true;
    public bool MarksShown = true, MarksOnMe = true;
    public float MarkMinutes = 10f, MarkStrength = 0.85f;
    public Vector3 MarkColour = Blood;                      // your own blood: every mark on you, whoever leaves it
    public float SkinHolds = 0.65f;                         // how hard a bite your skin takes before it bleeds. 1: any
    public bool SlapsRedden = true;
    public float RedAfter = 6f, RedStrength = 0.5f;         // so many slaps on one spot, close together; how red it gets
    public int LipMarks;                                    // your kisses leave: 0 the lipstick you wear, 1 LipColour, 2 nothing
    public Vector3 LipColour = new(0.70f, 0.10f, 0.20f);
    public float BiteOpen = 0.75f;
    public bool GripHorns = true;                           // a hand on a horn closes round it
    public bool FreeReach = true;                           // your hands go anywhere and stay there, whatever an arm would have to say
    public float ArmStretch;                                // ...and get this much longer for it (0: not at all, 0.5: half as long again)
    public bool ExactSpot = true;                           // a hand goes to the very spot under the mouse, not to the nearest of the skin's points
    public bool HoldHead = true;                            // hair on a head: the head's held through it - no lock of it pulled
    public int PickWho;                                     // whose body the mouse takes: Plugin.PickAnyone, PickThem, PickMe
    public bool WheelTurns = true;                          // the grab key and the wheel: a hand that's resting turns
    public bool KeepTweak;                                  // a hand moved by hand: the next grab starts so too
    public bool GrabStays = true;                           // the button let go of, the hand keeps hold of what it's pulling
    public float GrabWeight = 0.35f;                        // how heavy what you pull is: 0 at once after the hand, 1 dragging behind
    public float GrabLoose = 0.5f;                          // how loosely a body hangs together: 0 stiff, 1 floppy
    public bool GrabWalks = true;                           // whoever you've grabbed walks along with you, in step, once they've said yes (their Leash permission)
    public bool MoveMe = true;                              // pairs' grabs move you
    public List<string> Commands = new();                   // (your own command buttons: QuickKeys.cs)

    public int Made;                                        // (what these were last put right for: Tidy)

    internal const float StretchMost = 2f;
    internal static readonly Vector3 Blood = new(0.62f, 0.09f, 0.11f);

    /// <summary>Read from a file anyone can write in: everything back within what's possible.</summary>
    internal ForkSettings Tidy() {
        static float In(float v, float least, float most, float usual) => float.IsFinite(v) ? Math.Clamp(v, least, most) : usual;
        // (1.2.0 had arms stretching by half as it came: nobody had asked for that)
        if(Made < 130) { ArmStretch = 0f; Made = 130; }
        FootSpot = In(FootSpot, 0, 1, 0.6f);
        StompStrength = In(StompStrength, 0, 2, 1);
        BendTo = In(BendTo, 5, 110, 80); BendCurl = In(BendCurl, 0, 1, 0.3f); BendKnees = In(BendKnees, 0, 1, 0.12f); BendLookUp = In(BendLookUp, 0, 1, 0.35f);
        BreathDepth = In(BreathDepth, 0, 1, 0.55f); BreathRate = In(BreathRate, 6, 70, 24); BreathRecovery = In(BreathRecovery, 5, 180, 45);
        MarkMinutes = In(MarkMinutes, 0.5f, 120, 10); MarkStrength = In(MarkStrength, 0.1f, 1, 0.85f);
        MarkColour = new(In(MarkColour.X, 0, 1, 0.62f), In(MarkColour.Y, 0, 1, 0.09f), In(MarkColour.Z, 0, 1, 0.11f));
        SkinHolds = In(SkinHolds, 0.25f, 1, 0.65f);
        RedAfter = In(RedAfter, 2, 30, 6); RedStrength = In(RedStrength, 0.1f, 1, 0.5f);
        LipMarks = Math.Clamp(LipMarks, 0, 2);
        LipColour = new(In(LipColour.X, 0, 1, 0.70f), In(LipColour.Y, 0, 1, 0.10f), In(LipColour.Z, 0, 1, 0.20f));
        BiteOpen = In(BiteOpen, 0.2f, 1, 0.75f);
        ArmStretch = In(ArmStretch, 0, StretchMost, 0);
        GrabWeight = In(GrabWeight, 0, 1, 0.35f); GrabLoose = In(GrabLoose, 0, 1, 0.5f);
        PickWho = Math.Clamp(PickWho, Plugin.PickAnyone, Plugin.PickMe);
        Commands ??= new();
        Commands.RemoveAll(c => string.IsNullOrWhiteSpace(c) || !c.StartsWith('/'));
        return this;
    }
}

// What the fork adds to a body, yours and your pairs': the feet put somewhere, bent over, breathing, nails, marks. Posed in ForkBody.cs and
// ForkFeet.cs. Sent as one thing of its own in the state ("sgx"): a client without the fork doesn't know it and leaves it be.
public sealed partial class Plugin {
    /// <summary>Where a foot is wanted. Who: whose skin (0: the floor, a wall - At and Normal, world).</summary>
    private sealed record FootPlant(nint Who, int Vertex, Vector3 At, Vector3 Normal, float Yaw, float Press, float Spot);
    /// <summary>The same as a pair says it. To: whose skin, by their character's hash (empty: the floor, Off from where the pair stands).</summary>
    private sealed record FootSaid(string To, int Vertex, Vector3 Off, Vector3 Normal, float Yaw, float Press, float Spot);

    private sealed class BodyExtras {
        public float Over, Side, Twist, Curl = 0.3f, Knees, LookUp, Depth, Rate = 14f;
        public readonly FootPlant?[] Feet = new FootPlant?[2];
        public readonly FootSaid?[] Said = new FootSaid?[2];
        public readonly double[] StompAt = { -100, -100 };          // (when each last started coming down: clock)
        public readonly int[] Stomps = new int[2];                  // (how many: what's sent)
        public double PickAt = -100;
        public int Picks, Claws;                                    // (Claws: 1 the left hand's nails, 2 the right's)
        public bool MarksOff, Heard;                                // (no marks on them; Heard: they have the fork)
        public float Arms = -1f;                                    // (a pair's: their arms go anywhere, this much longer for it. Below 0: they don't - ForkHands.cs)
        public readonly HandTweak[] Tweaks = new HandTweak[2];      // (a pair's: their hands, as they've moved them)
        public readonly SkinPlace[] Places = new SkinPlace[2];      // (...and where exactly they've put them)
        public readonly Vector3?[] Pulls = new Vector3?[2];         // (...and where each pulls what it holds: from their feet, as they're turned)
        public bool NotMoved;                                       // (nobody's grab moves them)
        public int PullWalks, Version;                              // (...which of those walk that one along; which version of the fork: 2 can be walked so)
        public Vector3 Blood = ForkSettings.Blood;                  // (a pair's: the colour of theirs, and how hard a bite their skin takes)
        public float SkinHolds = .65f;
        public LockSaid[] Locks = Array.Empty<LockSaid>();          // (...and who they say is locked in place)
        public bool Any => Over != 0 || Side != 0 || Twist != 0 || Depth > 0 || Feet[0] != null || Feet[1] != null;
        public void Still() { Over = Side = Twist = Depth = 0; Feet[0] = Feet[1] = null; Said[0] = Said[1] = null; Claws = 0; Arms = -1f; Tweaks[0] = Tweaks[1] = default; Places[0] = Places[1] = default; Pulls[0] = Pulls[1] = null; NotMoved = false; PullWalks = Version = 0; Locks = Array.Empty<LockSaid>(); }
    }

    private readonly BodyExtras forkMine = new();
    private ForkSettings Fork => mainConfig.Fork;

    // ---------------------------------------------------------------- sent, received

    private const int ForkMarksSent = 6;             // (your newest: how many go along)
    private const double ForkMarkSentFor = 90;       // (s: long enough for everyone near to have heard of it)
    private const int ForkNailsSentMost = 1100;      // (letters: a state has room for 7,900, all of it together)
    private (int Arms, string Text) forkStill = (-2, string.Empty);   // (by how far your arms go)

    private string ForkState() {
        var m = forkMine;
        // (nothing going on: said as it always is, not put together anew - it's asked for some 30 times a second)
        if(!m.Any && m.Picks == 0 && m.Claws == 0 && m.Stomps[0] + m.Stomps[1] == 0 && Fork.MarksOnMe && Fork.MoveMe && forkMarks.Length == 0 && forkLocks.Length == 0 && Fork.MarkColour == ForkSettings.Blood && Fork.SkinHolds == .65f && !Said(handsOwn[0]) && !Said(handsOwn[1])) {
            var arms = Fork.FreeReach ? (int)MathF.Round(Fork.ArmStretch * 100f) : -1;
            if(forkStill.Arms != arms) forkStill = (arms, arms < 0 ? ",\"sgx\":{\"v\":2}" : $",\"sgx\":{{\"v\":2,\"hr\":{arms}}}");
            return forkStill.Text;
        }
        static bool Said(HandHold? hold) => hold != null && (hold.Tweak.Any || hold.Place.On || hold.Pull != null);
        var text = new StringBuilder(",\"sgx\":{\"v\":2");
        if(m.Over != 0 || m.Side != 0 || m.Twist != 0 || m.Picks > 0)
            text.Append(FormattableString.Invariant($",\"b\":[{m.Over:0.#},{m.Side:0.#},{m.Twist:0.#},{m.Curl:0.##},{m.Knees:0.##},{m.LookUp:0.##}]"));
        if(m.Depth > 0.005f) text.Append(FormattableString.Invariant($",\"r\":[{m.Depth:0.##},{m.Rate:0.#}]"));
        if(m.Picks > 0) text.Append(",\"p\":").Append(m.Picks);
        if(m.Stomps[0] + m.Stomps[1] > 0) text.Append(",\"s\":[").Append(m.Stomps[0]).Append(',').Append(m.Stomps[1]).Append(']');
        if(m.Claws != 0) text.Append(",\"c\":").Append(m.Claws);
        if(!Fork.MarksOnMe) text.Append(",\"mo\":1");
        if(Fork.MarkColour != ForkSettings.Blood) text.Append(",\"mc\":").Append((int)EffectSprite.Colour(Fork.MarkColour));
        if(Fork.SkinHolds != .65f) text.Append(",\"sk\":").Append((int)MathF.Round(Fork.SkinHolds * 100f));
        var feet = 0;
        var stands = SelfActor() is { } me && Root(me.Address, out var at, out _, out _) ? at : (Vector3?)null;
        for(var side = 0; side < 2; side++) {
            if(m.Feet[side] is not { } foot) continue;
            string one;
            if(foot.Who == 0) {
                if(stands is not { } from) continue;
                var off = foot.At - from;
                one = FormattableString.Invariant($"[{side},\"\",{off.X:0.###},{off.Y:0.###},{off.Z:0.###},{foot.Normal.X:0.##},{foot.Normal.Y:0.##},{foot.Normal.Z:0.##},{foot.Yaw:0},{foot.Press:0.##},{foot.Spot:0.##}]");
            } else {
                if(IdentOf(foot.Who) is not { Length: > 0 } ident) continue;   // (an NPC: not theirs to see, as with grabs)
                one = FormattableString.Invariant($"[{side},\"{ident}\",{foot.Vertex},{foot.Yaw:0},{foot.Press:0.##},{foot.Spot:0.##}]");
            }
            text.Append(feet++ == 0 ? ",\"f\":[" : ",").Append(one);
        }
        if(feet > 0) text.Append(']');
        ForkHandsState(text);
        ForkPullsState(text);
        ForkLocksState(text);
        ForkMarksState(text);
        return text.Append('}').ToString();
    }

    private void ReceiveFork(RemotePlayer remote, JsonElement d) {
        var to = remote.Extras;
        if(!d.TryGetProperty("sgx", out var x) || x.ValueKind != JsonValueKind.Object) { to.Still(); to.Heard = to.MarksOff = false; return; }
        static float At(JsonElement list, int i, float least, float most, float otherwise = 0) =>
            i < list.GetArrayLength() && list[i].ValueKind == JsonValueKind.Number && list[i].NumSingle(out var v) && float.IsFinite(v) ? Math.Clamp(v, least, most) : otherwise;
        static bool List(JsonElement from, string name, int least, out JsonElement list) => from.TryGetProperty(name, out list) && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() >= least;
        var first = !to.Heard;
        to.Heard = true;
        if(List(x, "b", 6, out var b))
            (to.Over, to.Side, to.Twist, to.Curl, to.Knees, to.LookUp) = (At(b, 0, -30, 110), At(b, 1, -45, 45), At(b, 2, -60, 60), At(b, 3, 0, 1, 0.3f), At(b, 4, 0, 1), At(b, 5, 0, 1));
        else to.Over = to.Side = to.Twist = 0;
        if(List(x, "r", 2, out var r)) (to.Depth, to.Rate) = (At(r, 0, 0, 1), At(r, 1, 6, 70, 14)); else to.Depth = 0;
        var now = clock.Elapsed.TotalSeconds;
        // (counted: one more than before is a new one. The first we hear of them: whatever they've done already is over)
        var picks = Int(x, "p", 0);
        if(!first && picks > to.Picks) to.PickAt = now;
        to.Picks = picks;
        for(var side = 0; side < 2; side++) {
            var stomps = List(x, "s", 2, out var s) && s[side].ValueKind == JsonValueKind.Number && s[side].NumInt32(out var n) ? n : 0;
            if(!first && stomps > to.Stomps[side] && now - to.StompAt[side] > 0.15) to.StompAt[side] = now;
            to.Stomps[side] = stomps;
        }
        to.Claws = Int(x, "c", 0) & 3;
        to.MarksOff = Int(x, "mo", 0) == 1;
        ReceiveForkHands(to, x);
        ReceiveForkPulls(to, x);
        ReceiveForkLocks(to, x);
        to.Blood = ColourOf(Int(x, "mc", -1)) ?? ForkSettings.Blood;
        to.SkinHolds = Math.Clamp(Int(x, "sk", 65), 25, 100) / 100f;
        FootSaid? left = null, right = null;
        if(List(x, "f", 1, out var f)) foreach(var one in f.EnumerateArray()) {
            if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() < 6 || !one[0].NumInt32(out var side) || side is not (0 or 1) || one[1].ValueKind != JsonValueKind.String) continue;
            var ident = one[1].GetString() ?? string.Empty;
            FootSaid? said = null;
            if(ident.Length == 0 && one.GetArrayLength() >= 11)
                said = new(ident, -1, new(At(one, 2, -3, 3), At(one, 3, -3, 3), At(one, 4, -3, 3)), BodyMath.Unit(new(At(one, 5, -1, 1), At(one, 6, -1, 1), At(one, 7, -1, 1)), Vector3.UnitY), At(one, 8, -180, 180), At(one, 9, 0, 1), At(one, 10, 0, 1));
            else if(ident.Length is > 0 and <= 96 && one[2].NumInt32(out var vertex) && vertex is >= 0 and < 1000000)
                said = new(ident, vertex, default, Vector3.UnitY, At(one, 3, -180, 180), At(one, 4, 0, 1), At(one, 5, 0, 1));
            if(side == 0) left = said; else right = said;
        }
        // (the same as before: the same one kept - a new one is a new place, glided to)
        if(left != to.Said[0]) { to.Said[0] = left; to.Feet[0] = null; }
        if(right != to.Said[1]) { to.Said[1] = right; to.Feet[1] = null; }
        ReceiveForkMarks(remote, x);
    }

    // ---------------------------------------------------------------- who may

    // (never on these: the fork's feet, teeth and nails stay off them)
    private static readonly string[] ForkNotOn = { "iv_ochinko", "iv_funyachin", "iv_kintama", "iv_tama", "iv_kougan", "iv_omanko", "iv_inshin", "iv_kuritto", "iv_koumon" };

    /// <summary>A foot, a bite or nails may go on this one from you: as a grab may - pairs who take your touch, NPCs, your own copies.
    /// No Lalafell or child, whoever's side, nobody passed out.</summary>
    private bool ForkMay(nint who) {
        if(who == 0 || !ObjectAlive(who) || HiddenForClone(who) || IsMinion(who) || LalaGuard(who) || PassedOut(who)) return false;
        if(SelfActor() is { } me && me.Address == who) return true;
        if(TouchRefused(who)) return false;
        return !IsPlayer(who) || LocalOne(who) || StrangersTest || Client.IsGPosing || IsPair(who);
    }

    private bool ForkSkinOk(nint who, int vertex) {
        if(!skins.TryGetValue(who, out var cloud) || !cloud.Done || (uint)vertex >= cloud.Vertices.Count) return false;
        return ForkSkinOk(cloud, cloud.Vertices[vertex]);
    }

    private static bool ForkSkinOk(SkinCloud cloud, SkinVertex v) {
        if(v.Kind is ZoneKind.Penis or ZoneKind.Balls) return false;
        for(var k = 0; k < v.Bones.Length && k < v.Weights.Length; k++) {
            if(v.Weights[k] < 0.15f || (uint)v.Bones[k] >= cloud.BoneNames.Count) continue;
            foreach(var name in ForkNotOn) if(cloud.BoneNames[v.Bones[k]].Contains(name, StringComparison.Ordinal)) return false;
        }
        return true;
    }

    /// <summary>What a pair does to someone, on your screen: on you only if you take their touch, on another pair only if that one takes theirs.</summary>
    private bool ForkTheirsMay(RemotePlayer remote, nint whom) {
        if(whom == 0 || remote.Owner == 0 || !ObjectAlive(whom) || LalaGuard(whom) || DrawnLalafell(remote.Owner) || PassedOut(whom)) return false;
        if(Objects.LocalPlayer is { } self && self.Address == whom) return PairTouchAllowed(remote.Uid);
        if(whom == remote.Owner) return true;
        return RemoteFor(whom) is { } other && IdentOf(remote.Owner) is { Length: > 0 } from && !other.Refuses(from);
    }

    // ---------------------------------------------------------------- every frame (UI)

    private bool forkWasGposing;

    private void UpdateFork() {
        if(Objects.LocalPlayer is not { } self) { ForkStop(true); return; }
        if(forkWasGposing != Client.IsGPosing) { forkWasGposing = Client.IsGPosing; ForkFeetOff(); }   // (another actor altogether: the feet stay with the one going)
        if(InPvPMatch) { ForkStop(true); return; }
        UpdateQuickLatches();
        UpdateForkBend();
        UpdateForkBreath();
        UpdateForkFeet();
        UpdateForkGrab();
        UpdateForkGrabWalk();
        UpdateForkLocks();
        UpdateForkPickKey();
        UpdateForkScratch();
        UpdateForkMarks();
        foreach(var remote in remotes.Values)
            for(var side = 0; side < 2; side++) {
                if(remote.Hands[side] is not { } theirs) continue;
                theirs.Tweak = remote.Extras.Tweaks[side];
                if(theirs.Place != remote.Extras.Places[side]) (theirs.Place, theirs.AnchorWheel) = (remote.Extras.Places[side], float.NaN);   // (lands again there, gliding over)
            }
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0) continue;
            for(var side = 0; side < 2; side++) {
                if(remote.Extras.Said[side] is not { } said) { remote.Extras.Feet[side] = null; continue; }
                var had = remote.Extras.Feet[side];
                if(said.To.Length == 0) {
                    if(had == null && Root(remote.Owner, out var from, out _, out _)) remote.Extras.Feet[side] = new(0, -1, from + said.Off, said.Normal, said.Yaw, said.Press, said.Spot);
                    continue;
                }
                var whom = said.To == MyIdent() ? self.Address : byIdent.TryGetValue(said.To, out var found) ? found : 0;
                if(whom == remote.Owner || !ForkTheirsMay(remote, whom) || !ForkSkinOk(whom, said.Vertex)) { remote.Extras.Feet[side] = null; continue; }
                if(had?.Who != whom) remote.Extras.Feet[side] = new(whom, said.Vertex, default, Vector3.UnitY, said.Yaw, said.Press, said.Spot);
            }
        }
    }

    /// <summary>Let go of everything (all: the plugin off, logged out): the feet down, upright again. Breathing goes on unless it's all.</summary>
    private void ForkStop(bool all) {
        ForkFeetOff();
        ForkPullsOff();
        ForkLocksOff(all);
        forkMine.Over = forkMine.Side = forkMine.Twist = 0;
        if(!all) return;
        forkMine.Depth = 0;
        forkBreathing = false; forkCatchAt = -1;
        forkMouse = ForkMouse.Hands;
        quickLatched.Clear();
    }

    /// <summary>(The bone update) one of the fork's steps: failing, it's the fork that stops - not everything else with it.</summary>
    private void ForkStep(string name, Action step) {
        if(forkBroken.Contains(name)) return;
        try { step(); }
        catch(Exception ex) {
            forkBroken.Add(name);
            Log.Error(ex, $"Steppy & Grabby: {name} failed, and is off until the plugin's loaded again.");
        }
    }
    private readonly HashSet<string> forkBroken = new();
    private Action? forkBodiesStep, forkGrabsStep, forkFeetStep, forkClawsStep, forkJawsStep, forkMarksStep;   // (made once: Plugin.cs)
}
