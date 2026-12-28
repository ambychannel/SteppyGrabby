using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Your feet, moved as your hands are: the mouse put to them (Feet mode with the grab key, or the feet key held), left button left foot, right
// button right foot. Held, the foot goes where the mouse is - the floor, a wall, furniture, someone - its sole flat on it, and stays there, going
// along with whoever it's on. A quick click stomps. The wheel turns it, with Shift it presses harder.
//   - On someone: whoever a grab of yours may go on, and only they (ForkState.cs, ForkMay).
//   - Off again: the same button's quick click on nothing, "Feet down", let go of everything, walking off, or a spot gone too far.
public sealed partial class Plugin {
    internal enum ForkMouse { Hands, Feet, Bite, Scratch, Grab }
    /// <summary>What the grab key and the mouse do: the hands' (as ever), the feet's, the teeth's, the nails' - or the hands take what they hold along.</summary>
    internal ForkMouse forkMouse;

    private readonly bool[] footDown = new bool[2];
    private readonly bool[] footOnce = new bool[2];              // (put there by a stomp: back up once it's landed)
    private readonly double[] footDownAt = new double[2];
    private readonly Vector2[] footMouse = new Vector2[2];
    private readonly Vector3[] footFrom = new Vector3[2];        // (where you stood as it went there)
    private readonly float[] footFarFor = new float[2];
    private readonly double[] footPickAt = new double[2];
    private const float FootClick = .2f;                         // (s: let go of sooner, it's a stomp)
    private const float FootTooFar = .12f;                       // (of the body's size, further than the leg: let go of, after a moment)
    private const float FootWalkOff = .45f;                      // (m)

    private void ForkFeetOff(int side = -1) {
        for(var i = 0; i < 2; i++) if(side < 0 || side == i) { forkMine.Feet[i] = null; footOnce[i] = false; footFarFor[i] = 0; }
    }

    private void ForkStomp(int side) {
        var now = clock.Elapsed.TotalSeconds;
        if(now - forkMine.StompAt[side] < BodyMath.StompOver) return;
        forkMine.StompAt[side] = now;
        forkMine.Stomps[side]++;
    }

    /// <summary>What's under the mouse for a foot: skin, or the world behind it - whichever's nearer.</summary>
    private FootPlant? FootUnderMouse(Vector2 mouse, Vector3 camera, IGameObject self, FootPlant? had) {
        var (yaw, press) = (had?.Yaw ?? 0f, had?.Press ?? 0f);
        FootPlant? found = null;
        var far = float.MaxValue;
        var people = new List<nint>();
        foreach(var obj in Objects) if(obj is ICharacter && obj.Address != self.Address && Vector3.Distance(obj.Position, self.Position) < 3f && ForkMay(obj.Address)) people.Add(obj.Address);
        if(people.Count > 0) {
            pickNoHair = true;
            try {
                if(MeshPick(mouse, camera, people, out var who, out _, out _, out var vertex) && vertex >= 0 && ForkSkinOk(who, vertex) && SkinTarget(who, vertex, out var t)) {
                    found = new(who, vertex, t.Centre, Vector3.Transform(t.Outward, t.RootRotation), yaw, press, Fork.FootSpot);
                    far = Vector3.Distance(camera, t.Centre);
                }
            } finally { pickNoHair = false; }
        }
        if(MouseRay(mouse, out var eye, out var way) && BGCollisionModule.RaycastMaterialFilter(eye, way, out var hit, 30f) && Vector3.Distance(camera, hit.Point) < far - .05f)
            found = new(0, -1, hit.Point, RpNormal(hit, way), yaw, press, Fork.FootSpot);
        return found;
    }

