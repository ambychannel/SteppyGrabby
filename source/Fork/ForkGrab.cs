using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Grab: a hand that takes hold of someone and takes what it holds along - a head, an arm, a leg, a shoulder, all of them. The mouse moves the hand (Grab
// mode with the grab key, or the grab-and-move key held; left button left hand, right button right hand), and the body goes after it as one would:
// BodyPull.cs. The button let go of, the hand stays and keeps hold: walk off and they come along, bent, then stepping after you.
//   - On whoever a hand of yours may go on (ForkState.cs, ForkMay), and never by their genitals (ForkSkinOk).
//   - Let go of: that button's quick click, any other grab with that hand, let go of everything - or it slips, pulled much too far.
//   - Only drawn: nobody's really moved. Pairs with the fork see it too, unless they've set it that nobody moves them.
public sealed partial class Plugin {
    /// <summary>What a hand that has hold of someone pulls it to. At: from its owner's feet, turned as they are, metres.</summary>
    private sealed class Pulling {
        public Vector3 At;
        public bool Going;                       // (its button's still down: the mouse has it)
        public Vector3 Plane, Way, From;         // (what the mouse moves it on, which way that faces, where on it the mouse took it up)
        public Vector3 AtStart;                  // (...and where it was then, world)
        public float Nearer;                     // (with the wheel: toward the eye)
        public float Far;                        // (s: pulled further than anything goes)
    }

    // ---------------------------------------------------------------- the mouse

    private readonly bool[] pullDown = new bool[2];
    private readonly double[] pullDownAt = new double[2];
    private readonly bool[] pullTook = new bool[2];             // (this press took hold: letting go of the button isn't letting go of them)
    private double pullMissedAt = -1;                           // (nothing there to take hold of: shown a moment)
    private const float PullClick = .2f;                        // (s: a press shorter than this lets go)

    private void ForkPullsOff(int side = -1) {
        for(var i = 0; i < 2; i++) if((side < 0 || side == i) && hands[i] is { Pull: not null } hold) { hold.Pull = null; hold.Releasing = true; }
    }

    /// <summary>(Interaction.cs) The mouse is Grab's this frame.</summary>
    private void UpdateForkGrabInput() {
        if(SelfActor() is not { } self || !CameraPosition(out var camera)) return;
        var viewport = ImGuiHelpers.MainViewport;
        ImGui.SetNextWindowPos(viewport.Pos);
        ImGui.SetNextWindowSize(viewport.Size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var open = ImGui.Begin("##SteppyGrabOverlay", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNav);
        ImGui.PopStyleVar();
        try {
            if(!open) return;
            var over = ImGui.IsWindowHovered();
            var io = ImGui.GetIO();
            var mouse = io.MousePos;
            var now = clock.Elapsed.TotalSeconds;
            var draw = ImGui.GetWindowDrawList();
            ForkGrabHover(mouse, camera, now, draw, over);
            for(var side = 0; side < 2; side++) {
                if(!handDown[side]) { if(pullDown[side]) ForkMouseLeaves(side, now); continue; }
                if(!pullDown[side]) {
                    if(!over || !handClicked[side]) continue;
                    // (a hand that has hold of something: that's taken up again, from anywhere - or, only clicked, let go of)
                    pullTook[side] = hands[side] is not { Pull: not null, Releasing: false };
                    if(pullTook[side] && !ForkTakes(self, side, mouse, camera)) { pullMissedAt = now; continue; }
                    (pullDown[side], pullDownAt[side]) = (true, now);
                    ForkMouseTakes(hands[side]!.Pull!, mouse);
                }
                if(hands[side] is not { Pull: { Going: true } pull, Releasing: false } hold) continue;
                pull.Nearer += io.MouseWheel * .03f;
                ForkMouseMoves(self.Address, hold, pull, mouse);
            }
            for(var side = 0; side < 2; side++) if(hands[side] is { Pull: not null, Releasing: false } hold) ForkGrabShown(draw, self.Address, hold);
            var any = hands[0] is { Pull: not null, Releasing: false } || hands[1] is { Pull: not null, Releasing: false };
            draw.AddCircle(mouse, 9f * UiScale, now - pullMissedAt < .35 ? 0xFF5050FFu : any ? 0xFF60D8FFu : 0x90FFFFFFu, 24, 2.5f);
            if(over && !handDown[0] && !handDown[1])
                PluginTip.Show("Grab", null, ("Left / right hand", "LMB / RMB"), ("Move them", "Hold + drag"), ("Nearer, further", "Hold + scroll"), any ? ("Let go", "Click") : ("Keep hold", Fork.GrabStays ? "Let go of the button" : "Hand lock"));
        } finally { ImGui.End(); }
    }

    /// <summary>(UI) that hand takes hold of whoever's under the mouse, right there.</summary>
    private bool ForkTakes(IGameObject self, int side, Vector2 mouse, Vector3 camera) {
        FindTargets();
        pickActors.RemoveAll(who => !ForkMay(who));
        if(pickActors.Count == 0) return false;
        pickWhole = true;
        bool found; nint who; int vertex, handSide; ZoneKind kind;
        try { found = MeshPick(mouse, camera, pickActors, out who, out kind, out handSide, out vertex, side); }
        finally { pickWhole = false; }
        if(found) vertex = ForkWrist(who, kind, handSide, vertex);
        if(!found || vertex < 0 || !ForkSkinOk(who, vertex) || PullJoint(who, vertex, out _) < -1 || !SkinTarget(who, vertex, out var target)) return false;
        // (your own arm by its own hand: there's no pulling yourself up by the hair)
        if(who == self.Address && skins.TryGetValue(who, out var cloud) && ArmOrHandSide(cloud.Vertices[vertex].PartBone) == side) return false;
        (forkTaking, forkTakingAt) = (vertex, ForkPlaceFor(who, vertex));
        try { if(!TryStartHands(target, null, side, vertex)) return false; }
        finally { forkTaking = -1; }
        if(hands[side] is not { } hold || hold.Actor != who) return false;
        if(!ForkPullNow(self.Address, hold, out var there)) { hold.Releasing = true; return false; }
        hold.Pull = new Pulling { At = there };
        return true;
    }
    /// <summary>Someone's hand: taken by its wrist, as a grab does.</summary>
    private int ForkWrist(nint who, ZoneKind kind, int side, int vertex) =>
        kind == ZoneKind.Hand && side is 0 or 1 && vertex < 0 && skins.TryGetValue(who, out var cloud) && cloud.Done ? WristSkin(cloud, side) : vertex;

    private (nint Who, int Vertex, SkinPlace Place) pullHover;
    private double pullHoverAt;

    /// <summary>(UI) nothing pressed: a dot right where a hand would take hold (and their skin's looked at meanwhile, so it's known by the time of a click).</summary>
    private unsafe void ForkGrabHover(Vector2 mouse, Vector3 camera, double now, ImDrawListPtr draw, bool over) {
        if(!over || handDown[0] || handDown[1]) { pullHover = default; return; }
        if(now - pullHoverAt > .07) {
            pullHoverAt = now;
            pullHover = default;
            FindTargets();
            pickActors.RemoveAll(who => !ForkMay(who));
            pickWhole = true;
            try { if(pickActors.Count > 0 && MeshPick(mouse, camera, pickActors, out var who, out var kind, out var handSide, out var vertex, -1) && (vertex = ForkWrist(who, kind, handSide, vertex)) >= 0 && ForkSkinOk(who, vertex) && PullJoint(who, vertex, out _) >= -1) pullHover = (who, vertex, ForkPlaceFor(who, vertex)); }
            finally { pickWhole = false; }
        }
        if(pullHover.Who == 0 || !ObjectAlive(pullHover.Who) || !skins.TryGetValue(pullHover.Who, out var cloud) || (uint)pullHover.Vertex >= cloud.Vertices.Count || !Root(pullHover.Who, out var at, out var turn, out var scale)) return;
        var pose = Pose(pullHover.Who, out _);
        var v = cloud.Vertices[pullHover.Vertex];
        if(pose != null && RestNow(BodyFor(pullHover.Who), pose, cloud, v, pullHover.Place.On ? pullHover.Place.At : v.Rest, Vector3.Zero, out var model, out _) && GameGui.WorldToScreen(at + Vector3.Transform(model * scale, turn), out var screen))
            draw.AddCircleFilled(screen, 3.5f * UiScale, 0xE060D8FFu);
    }

    private int forkTaking = -1;                 // (the skin point a hand's being put on by Grab, and where exactly: NewPlannedHold)
    private SkinPlace forkTakingAt;
    private bool pickWhole;                      // (MeshPick: everything's just skin - no hair to pull, no part of its own)

    /// <summary>Where what a hand holds is now, from its owner's feet.</summary>
    private unsafe bool ForkPullNow(nint owner, HandHold hold, out Vector3 at) {
        at = default;
        if(!skins.TryGetValue(hold.Actor, out var cloud) || !cloud.Done || (uint)hold.ClickedVertex >= cloud.Vertices.Count || !Root(owner, out var feet, out var turn, out _) || !Root(hold.Actor, out var on, out var onTurn, out var scale)) return false;
        var pose = Pose(hold.Actor, out _);
        var v = cloud.Vertices[hold.ClickedVertex];
        if(pose == null || !RestNow(BodyFor(hold.Actor), pose, cloud, v, hold.Place.On ? hold.Place.At : v.Rest, Vector3.Zero, out var model, out _)) return false;
        at = Vector3.Transform(on + Vector3.Transform(model * scale, onTurn) - feet, Quaternion.Inverse(turn));
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    private static Vector3 ForkPullWorld(nint owner, Vector3 at) => Root(owner, out var feet, out var turn, out _) ? feet + Vector3.Transform(at, turn) : at;

    /// <summary>The mouse takes up what a hand pulls: on a plane through where that is, square to the look.</summary>
    private void ForkMouseTakes(Pulling pull, Vector2 mouse) {
        if(SelfActor() is not { } self || !MouseRay(mouse, out var eye, out var way)) return;
        var there = ForkPullWorld(self.Address, pull.At);
        (pull.Going, pull.Plane, pull.Way, pull.AtStart, pull.Nearer) = (true, there, BodyMath.Unit(there - eye, way), there, 0f);
        pull.From = OnPlane(eye, way, pull.Plane, pull.Way) ?? there;
    }
    private static Vector3? OnPlane(Vector3 eye, Vector3 way, Vector3 on, Vector3 square) {
        var along = Vector3.Dot(way, square);
        if(along < .15f) return null;
        return eye + way * (Vector3.Dot(on - eye, square) / along);
    }

    private void ForkMouseMoves(nint me, HandHold hold, Pulling pull, Vector2 mouse) {
        if(!MouseRay(mouse, out var eye, out var way) || !Root(me, out var feet, out var turn, out var scale)) return;
        // (toward the eye or away from it with the wheel: as much there as on the plane, seen from here)
        var deep = Vector3.Dot(pull.Plane - eye, pull.Way);
        var by = deep > .05f ? Math.Clamp((deep - pull.Nearer) / deep, .1f, 6f) : 1f;
        if(OnPlane(eye, way, pull.Plane, pull.Way) is not { } on) return;
        var to = eye + (pull.AtStart + on - pull.From - eye) * by;
        // (no further than the hand goes)
        if(ModelPoint(me, HandBody(me), hold.Side == 0 ? "j_ude_a_l" : "j_ude_a_r", out var shoulder) && HandReaches(me, hold.Side, to, out var reach, out _) | reach > 0) {
            var from = feet + Vector3.Transform(shoulder * scale, turn);
            var most = reach * scale.Y * (Fork.FreeReach ? 1f + Fork.ArmStretch : 1f) + .05f;
            var far = Vector3.Distance(from, to);
            if(far > most) to = from + (to - from) * (most / far);
        }
        var at = Vector3.Transform(to - feet, Quaternion.Inverse(turn));
        if(float.IsFinite(at.X + at.Y + at.Z)) pull.At = at;
    }

    /// <summary>That button's up: the hand keeps hold there - or, only clicked or set so, lets go.</summary>
    private void ForkMouseLeaves(int side, double now) {
        pullDown[side] = false;
        if(hands[side]?.Pull is not { } pull) return;
        pull.Going = false;
        if(!pullTook[side] && now - pullDownAt[side] < PullClick || !Fork.GrabStays && !handLock) ForkPullsOff(side);
    }

    /// <summary>From the hand to where it's wanted, while those are apart: how hard it's pulling.</summary>
    private void ForkGrabShown(ImDrawListPtr draw, nint me, HandHold hold) {
        if(!hold.Pull!.Going || hold.TargetWorld == Vector3.Zero) return;
        var to = ForkPullWorld(me, hold.Pull.At);
        if(Vector3.Distance(to, hold.TargetWorld) < .06f || !GameGui.WorldToScreen(hold.TargetWorld, out var a) || !GameGui.WorldToScreen(to, out var b)) return;
        draw.AddLine(a, b, 0xA060D8FFu, 2f * UiScale);
        draw.AddCircleFilled(b, 4f * UiScale, 0xE060D8FFu);
    }

    /// <summary>(UI, every frame) let go of when it has to be.</summary>
    private void UpdateForkGrab() {
        if(!forkMouseGrabs) for(var side = 0; side < 2; side++) if(pullDown[side]) ForkMouseLeaves(side, clock.Elapsed.TotalSeconds);
        while(forkSlips.TryDequeue(out var slipped)) if(ReferenceEquals(hands[slipped.Side], slipped)) ForkPullsOff(slipped.Side);
        for(var side = 0; side < 2; side++) {
            if(hands[side] is not { Pull: not null, Releasing: false } hold) continue;
            if(!config.Enabled || hold.Away || !ForkMay(hold.Actor) || !ForkSkinOk(hold.Actor, hold.ClickedVertex) || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat] || InDuty && !config.InDuty && !InCutscene) ForkPullsOff(side);
        }
    }
    private readonly System.Collections.Concurrent.ConcurrentQueue<HandHold> forkSlips = new();

    // ---------------------------------------------------------------- whose body goes along

    private sealed class PulledBody {
        public readonly BodyPull Body = new();
        public readonly FeetAfter Feet = new();
        public readonly LimbPull[] Limbs = { new(), new(), new(), new() };      // (left arm, right arm, left leg, right leg)
        public readonly (Vector3 Local, bool Lower)[] LimbAt = new (Vector3, bool)[4];   // (where on it: from its lower bone - or, that false, its upper - in that bone's own axes)
        public readonly BodyPull.Pull[] Pulls = new BodyPull.Pull[8];
        public readonly Vector3[] Was = new Vector3[8];                         // (where each was wanted a frame ago: how fast that goes)
        public readonly HandHold?[] By = new HandHold?[8];
        public readonly (int Limb, bool Lower, string? Bone, Vector3 Local)[] Held = new (int, bool, string?, Vector3)[8];   // (what of them each one has)
        public readonly float[] Short = new float[8];                           // (how far that still is from where it's wanted)
        public int Count;
        public bool Stood;                                                      // (on their own feet)
        public int Lock;                                                        // (locked in place: which one of those it has - Fork/ForkLock.cs. 0: not)
        public bool WasHeld, ByMe;
        public bool Rooted;                                                     // (walked along by it: Fork/ForkGrabWalk.cs)
    }

    private const float PullOnceThere = .55f;   // (the hand's got to them, near enough)
    private readonly Dictionary<nint, PulledBody> forkPulled = new();
    private readonly List<(HandHold Hold, nint Owner, Vector3 At)> forkPullsNow = new();
    private static readonly string[] PullJoints = { "n_hara", "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kubi", "j_kao" };
    private static readonly string[] LimbUpper = { "j_ude_a_l", "j_ude_a_r", "j_asi_a_l", "j_asi_a_r" }, LimbLower = { "j_ude_b_l", "j_ude_b_r", "j_asi_b_l", "j_asi_b_r" }, LimbEnd = { "j_te_l", "j_te_r", "j_asi_d_l", "j_asi_d_r" };

    /// <summary>What a skin point is part of: the last joint of the body that has it (BodyPull's), and the limb, 0 to 3, if it's on one (-1: none). The bone it goes
    /// by: Bone. Below -1: nothing that can be pulled by.</summary>
    private int PullJoint(nint who, int vertex, out (int Limb, bool Lower, string Bone) on) {
        on = (-1, false, string.Empty);
        if(!skins.TryGetValue(who, out var cloud) || !cloud.Done || (uint)vertex >= cloud.Vertices.Count) return -2;
        return PullJoint(cloud, cloud.Vertices[vertex], out on);
    }

    private static int PullJoint(SkinCloud cloud, SkinVertex v, out (int Limb, bool Lower, string Bone) on) {
        on = (-1, false, string.Empty);
        // (by what most of it follows, joint by joint)
        Span<float> share = stackalloc float[6 + 8];
        share.Clear();
        for(var k = 0; k < v.Bones.Length && k < v.Weights.Length; k++) if((uint)v.Bones[k] < (uint)cloud.BoneNames.Count && PullPart(cloud.BoneNames[v.Bones[k]]) is >= 0 and var part) share[part] += v.Weights[k];
        var most = -1;
        for(var i = 0; i < share.Length; i++) if(share[i] > 0.05f && (most < 0 || share[i] > share[most])) most = i;
        if(most < 0) return -2;
        if(most < 6) { on.Bone = PullJoints[most]; return most; }
        var limb = (most - 6) / 2;
        on = (limb, (most & 1) != 0, (most & 1) != 0 ? LimbLower[limb] : LimbUpper[limb]);
        return limb < 2 ? BodyPull.Chest : BodyPull.Whole;
    }

    /// <summary>Which part of a body goes with a bone: 0-5 its joints from the hips up, then each limb's upper and lower half. -1: none of it.</summary>
    private static int PullPart(string bone) {
        static bool Is(string bone, string start) => bone.StartsWith(start, StringComparison.Ordinal);
        var right = bone.EndsWith("_r", StringComparison.Ordinal) ? 1 : 0;
        if(HeadBone(bone) || Is(bone, "n_ear")) return BodyPull.Head;
        if(Is(bone, "j_kubi")) return BodyPull.Neck;
        if(Is(bone, "j_ude_a") || Is(bone, "n_hkata")) return 6 + right * 2;
        if(Is(bone, "j_ude_b") || Is(bone, "n_hhiji") || Is(bone, "n_hte") || ArmOrHandSide(bone) >= 0) return 7 + right * 2;
        if(Is(bone, "j_asi_a") || Is(bone, "ya_daitai") || Is(bone, "iv_daitai") || Is(bone, "n_hizasoubi")) return 10 + right * 2;
        if(Is(bone, "j_asi")) return 11 + right * 2;
        if(Is(bone, "j_sebo_c") || Is(bone, "j_sako") || Is(bone, "j_mune") || Is(bone, "iv_c_mune") || Is(bone, "iv_chichi") || Is(bone, "iv_nipple")) return BodyPull.Chest;
        if(Is(bone, "j_sebo_b")) return 2;
        if(Is(bone, "j_sebo_a") || Is(bone, "iv_fukubu") || Is(bone, "ya_fukubu")) return 1;
        if(Is(bone, "j_kosi") || Is(bone, "n_hara") || Is(bone, "iv_shiri") || Is(bone, "ya_shiri")) return BodyPull.Hips;
        return -1;
    }

    /// <summary>(The bone update, after the bending and before the hands) everyone who's held and pulled, and whoever's only just been let go of.</summary>
    private void ApplyForkGrabs() {
        forkPullsNow.Clear();
        var me = SelfActor()?.Address ?? 0;
        foreach(var hold in handsOwn) if(me != 0 && hold is { Pull: { } pull, Releasing: false, Away: false, Weight: > PullOnceThere }) forkPullsNow.Add((hold, me, pull.At));
        foreach(var remote in remotes.Values)
            for(var side = 0; side < 2; side++)
                if(remote.Owner != 0 && remote.Extras.Pulls[side] is { } at && remote.Hands[side] is { Releasing: false, Away: false, Weight: > PullOnceThere } hold && ObjectAlive(remote.Owner) &&
                   (hold.Actor == me ? Fork.MoveMe : hold.Actor == remote.Owner || RemoteFor(hold.Actor) is not { Extras.NotMoved: true }) && ForkTheirsMay(remote, hold.Actor) && ForkSkinOk(hold.Actor, hold.ClickedVertex))
                    forkPullsNow.Add((hold, remote.Owner, at));
        ForkLockedToo();
        if(forkPullsNow.Count == 0 && forkPulled.Count == 0) return;
        var dt = Math.Clamp(lastDt, 0f, .1f);
        foreach(var (hold, _, _) in forkPullsNow) if(!forkPulled.ContainsKey(hold.Actor) && ObjectAlive(hold.Actor)) forkPulled[hold.Actor] = new PulledBody();
        forkGone.Clear();
        foreach(var (who, s) in forkPulled) if(!ObjectAlive(who) || !ForkPulledOne(who, s, dt)) forkGone.Add(who);
        foreach(var who in forkGone) forkPulled.Remove(who);
    }

    private unsafe bool ForkPulledOne(nint who, PulledBody s, float dt) {
        var held = false;
        foreach(var (hold, _, _) in forkPullsNow) held |= hold.Actor == who;
        // (somebody else has the whole of them: carried, on a mount, out cold)
        if(PassedOut(who) || Mounted(who) || carryPosed.Contains(who) || carryCarriers.Contains(who)) return false;
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(who, out var rootAt, out var rootTurn, out var rootScale) || !skins.TryGetValue(who, out var cloud) || !cloud.Done) return held;
        var body = HandBody(who);
        if(!ForkStart(who, body, pose, true, out var count, out var unit, out var posed)) return held;
        // (what holds them, one of these each for as long as it does)
        for(var i = 0; i < s.Count; i++) {
            var on = false;
            foreach(var (hold, _, _) in forkPullsNow) on |= ReferenceEquals(hold, s.By[i]) && hold.Actor == who;
            if(!on) s.By[i] = null;
        }
        var toBody = Quaternion.Inverse(rootTurn);
        foreach(var (hold, owner, at) in forkPullsNow) {
            if(hold.Actor != who || (uint)hold.ClickedVertex >= cloud.Vertices.Count) continue;
            var to = Vector3.Transform(ForkPullWorld(owner, at) - rootAt, toBody) / rootScale;
            if(!float.IsFinite(to.X + to.Y + to.Z)) continue;
            var slot = Array.IndexOf(s.By, hold, 0, s.Count);
            if(slot < 0) {
                for(slot = 0; slot < s.By.Length && (slot < s.Count && s.By[slot] != null); slot++) { }
                if(slot >= s.By.Length) continue;
                s.By[slot] = hold; s.Was[slot] = to;
                s.Count = Math.Max(s.Count, slot + 1);
            }
            // (a pair's: a few words of it a second - gone to evenly, not from one to the next)
            else if(!ReferenceEquals(hold, handsOwn[0]) && !ReferenceEquals(hold, handsOwn[1])) to = Vector3.Lerp(s.Was[slot], to, BodyMath.Ease(dt, 14f));
            var v = cloud.Vertices[hold.ClickedVertex];
            ForkPulledBy(s, slot, cloud, v, hold.Place.On && Vector3.Distance(hold.Place.At, v.Rest) < .2f ? hold.Place.At : v.Rest, to, MathF.Max(dt, 1e-3f));
        }
        s.Stood = !Seated(who) && !LeansOn(who);
        var locked = ForkLockedAs(who, s);
        s.Rooted = held && grabLedNow.Contains(who);
        var goes = ForkPosePulled(body, pose, count, unit, s, dt, held, Fork.GrabWeight, Fork.GrabLoose, SelfActor()?.Address == who ? handsOwn : RemoteFor(who)?.Hands);
        if(locked) ForkLockMoved(who, s, held);
        s.WasHeld = held;
        // (much too far: it slips out of the hand - by whose hand it is, not here for a pair's)
        for(var i = 0; i < s.Count; i++)
            if(s.By[i] is { Pull: { } mine } hold) {
                mine.Far = s.Short[i] > (s.Rooted ? 1.5f : .55f) * unit ? mine.Far + dt : 0f;   // (walked along: they're on their way)
                if(mine.Far > (s.Rooted ? 1.5f : .5f)) { mine.Far = -100f; if(forkSlips.Count < 8) forkSlips.Enqueue(hold); }
            }
        if(kissTouched.Count > 0) {
            KissDone(who, body, pose, count);
            NoteCrouchShift(who, body, pose, 1f);
            NoteCrouchPosed(who, true, posed);
            // (the hands go on them as they are now, not as they were drawn a frame ago: they'd trail behind what they hold)
            cloud.ClimaxPosedFrame = renderFrame;
            ForkSkinAgain(who);
        }
        return held || goes || locked;
    }

    /// <summary>One of the things that pull on a body, as it's this frame: what of it it has, and where that's to go (its model space).</summary>
    private static void ForkPulledBy(PulledBody s, int slot, SkinCloud cloud, SkinVertex v, Vector3 rest, Vector3 to, float dt) {
        ref var pull = ref s.Pulls[slot];
        var end = PullJoint(cloud, v, out var on);
        pull.On = end >= -1;
        if(!pull.On) return;
        pull.End = end;
        pull.To = to;
        pull.ToSpeed = (to - s.Was[slot]) / dt;
        if(pull.ToSpeed.Length() > 6f) pull.ToSpeed = default;
        s.Was[slot] = to;
        s.Held[slot] = (on.Limb, on.Lower, on.Bone, default);
        // (where on that bone, in its own axes: the same however it's turned)
        if(cloud.Rest.TryGetValue(on.Bone, out var bone)) s.Held[slot].Local = Vector3.Transform(rest - bone.At, Quaternion.Inverse(bone.Turn));
        else pull.On = false;
    }

    /// <summary>The bones themselves: pulled about, on their feet. Nothing asked of the game in here - tests/ForkPose runs it on a skeleton of its own. False:
    /// let go of, and everything's back as it was.</summary>
    private unsafe bool ForkPosePulled(Body body, hkaPose* pose, int count, float unit, PulledBody s, float dt, bool held, float weight, float loose, HandHold?[]? holds) {
        Span<int> bones = stackalloc int[BodyPull.Joints];
        Span<Vector3> rest = stackalloc Vector3[BodyPull.Joints];
        for(var j = 0; j < BodyPull.Joints; j++) if((bones[j] = BoneIndex(body, pose, PullJoints[j])) < 0 || bones[j] >= count || !Read(pose, bones[j], out rest[j], out _)) return false;
        if(!ForkLegsAt(body, pose, count, 0, out var left) || !ForkLegsAt(body, pose, count, 1, out var right)) return false;
        Read(pose, bones[0], out _, out var hipsTurn);
        Read(pose, bones[BodyPull.Chest], out _, out var chestTurn);
        var up = Quaternion.Normalize(hipsTurn * Quaternion.Inverse(RestTurn(pose, bones[0])));
        // (which way they face - lying down, that and which way's up for them)
        var stands = s.Stood && Vector3.Dot(Vector3.Transform(Vector3.UnitY, Quaternion.Normalize(chestTurn * Quaternion.Inverse(RestTurn(pose, bones[BodyPull.Chest])))), Vector3.UnitY) > .35f;
        var faces = stands ? ForkFaces(up) : up;
        rest[0] = (left.Hip + right.Hip) * .5f;
        var quick = 30f - 22f * Math.Clamp(weight, 0f, 1f);
        // the limbs first: where each has got to, and what's left for the body to come along with
        Span<int> limbBy = stackalloc int[4]; limbBy.Fill(-1);
        Span<Vector3> limbRest = stackalloc Vector3[4];
        for(var i = 0; i < s.Count; i++) {
            ref var pull = ref s.Pulls[i];
            if(s.By[i] == null) pull.On = false;
            if(!pull.On) continue;
            pull.Quick = quick;
            var (limb, lower, bone, local) = s.Held[i];
            if(BoneIndex(body, pose, bone ?? string.Empty) is var index && (index < 0 || index >= count || !Read(pose, index, out var at, out var turn))) { pull.On = false; continue; }
            pull.Rest = at + Vector3.Transform(local, turn);
            if(limb < 0) continue;
            if(limbBy[limb] >= 0) { pull.On = false; continue; }   // (two hands on one arm: the one that had it first)
            limbBy[limb] = i;
            limbRest[limb] = pull.Rest;
            (s.LimbAt[limb]) = (local, lower);
            if(!s.Limbs[limb].On) s.Limbs[limb].Start(pull.Rest);
            // (still swinging back, or locked as it hung: from where it's taken hold of now, not from where it was let go of)
            else if(!s.Limbs[limb].Held) s.Limbs[limb].Again(pull.To);
        }
        for(var limb = 0; limb < 4; limb++) {
            var part = s.Limbs[limb];
            if(limbBy[limb] < 0 && part is { Held: true, On: true } && s.Lock != 0) part.Keep();
            part.Held = limbBy[limb] >= 0;
        }
        if(!held && s.WasHeld && s.Lock != 0) { s.Body.Keep(); s.Feet.Keep(); }
        for(var limb = 0; limb < 4; limb++) {
            var part = s.Limbs[limb];
            if(!part.On || !ForkLimbAt(body, pose, count, limb, out var arm)) { if(limbBy[limb] >= 0) s.Pulls[limbBy[limb]].On = false; part.On = false; limbBy[limb] = -1; continue; }
            var (local, lower) = s.LimbAt[limb];
            if(limbBy[limb] < 0) limbRest[limb] = lower ? arm.Mid + Vector3.Transform(local, arm.LowerTurn) : arm.Top + Vector3.Transform(local, arm.UpperTurn);
            if(limbBy[limb] < 0) continue;
            // (a rope, once it's out straight: what it hangs on is drawn after it. Held above the elbow or the knee it's a rod: pushed as well)
            ref var pull = ref s.Pulls[limbBy[limb]];
            part.Step(dt, pull.To, pull.ToSpeed, quick * 1.15f);
            var top = s.Body.Now(rest, pull.End, arm.Top);
            var most = ForkLimbLong(arm, limbRest[limb], lower) * (lower ? .985f : 1f);
            var way = top - pull.To;
            var far = way.Length();
            (pull.Rest, pull.On) = (arm.Top, far > most || !lower);
            pull.To = pull.On ? pull.To + way * (most / MathF.Max(far, 1e-4f)) : top;
        }
        s.Body.Step(dt, rest, faces, s.Pulls.AsSpan(0, s.Count), unit, loose, stands, s.Feet.Middle, s.Rooted);
        var freeLeg = limbBy[2] >= 0 && s.Limbs[2].On ? 0 : limbBy[3] >= 0 && s.Limbs[3].On ? 1 : s.Limbs[2].Raised ? 0 : s.Limbs[3].Raised ? 1 : -1;
        if(stands) s.Feet.Step(dt, s.Body.Shift, s.Body.ShiftSpeed, unit, held, freeLeg); else s.Feet.Stop();
        var any = !s.Body.Still || !s.Feet.Home;
        for(var limb = 0; limb < 4; limb++) any |= s.Limbs[limb].On;
        if(!any && !held) return false;

        ArmsNote(body, pose, count);
        // (their legs, as they stand: put back on their feet after)
        if(stands) {
            var move = s.Body.Shift;
            var down = 0f;
            // (pulled off their spot they go a little lower in the knees: straight legs snap)
            var low = .02f * BodyMath.Smooth((move with { Y = 0 }).Length() / (.10f * unit));
            var hips = s.Body.Turn(0);
            for(var side = 0; side < 2; side++) {
                if(side == freeLeg) continue;
                var leg = side == 0 ? left : right;
                var hip = rest[0] + Vector3.Transform(leg.Hip - rest[0], hips) + move;
                down = MathF.Max(down, BodyMath.HipDown(hip, leg.Ankle + s.Feet.Foot(side, unit), MathF.Max((Vector3.Distance(leg.Hip, leg.Knee) + Vector3.Distance(leg.Knee, leg.Ankle)) * .999f, Vector3.Distance(leg.Hip, leg.Ankle)) * (1f - low)));
            }
            RotateSubtree(body, pose, bones[0], rest[0], hips, kissTouched);
            MoveSubtree(body, pose, bones[0], move - Vector3.UnitY * MathF.Min(down, .34f * unit), kissTouched);
        }
        for(var j = 1; j < BodyPull.Joints; j++) {
            var by = s.Body.Turn(j);
            if(!float.IsFinite(by.W + by.X) || MathF.Abs(by.W) > .9999999f) continue;
            if(Read(pose, bones[j], out var pivot, out _)) RotateSubtree(body, pose, bones[j], pivot, by, kissTouched);
        }
        // (the arms hang as they hung - but for one that's held, and those with something of their own to do)
        ArmsPutBack(body, pose, count, holds);
        for(var limb = 0; limb < 4; limb++) {
            var part = s.Limbs[limb];
            if(!part.On || !ForkLimbAt(body, pose, count, limb, out var arm)) continue;
            var (local, lower) = s.LimbAt[limb];
            var there = lower ? arm.Mid + Vector3.Transform(local, arm.LowerTurn) : arm.Top + Vector3.Transform(local, arm.UpperTurn);
            if(limbBy[limb] >= 0) {
                ForkPoseLimb(body, pose, limb, arm, part, there, lower, faces, unit);
                if(Read(pose, arm.Upper, out _, out var upperNow) && Read(pose, arm.Lower, out _, out var lowerNow)) {
                    var upperBy = BodyMath.TurnBy(upperNow * Quaternion.Inverse(arm.UpperTurn));
                    part.Turned(dt, upperBy, BodyMath.TurnBy(lowerNow * Quaternion.Inverse(arm.LowerTurn)) - upperBy);
                }
            } else if(part.Fall(dt, loose)) {
                RotateSubtree(body, pose, arm.Upper, arm.Top, BodyMath.TurnOf(part.Upper), kissTouched);
                if(Read(pose, arm.Lower, out var joint, out var turned))
                    RotateSubtree(body, pose, arm.Lower, joint, Quaternion.Normalize(BodyMath.TurnOf(part.Upper + part.Bend) * arm.LowerTurn * Quaternion.Inverse(turned)), kissTouched);
            }
        }
        if(stands)
            for(var side = 0; side < 2; side++) {
                if(side == freeLeg || s.Limbs[2 + side].On) continue;
                var leg = side == 0 ? left : right;
                ForkLeg(body, pose, leg, leg.Ankle + s.Feet.Foot(side, unit), leg.Foot, leg.Pole(faces, unit));
            }
        // (how far each of them still is from where it's wanted)
        for(var i = 0; i < s.Count; i++) {
            s.Short[i] = 0f;
            if(s.By[i] == null || BoneIndex(body, pose, s.Held[i].Bone ?? string.Empty) is not (>= 0 and var index) || index >= count || !Read(pose, index, out var at, out var turn)) continue;
            s.Short[i] = Vector3.Distance(at + Vector3.Transform(s.Held[i].Local, turn), s.Was[i]);
        }
        return true;
    }

    private readonly record struct LimbNow(int Upper, int Lower, int End, Vector3 Top, Vector3 Mid, Vector3 Tip, Quaternion UpperTurn, Quaternion LowerTurn);

    private unsafe bool ForkLimbAt(Body body, hkaPose* pose, int count, int limb, out LimbNow now) {
        now = default;
        int upper = BoneIndex(body, pose, LimbUpper[limb]), lower = BoneIndex(body, pose, LimbLower[limb]), end = BoneIndex(body, pose, LimbEnd[limb]);
        if(upper < 0 || lower < 0 || end < 0 || upper >= count || lower >= count || end >= count) return false;
        if(!Read(pose, upper, out var top, out var upperTurn) || !Read(pose, lower, out var mid, out var lowerTurn) || !Read(pose, end, out var tip, out _)) return false;
        now = new(upper, lower, end, top, mid, tip, upperTurn, lowerTurn);
        return true;
    }

    private static float ForkLimbLong(in LimbNow arm, Vector3 held, bool lower) => lower ? Vector3.Distance(arm.Top, arm.Mid) + Vector3.Distance(arm.Mid, held) : Vector3.Distance(arm.Top, held);

    /// <summary>A limb with what's held of it where that's got to: bent at its joint the way it bends - or, held above that, the rest left to hang.</summary>
    private unsafe void ForkPoseLimb(Body body, hkaPose* pose, int limb, in LimbNow arm, LimbPull part, Vector3 held, bool lower, Quaternion faces, float unit) {
        if(!lower) {
            // (above the elbow, the knee: it swings from its top, what's below it hanging much as it did)
            var far = Vector3.Distance(arm.Top, held);
            part.Within(arm.Top, far, far);
            var by = BodyMath.Swing(held - arm.Top, part.At - arm.Top);
            RotateSubtree(body, pose, arm.Upper, arm.Top, by, kissTouched);
            if(Read(pose, arm.Lower, out var joint, out _)) RotateSubtree(body, pose, arm.Lower, joint, Quaternion.Slerp(Quaternion.Identity, Quaternion.Inverse(by.W < 0 ? Quaternion.Negate(by) : by), .7f), kissTouched);
            return;
        }
        float a = Vector3.Distance(arm.Top, arm.Mid), b = Vector3.Distance(arm.Mid, held);
        // (held right by the joint itself there's no telling a bend: from the end of it then)
        if(b < .03f * unit) b = .03f * unit;
        part.Within(arm.Top, MathF.Max(ForkFold(a, b), .02f * unit), (a + b) * .9995f);
        var straight = BodyMath.Unit(held - arm.Top, -Vector3.UnitY);
        var pole = arm.Mid - arm.Top;
        pole -= straight * Vector3.Dot(pole, straight);
        // (a straight one: an elbow goes out behind, a knee ahead)
        var usual = Vector3.Transform(limb < 2 ? new Vector3(limb == 0 ? .35f : -.35f, -.2f, -1f) : new Vector3(limb == 2 ? .15f : -.15f, .1f, 1f), faces);
        pole = pole / unit + usual * (.03f * (1f - BodyMath.Smooth(pole.Length() / (.05f * unit))));
        // (...going round with it as it's swung)
        pole = Vector3.Transform(pole, BodyMath.Swing(straight, part.At - arm.Top));
        var goes = BodyMath.Reach(arm.Top, a, b, part.At, pole);
        RotateSubtree(body, pose, arm.Upper, arm.Top, BodyMath.Swing(arm.Mid - arm.Top, goes.Middle - arm.Top), kissTouched);
        if(!Read(pose, arm.Lower, out var mid, out var turned)) return;
        var now = mid + Vector3.Transform(Vector3.Transform(held - arm.Mid, Quaternion.Inverse(arm.LowerTurn)), turned);
        RotateSubtree(body, pose, arm.Lower, mid, BodyMath.Swing(now - mid, goes.End - mid), kissTouched);
    }

    /// <summary>The nearest a limb's held place comes to where it hangs: folded as far as one folds.</summary>
    private static float ForkFold(float a, float b) => MathF.Sqrt(MathF.Max(a * a + b * b - 2f * a * b * MathF.Cos(34f * BodyMath.Deg), 0f));

    // ---------------------------------------------------------------- sent, received (ForkState.cs)

    private bool ForkPullsAny => handsOwn[0] is { Pull: not null, Releasing: false } || handsOwn[1] is { Pull: not null, Releasing: false };

    private void ForkPullsState(StringBuilder text) {
        if(!Fork.MoveMe) text.Append(",\"nm\":1");
        var n = 0;
        for(var side = 0; side < 2; side++)
            if(handsOwn[side] is { Pull: { } pull, Releasing: false }) {
                // (to half a centimetre: a hand held still says the same thing twice)
                var at = pull.At * 200f;
                text.Append(n++ == 0 ? ",\"g\":[" : ",").Append(CultureInfo.InvariantCulture, $"[{side},{at.X:0},{at.Y:0},{at.Z:0}]");
            }
        if(n > 0) text.Append(']');
        var walks = 0;
        for(var side = 0; side < 2; side++) if(n > 0 && GrabLeadHold(handsOwn[side], Objects.LocalPlayer?.Address ?? 0)) walks |= 1 << side;
        if(walks != 0) text.Append(",\"gw\":").Append(walks);
    }

    private static void ReceiveForkPulls(BodyExtras to, JsonElement x) {
        to.NotMoved = Int(x, "nm", 0) == 1;
        to.PullWalks = Int(x, "gw", 0) & 3;
        to.Version = Int(x, "v", 1);
        to.Pulls[0] = to.Pulls[1] = null;
        if(!x.TryGetProperty("g", out var list) || list.ValueKind != JsonValueKind.Array) return;
        Span<float> v = stackalloc float[3];
        var read = 0;
        foreach(var one in list.EnumerateArray()) {
            if(++read > 2) break;
            if(ForkNumbers(one, 4, v, out var side) < 3) continue;
            var at = new Vector3(v[0], v[1], v[2]) / 200f;
            if(at.Length() < 8f) to.Pulls[side] = at;
        }
    }
}