    /// <summary>Within that leg's reach, more or less (the hips give a little).</summary>
    private unsafe bool FootReaches(nint me, int side, Vector3 at) {
        var pose = Pose(me, out _);
        if(pose == null || !Root(me, out var rootAt, out var rootTurn, out var scale)) return false;
        var body = HandBody(me);
        if(!ForkLegsAt(body, pose, Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), side, out var leg)) return false;
        var length = (Vector3.Distance(leg.Hip, leg.Knee) + Vector3.Distance(leg.Knee, leg.Ankle)) * scale.Y;
        return Vector3.Distance(rootAt + Vector3.Transform(leg.Hip * scale, rootTurn), at) < length * 1.16f;
    }

    /// <summary>(Interaction.cs) The mouse is the feet's this frame: the clicks go to them, not to the game.</summary>
    private void UpdateForkFeetInput() {
        if(SelfActor() is not { } self || !CameraPosition(out var camera)) return;
        var viewport = ImGuiHelpers.MainViewport;
        ImGui.SetNextWindowPos(viewport.Pos);
        ImGui.SetNextWindowSize(viewport.Size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var open = ImGui.Begin("##SteppyFeetOverlay", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNav);
        ImGui.PopStyleVar();
        try {
            if(!open) return;
            var over = ImGui.IsWindowHovered();
            var io = ImGui.GetIO();
            var mouse = io.MousePos;
            var now = clock.Elapsed.TotalSeconds;
            var draw = ImGui.GetWindowDrawList();
            var reached = true;
            for(var side = 0; side < 2; side++) {
                var down = handButton[side] && (footDown[side] || over && handButtonClicked[side]);
                if(down) {
                    var fresh = !footDown[side];
                    if(fresh) (footDownAt[side], footOnce[side]) = (now, forkMine.Feet[side] == null);
                    // (looked for again as the mouse goes: some 14 times a second)
                    if(fresh || Vector2.DistanceSquared(mouse, footMouse[side]) >= 4f && now - footPickAt[side] > .07) {
                        (footMouse[side], footPickAt[side]) = (mouse, now);
                        var spot = FootUnderMouse(mouse, camera, self, forkMine.Feet[side]);
                        if(spot != null && FootReaches(self.Address, side, spot.At)) {
                            forkMine.Feet[side] = spot;
                            (footFrom[side], footFarFor[side]) = (self.Position, 0f);
                        } else {
                            reached = false;
                            if(fresh) { ForkFeetOff(side); down = false; }   // (nothing there to step on: that foot back down)
                        }
                    }
                    if(io.MouseWheel != 0 && forkMine.Feet[side] is { } held)
                        forkMine.Feet[side] = io.KeyShift ? held with { Press = Math.Clamp(held.Press + io.MouseWheel * .1f, 0f, 1f) } : held with { Yaw = Math.Clamp(held.Yaw - io.MouseWheel * 8f, -120f, 120f) };
                } else if(footDown[side] && forkMine.Feet[side] != null) {
                    if(now - footDownAt[side] < FootClick) ForkStomp(side);
                    else { footOnce[side] = false; if(!Fork.FeetStay) ForkFeetOff(side); }
                }
                footDown[side] = down;
            }
            var any = footDown[0] || footDown[1];
            draw.AddCircle(mouse, 9f * UiScale, !reached ? 0xFF5050FFu : any ? 0xFF60D8FFu : 0x90FFFFFFu, 24, 2.5f);
            if(!any && over) PluginTip.Show("Feet", null, ("Left / right foot", "LMB / RMB"), ("Stomp", "Click"), ("Turn", "Hold + scroll"), ("Press harder", "Hold + Shift + scroll"));
        } finally { ImGui.End(); }
    }

    /// <summary>(UI, every frame) the feet let go of when they have to be.</summary>
    private void UpdateForkFeet() {
        // (the key let go of before the button: the same as letting go of the button)
        if(!forkMouseUsed) for(var side = 0; side < 2; side++) {
            if(!footDown[side]) continue;
            footDown[side] = false;
            if(clock.Elapsed.TotalSeconds - footDownAt[side] < FootClick) ForkStomp(side); else { footOnce[side] = false; if(!Fork.FeetStay) ForkFeetOff(side); }
        }
        while(forkLandings.TryDequeue(out var landed)) ForkLanded(landed);
        if(forkMine.Feet[0] == null && forkMine.Feet[1] == null) return;
        if(SelfActor() is not { } self || !config.Enabled || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat] || InDuty && !config.InDuty && !InCutscene) { ForkFeetOff(); return; }
        var dt = Math.Clamp(lastDt, 0f, .1f);
        forkShown.TryGetValue(self.Address, out var shown);
        for(var side = 0; side < 2; side++) {
            if(forkMine.Feet[side] is not { } foot) continue;
            // (whose skin it's on: gone, or not to be touched any more; you, walked off or got up on something)
            if(foot.Who != 0 && (!ForkMay(foot.Who) || !ForkSkinOk(foot.Who, foot.Vertex)) || shown is { Legs: false } ||
               Vector3.Distance(self.Position, footFrom[side]) > FootWalkOff) { ForkFeetOff(side); continue; }
            if(footDown[side]) continue;
            footFarFor[side] = shown != null && shown.Feet[side].Short > FootTooFar ? footFarFor[side] + dt : 0f;
            if(footFarFor[side] > .5f || footOnce[side] && clock.Elapsed.TotalSeconds - forkMine.StompAt[side] > BodyMath.StompOver) ForkFeetOff(side);
        }
    }

    // ---------------------------------------------------------------- posed (the bone update)

    /// <summary>Another spot than before: it glides over from where it's shown now.</summary>
    private void ForkFootMoves(nint who, FootShown foot, FootPlant to) {
        if(foot.Plant != null && foot.Weight > 0 && ForkContact(to, out var world, out _) && Root(who, out var at, out var turn, out var scale))
            foot.Slip = foot.Contact + foot.Slip - Vector3.Transform(world - at, Quaternion.Inverse(turn)) / scale;
        else foot.Slip = default;
        if(foot.Slip.Length() > 2f || !float.IsFinite(foot.Slip.X + foot.Slip.Y + foot.Slip.Z)) foot.Slip = default;
        foot.Plant = to;
    }

    /// <summary>Where that spot is right now and which way it faces (world): on someone, wherever their skin's got to this frame.</summary>
    private unsafe bool ForkContact(FootPlant plant, out Vector3 at, out Vector3 normal) {
        (at, normal) = (plant.At, plant.Normal);
        if(plant.Who == 0) return true;
        if(!ObjectAlive(plant.Who) || !skins.TryGetValue(plant.Who, out var cloud) || !cloud.Done || (uint)plant.Vertex >= cloud.Vertices.Count) return false;
        var pose = Pose(plant.Who, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(plant.Who, out var rootAt, out var rootTurn, out var scale)) return false;
        if(!SkinPointNow(BodyFor(plant.Who), pose, cloud, cloud.Vertices[plant.Vertex], out var model, out var facing)) return false;
        at = rootAt + Vector3.Transform(model * scale, rootTurn);
        normal = BodyMath.Unit(Vector3.Transform(facing, rootTurn), Vector3.UnitY);
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    private void ForkSkinAgain(nint who) { if(skins.TryGetValue(who, out var cloud) && cloud.FrameStamp.Length > 0) Array.Fill(cloud.FrameStamp, -1); }

    private readonly Dictionary<(int Read, int Side), BodyMath.Sole> forkSoles = new();

    /// <summary>The sole under one of their feet as they're dressed: measured off the shoe (or the bare foot) they have on, at rest.</summary>
    private unsafe BodyMath.Sole ForkSoleOf(nint who, int side, hkaPose* pose, int ankle, int toe, float unit) {
        skins.TryGetValue(who, out var cloud);
        var known = cloud is { Done: true };
        if(known && forkSoles.TryGetValue((cloud!.Read, side), out var sole)) return sole;
        Vector3 ankleAt = RestTransform(pose, ankle).At, toeAt = toe >= 0 ? RestTransform(pose, toe).At : ankleAt + new Vector3(0, 0, .12f) * unit;
        var low = 0f;
        if(known) {
            string foot = ForkAnkle[side], toes = BallOfFoot[side];
            low = float.MaxValue;
            foreach(var v in cloud!.Vertices) {
                if(v.Bones.Length == 0) continue;
                var main = 0;
                for(var k = 1; k < v.Bones.Length && k < v.Weights.Length; k++) if(v.Weights[k] > v.Weights[main]) main = k;
                if((uint)v.Bones[main] < cloud.BoneNames.Count && cloud.BoneNames[v.Bones[main]] is var name && (name == foot || name == toes)) low = MathF.Min(low, v.Rest.Y);
            }
            // (nothing read there, or nothing a sole could be: the floor it stands on)
            if(!(low < ankleAt.Y) || low < ankleAt.Y - .35f * unit) low = 0f;
        }
        sole = new(ankleAt, new(ankleAt.X, low, ankleAt.Z - .035f * unit), new(toeAt.X, low, toeAt.Z));
        if(known) { if(forkSoles.Count > 64) forkSoles.Clear(); forkSoles[(cloud!.Read, side)] = sole; }
        return sole;
    }

    /// <summary>(The bone update, once everything else has had the legs.)</summary>
    private void ApplyForkFeet() {
        var any = false;
        // (whoever they stand on may have been crouched, kissed, carried since their skin was last read this frame: read again)
        foreach(var s in forkShown.Values) foreach(var foot in s.Feet) if(foot is { Weight: > 0, Plant.Who: not 0 and var on }) ForkSkinAgain(on);
        foreach(var (who, s) in forkShown)
            if(s.Frame == renderFrame && s.Legs && (s.Feet[0].Weight > 0 || s.Feet[1].Weight > 0) && !carryPosed.Contains(who) && !carryCarriers.Contains(who) && ObjectAlive(who) && !FarFromCamera(who)) any |= ForkFeetOne(who, s);
        if(any) KissRecord();   // (what Customize+ & co do after us is measured against the legs as they are now)
    }

    private unsafe bool ForkFeetOne(nint who, ForkShown s) {
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(who);
        if(!ForkStart(who, body, pose, false, out var count, out var unit, out _)) return false;
        var mine = SelfActor()?.Address == who;
        var extras = mine ? forkMine : RemoteFor(who)?.Extras;
        if(extras == null) return false;
        var hara = BoneIndex(body, pose, "n_hara");
        if(!Read(pose, hara, out _, out var hipsTurn)) return false;
        var faces = ForkFaces(Quaternion.Normalize(hipsTurn * Quaternion.Inverse(RestTurn(pose, hara))));
        var dt = Math.Clamp(lastDt, 0f, .1f);
        var now = clock.Elapsed.TotalSeconds;
        for(var side = 0; side < 2; side++) {
            var foot = s.Feet[side];
            if(foot.Weight <= 0 || foot.Plant is not { } plant || !ForkLegsAt(body, pose, count, side, out var leg)) continue;
            Vector3 contact, normal;
            if(ForkContact(plant, out var world, out var facing)) {
                var back = Quaternion.Inverse(rootTurn);
                contact = Vector3.Transform(world - rootAt, back) / rootScale;
                normal = BodyMath.Unit(Vector3.Transform(facing, back), Vector3.UnitY);
                (foot.Contact, foot.World) = (contact, world);
            } else (contact, normal, world) = (foot.Contact, foot.Normal, foot.World);   // (whoever it was on, gone: from where it was, back)
            if(contact == Vector3.Zero && normal == Vector3.Zero) continue;
            var toe = BoneIndex(body, pose, BallOfFoot[side]);
            var stomp = (float)Math.Clamp(now - extras.StompAt[side], 0, 1000);
            ForkPoseFoot(body, pose, unit, side, leg, foot, plant, ForkSoleOf(who, side, pose, leg.AnkleBone, toe < count ? toe : -1, unit), contact, normal, stomp, faces, dt, -s.Hips.Y * unit);
            if(stomp >= BodyMath.StompHits && stomp < BodyMath.StompOver + .3f && foot.Landed != extras.StompAt[side]) {
                foot.Landed = extras.StompAt[side];
                if(foot.Short < FootTooFar) {
                    var from = rootAt + Vector3.Transform(leg.Hip * rootScale, rootTurn);
                    var out_ = BodyMath.Unit(Vector3.Transform(foot.Normal, rootTurn), Vector3.UnitY);
                    if(forkLandings.Count < 8) forkLandings.Enqueue((who, plant.Who, plant.Vertex, world, out_, from));
                    if(plant.Who != 0 && ObjectAlive(plant.Who)) ReactImpact(plant.Who, JiggleRunOf(plant.Who, now), true, world - from, 1.1f * (mine ? Fork.StompStrength : 1f));
                }
            }
        }
        if(kissTouched.Count == 0) return false;
        KissDone(who, body, pose, count);
        return true;
    }

    /// <summary>One foot on its spot (model space), as far as it's got: the sole flat on it, the knee out of the way. Nothing asked of the game in here -
    /// tests/ForkPose runs it on a skeleton of its own.</summary>
    private unsafe void ForkPoseFoot(Body body, hkaPose* pose, float unit, int side, in ForkLegAt leg, FootShown foot, FootPlant plant, in BodyMath.Sole sole, Vector3 contact, Vector3 normal, float stomp, Quaternion faces, float dt, float dropped) {
        var ahead = Vector3.Transform(Vector3.UnitZ, faces);
        foot.Slip *= MathF.Exp(-dt * 13f);
        contact += foot.Slip;
        // (the facing smoothed over: skin's little bumps don't rock the foot)
        foot.Normal = foot.Weight < .1f || foot.Normal == Vector3.Zero ? normal : BodyMath.Unit(Vector3.Lerp(foot.Normal, normal, BodyMath.Ease(dt, 14f)), normal);
        var flat = BodyMath.AnkleAllows(foot.Normal, leg.Hip - contact, 52f);
        var turned = BodyMath.FootOn(sole, flat, BodyMath.ToesOn(flat, ahead), plant.Yaw);
        var to = BodyMath.AnkleFor(sole, contact - foot.Normal * (plant.Press * .012f * unit), turned, plant.Spot);
        to += BodyMath.Unit(foot.Normal * .55f + Vector3.UnitY * .45f, Vector3.UnitY) * (BodyMath.Stomp(stomp) * .30f * unit);
        var w = BodyMath.Smooth(foot.Weight);
        to = Vector3.Lerp(leg.Ankle, to, w) + Vector3.UnitY * (MathF.Sin(foot.Weight * MathF.PI) * .06f * unit);
        var turn = Quaternion.Slerp(leg.Foot, Quaternion.Normalize(turned * RestTurn(pose, leg.AnkleBone)), w);
        // (the knee: up and out over the foot, not through the other leg)
        var pole = leg.Pole(faces, unit) + (ahead * .5f + Vector3.UnitY * .15f + Vector3.Transform(Vector3.UnitX, faces) * (side == 0 ? .12f : -.12f)) * (unit * w);
        // (what the hips have to come down for it: reckoned from where they'd be without - not from where that's put them, or they'd bob)
        foot.Needs = BodyMath.HipDown(leg.Hip + Vector3.UnitY * dropped, to, (Vector3.Distance(leg.Hip, leg.Knee) + Vector3.Distance(leg.Knee, leg.Ankle)) * .996f) / unit;
        foot.Short = ForkLeg(body, pose, leg, to, turn, pole) / unit;
    }

    // ---------------------------------------------------------------- landing

    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint From, nint On, int Vertex, Vector3 At, Vector3 Out, Vector3 Hip)> forkLandings = new();

    /// <summary>(UI) a stomp's landed: heard - and felt, on someone.</summary>
    private void ForkLanded((nint From, nint On, int Vertex, Vector3 At, Vector3 Out, Vector3 Hip) hit) {
        if(hit.On == 0) { PlaySoundOf("rp_put", 5, hit.At, .8f, hit.From); return; }
        if(!ObjectAlive(hit.On) || !skins.TryGetValue(hit.On, out var cloud) || !cloud.Done || (uint)hit.Vertex >= cloud.Vertices.Count) return;
        SlapFlesh(hit.On, ZoneKind.Skin, cloud, hit.Vertex, hit.At, hit.Hip, hit.Out, 1.6f * Fork.StompStrength);
        SlapSound(hit.At, hit.From);
    }
}
