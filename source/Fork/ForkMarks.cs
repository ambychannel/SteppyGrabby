using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Aftertouch.Render;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Biting: a kiss with the teeth. The same lean, the same reach, asked for apart from kisses - the mouth opens on the way in and shuts as it lands.
// Nails: a hand resting on skin, slid along it, its fingertips dug in. Both leave marks: dents or lines that go with the skin and fade.
// The marks are drawn as the props' smoke is (RpSmoke.cs), small dabs just off the skin - nothing of anyone's textures or models is touched.
//   - On a pair: only one who has the fork and hasn't turned marks off. On you: only from pairs whose touch you take, and not with "Marks on me" off.
public sealed partial class Plugin {
    // ---------------------------------------------------------------- the marks

    private sealed record MarkPoint(OwnPoint Own, float Size);
    private sealed class SkinMark {
        public nint Who;
        public string Ident = string.Empty, From = string.Empty;     // (whose skin; who left it - empty: you)
        public int Seq;
        public bool Scratch;
        public volatile int[] Path = Array.Empty<int>();                      // (skin points: a bite's one, a scratch's from one end to the other)
        public float Turn;                                           // (a bite: how the mouth was turned, degrees)
        public double At;
        public int Read = -1;                                        // (which reading of the skin Lines were made for)
        public MarkPoint[][] Lines = Array.Empty<MarkPoint[]>();     // (a bite: one line of dents, not joined up)
    }

    private volatile SkinMark[] forkMarks = Array.Empty<SkinMark>();
    private int forkMarkSeq = Environment.TickCount & 0xFFFFFF;      // (never the same as before the plugin was last loaded)
    private const int ForkMarksMost = 40, ForkPathMost = 9, ForkDabsMost = 640;
    private const float ForkMarksWithin = 14f;

    private SkinMark ForkMark(nint who, bool scratch, int[] path, float turn, string from, int seq) {
        var mark = new SkinMark { Who = who, Ident = IdentOf(who), From = from, Seq = seq, Scratch = scratch, Path = path, Turn = turn, At = clock.Elapsed.TotalSeconds };
        var all = new List<SkinMark>(forkMarks) { mark };
        if(all.Count > ForkMarksMost) all.RemoveRange(0, all.Count - ForkMarksMost);
        forkMarks = all.ToArray();
        return mark;
    }

    internal void ForkMarksClear() => forkMarks = Array.Empty<SkinMark>();

    /// <summary>Your teeth or nails leave something on this one: yourself, an NPC, a pair with the fork who hasn't turned it off.</summary>
    private bool ForkMarksOn(nint who) {
        if(!ForkMay(who)) return false;
        if(SelfActor() is { } me && me.Address == who) return true;
        return RemoteFor(who) is { } pair ? pair.Extras is { Heard: true, MarksOff: false } : !IsPlayer(who) || LocalOne(who) || Client.IsGPosing;
    }

    private void ForkMarksState(StringBuilder text) {
        var now = clock.Elapsed.TotalSeconds;
        var sent = 0;
        for(var i = forkMarks.Length - 1; i >= 0 && sent < ForkMarksSent; i--) {
            var m = forkMarks[i];
            if(m.From.Length > 0 || m.Ident.Length == 0 || m.Path.Length == 0 || now - m.At > ForkMarkSentFor) continue;
            text.Append(sent++ == 0 ? ",\"m\":[" : ",").Append('[').Append(m.Seq).Append(",\"").Append(m.Ident).Append("\",").Append(m.Scratch ? 1 : 0).Append(',').Append((int)MathF.Round(m.Turn));
            foreach(var v in m.Path) text.Append(',').Append(v);
            text.Append(']');
        }
        if(sent > 0) text.Append(']');
    }

    private void ReceiveForkMarks(RemotePlayer remote, JsonElement x) {
        if(!x.TryGetProperty("m", out var list) || list.ValueKind != JsonValueKind.Array) return;
        var read = 0;
        foreach(var one in list.EnumerateArray()) {
            if(++read > ForkMarksSent) break;
            if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() is < 5 or > 4 + ForkPathMost || !one[0].NumInt32(out var seq) || one[1].ValueKind != JsonValueKind.String ||
               !one[2].NumInt32(out var kind) || !one[3].NumInt32(out var turn)) continue;
            var ident = one[1].GetString() ?? string.Empty;
            var path = new int[one.GetArrayLength() - 4];
            var good = true;
            for(var i = 0; i < path.Length; i++) good &= one[4 + i].NumInt32(out path[i]) && path[i] is >= 0 and < 1000000;
            if(!good) continue;
            // (a scratch still being made: the same one, longer now)
            if(Array.Find(forkMarks, m => m.From == remote.Uid && m.Seq == seq) is { } had) {
                if(had.Path.Length < path.Length) { had.Path = path; had.Read = -1; }
                continue;
            }
            if(remote.MarksGone.Contains(seq)) continue;
            var me = Objects.LocalPlayer?.Address ?? 0;
            var whom = ident == MyIdent() ? me : byIdent.TryGetValue(ident, out var found) ? found : 0;
            if(!ForkTheirsMay(remote, whom) || path.Length == 0) continue;
            if(whom == me && kind != 1 && !BiteAccepted(remote.Uid)) continue;   // (teeth on you: only once you've said yes to them)
            if(whom == me ? !Fork.MarksOnMe : whom != remote.Owner && RemoteFor(whom) is not { Extras: { Heard: true, MarksOff: false } }) continue;
            if(remote.MarksGone.Count > 200) remote.MarksGone.Clear();
            remote.MarksGone.Add(seq);   // (had once: wiped off or faded, it doesn't come back while they still send it)
            ForkMark(whom, kind == 1, path, Math.Clamp(turn, -180, 180), remote.Uid, seq);
        }
    }

    /// <summary>(UI, every frame) faded, or whose they were gone: away. The drawing's own things made ready.</summary>
    private void UpdateForkMarks() {
        while(forkBites.TryDequeue(out var bite)) ForkBit(bite);
        if(forkMarks.Length == 0) return;
        ForkPictures();
        var now = clock.Elapsed.TotalSeconds;
        var life = Fork.MarkMinutes * 60.0;
        var me = Objects.LocalPlayer?.Address ?? 0;
        // (someone who's zoned and come back is another object: found again by who they are)
        foreach(var m in forkMarks)
            if(!ObjectAlive(m.Who) && m.Ident.Length > 0) m.Who = m.Ident == MyIdent() ? me : byIdent.TryGetValue(m.Ident, out var again) ? again : 0;
        if(Array.Exists(forkMarks, m => now - m.At > life || m.Who == me && m.From.Length > 0 && !Fork.MarksOnMe || m.Ident.Length == 0 && !ObjectAlive(m.Who)))
            forkMarks = Array.FindAll(forkMarks, m => now - m.At <= life && !(m.Who == me && m.From.Length > 0 && !Fork.MarksOnMe) && (m.Ident.Length > 0 || ObjectAlive(m.Who)));
    }

    private Task? forkPictures;

    /// <summary>The picture the dabs are drawn with, out of the props' pack: only that one. The props themselves (some 230 MB unpacked, the first time)
    /// are got ready for whoever takes one in hand - not for a bite.</summary>
    private void ForkPictures() {
        if(smokePictures != null || forkPictures != null) return;
        forkPictures = Task.Run(() => {
            try {
                using var packed = RpPack() ?? throw new FileNotFoundException("the props are missing from the plugin");
                var read = ForkAtlas(packed);
                smokePictures ??= read;
            } catch(Exception ex) { Log.Warning(ex, "[marks] nothing to draw them with"); }
        });
    }

    private static byte[] ForkAtlas(Stream packed) {
        using var zip = new ZipArchive(packed, ZipArchiveMode.Read);
        var entry = zip.GetEntry("smoke/atlas.r8") ?? throw new FileNotFoundException("smoke/atlas.r8 isn't in the props' pack");
        var all = new byte[entry.Length];
        using var from = entry.Open();
        from.ReadExactly(all);
        return all;
    }

    // ---------------------------------------------------------------- a mark's shape, on the skin at rest

    /// <summary>A place on the skin near a spot at rest: the nearest skin point's own surface there. Null: no skin that near.</summary>
    private static MarkPoint? MarkOn(SkinCloud cloud, Vector3 spot, Vector3 facing, float size) {
        SkinVertex? nearest = null;
        var best = .03f * .03f;
        foreach(var i in RestNear(cloud, spot)) {
            var v = cloud.Vertices[i];
            var far = Vector3.DistanceSquared(v.Rest, spot);
            if(far >= best || Vector3.Dot(v.RestNormal, facing) < .15f || !ForkSkinOk(cloud, v)) continue;
            (best, nearest) = (far, v);
        }
        if(nearest == null) return null;
        var normal = BodyMath.Unit(nearest.RestNormal, facing);
        spot -= normal * Vector3.Dot(spot - nearest.Rest, normal);
        var total = 0f;
        foreach(var w in nearest.Weights) total += w;
        if(!(total > .01f)) return null;
        return new(new OwnPoint(spot, normal, (int[])nearest.Bones.Clone(), Array.ConvertAll(nearest.Weights, w => w / total), cloud), size);
    }

    private static MarkPoint[][] MarkShape(SkinMark mark, SkinCloud cloud) {
        var verts = cloud.Vertices;
        var path = Array.FindAll(mark.Path, i => (uint)i < verts.Count);
        if(path.Length == 0) return Array.Empty<MarkPoint[]>();
        if(!mark.Scratch) {
            var v = verts[path[0]];
            var normal = BodyMath.Unit(v.RestNormal, Vector3.UnitZ);
            var up = BodyMath.Unit(Vector3.UnitY - normal * normal.Y, Vector3.UnitZ);
            var across = Vector3.Cross(up, normal);
            var turn = Quaternion.CreateFromAxisAngle(normal, mark.Turn * BodyMath.Deg);
            var dents = new List<MarkPoint>();
            foreach(var (at, size) in BodyMath.BiteDents())
                if(MarkOn(cloud, v.Rest + Vector3.Transform(across * at.X + up * at.Y, turn), normal, size) is { } dent) dents.Add(dent);
            return new[] { dents.ToArray() };
        }
        // (four nails beside each other, across the way the hand went; the middle ones the longer)
        var spine = BodyMath.Even(Array.ConvertAll(path, i => verts[i].Rest), .010f, 22);
        if(spine.Count < 2) return Array.Empty<MarkPoint[]>();
        var facing = BodyMath.Unit(verts[path[path.Length / 2]].RestNormal, Vector3.UnitZ);
        var lines = new List<MarkPoint[]>(4);
        for(var nail = 0; nail < 4; nail++) {
            var line = new List<MarkPoint>();
            var (from, to) = nail switch { 0 => (.10f, .86f), 1 => (0f, 1f), 2 => (.03f, .97f), _ => (.16f, .80f) };
            for(var i = 0; i < spine.Count; i++) {
                var along = i / (spine.Count - 1f);
                if(along < from || along > to) continue;
                var way = BodyMath.Unit(spine[Math.Min(i + 1, spine.Count - 1)] - spine[Math.Max(i - 1, 0)], Vector3.UnitY);
                var near = verts[path[Math.Clamp((int)MathF.Round(along * (path.Length - 1)), 0, path.Length - 1)]];
                var out_ = BodyMath.Unit(near.RestNormal, facing);
                var beside = BodyMath.Unit(Vector3.Cross(out_, way), Vector3.UnitX) * ((nail - 1.5f) * .0125f);
                if(MarkOn(cloud, spine[i] + beside, out_, .0017f * BodyMath.ScratchThick((along - from) / (to - from))) is { } dab) line.Add(dab);
            }
            if(line.Count > 1) lines.Add(line.ToArray());
        }
        return lines.ToArray();
    }

    // ---------------------------------------------------------------- drawn (the bone update, last of all)

    private readonly SmokePuff[] forkDabs = new SmokePuff[ForkDabsMost];   // (At: in the world - RpSmokePublish puts them round its own anchor)
    private int forkDabCount;                                              // (as of last frame, until this one's are all there)
    private readonly HashSet<nint> forkSkinsRead = new();

    private unsafe void ApplyForkMarks() {
        var had = forkDabCount;
        forkDabCount = 0;
        var n = 0;
        var marks = forkMarks;
        if(marks.Length > 0 && Fork.MarksShown && CameraPosition(out var camera) && RpViewNow() is { } view) {
            var right = BodyMath.Unit(new Vector3(view.M11, view.M21, view.M31), Vector3.UnitX);   // (the camera's, in the world)
            var up = BodyMath.Unit(new Vector3(view.M12, view.M22, view.M32), Vector3.UnitY);
            var now = clock.Elapsed.TotalSeconds;
            var colour = EffectSprite.Colour(Fork.MarkColour);
            forkSkinsRead.Clear();
            for(var i = marks.Length - 1; i >= 0 && n < ForkDabsMost; i--) {   // (the newest first: they're the ones there's room for)
                var m = marks[i];
                if(m.Who == 0 || !ObjectAlive(m.Who) || !skins.TryGetValue(m.Who, out var cloud) || !cloud.Done || FarFromCamera(m.Who, ForkMarksWithin)) continue;
                if(forkSkinsRead.Add(m.Who)) ForkSkinAgain(m.Who);   // (as it's ended up this frame)
                if(m.Read != cloud.Read) (m.Lines, m.Read) = (MarkShape(m, cloud), cloud.Read);
                var pose = Pose(m.Who, out _);
                if(pose == null || pose->ModelInSync == 0 || !Root(m.Who, out var at, out var turn, out var scale)) continue;
                var strength = Fork.MarkStrength * BodyMath.MarkLeft((float)((now - m.At) / (Fork.MarkMinutes * 60)));
                if(strength > .02f) foreach(var line in m.Lines) MarkLine(BodyFor(m.Who), pose, cloud, line, m.Scratch, at, turn, scale);

                void MarkLine(Body body, hkaPose* posed, SkinCloud skin, MarkPoint[] line, bool joined, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale) {
                    var before = (At: Vector3.Zero, Size: 0f, There: false);
                    foreach(var dab in line) {
                        if(n >= ForkDabsMost) return;
                        if(!OwnPointNow(body, posed, skin, dab.Own, out var model, out var facing)) { before.There = false; continue; }
                        var out_ = BodyMath.Unit(Vector3.Transform(facing, rootTurn), Vector3.UnitY);
                        var here = rootAt + Vector3.Transform(model * rootScale, rootTurn);
                        var toEye = BodyMath.Unit(camera - here, out_);
                        // (seen from the side they'd stand off the skin: thinner there, none from behind)
                        var seen = BodyMath.Smooth((Vector3.Dot(out_, toEye) - .06f) / .34f);
                        here += out_ * (.0018f * rootScale.Y);
                        var size = dab.Size * rootScale.Y;
                        if(seen > .02f && (!joined || before.There)) {
                            var puff = new SmokePuff { At = here, Size = size, Thick = strength * seen * .62f, Own = colour, Stretch = 1, Light = .92f, Hot = 5 };
                            if(joined) {
                                var way = here - before.At;
                                float x = Vector3.Dot(way, right), y = Vector3.Dot(way, up), length = MathF.Sqrt(x * x + y * y);
                                puff.At = (here + before.At) * .5f;
                                puff.Size = (size + before.Size) * .5f;
                                puff.Turn = length > 1e-5f ? MathF.Atan2(-x, y) : 0f;   // (EffectVS: its long side is its own up, turned so)
                                puff.Stretch = MathF.Max(1f, (length * .5f + puff.Size * .8f) / MathF.Max(puff.Size, 1e-5f));
                            }
                            forkDabs[n++] = puff;
                        }
                        before = (here, size, true);
                    }
                }
            }
        }
        forkDabCount = n;
        if(n > 0 || had > 0) RpSmokePublish();   // (had > 0: the smoke's own step left it to this one - RpSmoke.cs)
    }

    // ---------------------------------------------------------------- biting

    private const int KissBites = 32;                                       // (in how someone kisses: with the teeth. An older client leaves it out: a kiss)
    private bool kissBiting;                                                // (yours, this one)
    private readonly Dictionary<string, DateTime> biteOnce = new();
    private readonly Dictionary<nint, float> biteShut = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint From, nint On, int Vertex, float Turn, Vector3 At)> forkBites = new();

    /// <summary>A pair's teeth on you: agreed to apart from their kisses.</summary>
    private bool BiteAccepted(string uid) => !outColdMe && !(kissDenied.TryGetValue(uid, out var until) && until > DateTime.UtcNow) &&
        (Fork.BitePairs.Contains(uid) || biteOnce.TryGetValue(uid, out var till) && till > DateTime.UtcNow);
    private bool MouthAccepted(RemotePlayer remote) => (remote.KissSounds & KissBites) != 0 ? BiteAccepted(remote.Uid) : KissAccepted(remote.Uid);
    private bool MouthAccepted(string uid) => remotes.TryGetValue(uid, out var remote) ? MouthAccepted(remote) : KissAccepted(uid);

    /// <summary>(The bone update, Kiss.cs) the teeth are there.</summary>
    private void BiteLands(nint from, nint on, int vertex, float turn, Vector3 at) { if(forkBites.Count < 8) forkBites.Enqueue((from, on, vertex, turn, at)); }

    private void ForkBit((nint From, nint On, int Vertex, float Turn, Vector3 At) bite) {
        PlaySoundOf("kiss_suckle", 22, bite.At, .55f, bite.From);
        // (a pair's own mark comes from them - and one of an actor of yours is only your screen's)
        if(SelfActor()?.Address != bite.From && !LocalOne(bite.From) || bite.Vertex < 0 || !ForkSkinOk(bite.On, bite.Vertex) || !ForkMarksOn(bite.On)) return;
        ForkMark(bite.On, false, new[] { bite.Vertex }, bite.Turn, string.Empty, ++forkMarkSeq);
    }

    /// <summary>(The bone update, after the mouths) whoever bites: the mouth open on the way in, shut on what's between the teeth.</summary>
    private void ApplyForkJaws() {
        if(kissWeight.Count == 0) { if(biteShut.Count > 0) biteShut.Clear(); return; }
        var dt = Math.Clamp(lastDt, 0f, .1f);
        foreach(var (who, w) in kissWeight) {
            if(!kissLast.TryGetValue(who, out var to) || (to.Sounds & KissBites) == 0 || mouthStates.ContainsKey(who) || !ObjectAlive(who) || FarFromCamera(who)) continue;
            biteShut.TryGetValue(who, out var shut);
            var on = kissSound.TryGetValue(who, out var landed) && landed.On && kissSeen.Contains(who);
            shut += ((on ? 1f : 0f) - shut) * BodyMath.Ease(dt, on ? 16f : 5f);
            biteShut[who] = shut;
            MouthPose(who, Fork.BiteOpen * BodyMath.Smooth(w * 1.5f) * (1f - .7f * shut), 0f);
        }
        if(biteShut.Count > 32) biteShut.Clear();
    }

    // ---------------------------------------------------------------- nails

    private readonly List<int>[] scratchPath = { new(), new() };
    private readonly SkinMark?[] scratchMark = new SkinMark?[2];
    private readonly (nint Who, int Read)[] scratchOn = new (nint, int)[2];

    /// <summary>(UI, every frame) your hand put down with Scratch on: its nails, and the way it goes over the skin.</summary>
    private void UpdateForkScratch() {
        var claws = 0;
        for(var side = 0; side < 2; side++) {
            var hold = hands[side];
            var resting = hold is { Releasing: false, Away: false, Slap: false, Leash: false } && ZoneDef.All[hold.Zone].Kind == ZoneKind.Skin;
            if(!resting) { scratchPath[side].Clear(); scratchMark[side] = null; continue; }
            if(ForkScratching && press?.Touch == hold) hold!.Claw = true;
            if(!hold!.Claw) continue;
            claws |= 1 << side;
            var vertex = hold.ClickedVertex;
            if(hold.Weight < .9f || hold.ClickedCloud is not { Done: true } cloud || (uint)vertex >= cloud.Vertices.Count || !ForkSkinOk(cloud, cloud.Vertices[vertex])) continue;
            var path = scratchPath[side];
            if(scratchOn[side] != (hold.Actor, cloud.Read)) { path.Clear(); scratchMark[side] = null; scratchOn[side] = (hold.Actor, cloud.Read); }
            if(path.Count > 0) {
                var went = Vector3.Distance(cloud.Vertices[path[^1]].Rest, cloud.Vertices[vertex].Rest);
                if(went < .014f) continue;
                if(went > .16f) { path.Clear(); scratchMark[side] = null; }   // (lifted off and put down somewhere else)
            }
            // (as long as one gets: the next goes on from its end)
            if(path.Count >= ForkPathMost) { var last = path[^1]; path.Clear(); path.Add(last); scratchMark[side] = null; }
            path.Add(vertex);
            if(path.Count < 2 || !ForkMarksOn(hold.Actor)) continue;
            if(scratchMark[side] is { } mark && Array.IndexOf(forkMarks, mark) >= 0) (mark.Path, mark.Read, mark.At) = (path.ToArray(), -1, clock.Elapsed.TotalSeconds);
            else scratchMark[side] = ForkMark(hold.Actor, true, path.ToArray(), 0f, string.Empty, ++forkMarkSeq);
        }
        forkMine.Claws = claws;
    }

    // (by side. Its l and r written here: another file's table may not be there yet when this one's made)
    private static readonly (string Bone, string Next, float Bend)[][] ForkClaw = Array.ConvertAll(new[] { "l", "r" }, side => Array.ConvertAll(new[] {
        ("j_hito_a_", "j_hito_b_", -9f), ("j_hito_b_", "iv_hito_c_", 30f), ("j_naka_a_", "j_naka_b_", -9f), ("j_naka_b_", "iv_naka_c_", 32f),
        ("j_kusu_a_", "j_kusu_b_", -9f), ("j_kusu_b_", "iv_kusu_c_", 32f), ("j_ko_a_", "j_ko_b_", -8f), ("j_ko_b_", "iv_ko_c_", 28f) }, c => (c.Item1 + side, c.Item2 + side, c.Item3)));
    private FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf[] clawBefore = Array.Empty<FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf>();

    /// <summary>(The bone update, the fingers as they lie) the fingertips dug in: the knuckles up, the ends down into the skin.</summary>
    private void ApplyForkClaws() {
        if(SelfActor() is { } me) ForkClaws(me.Address, hands, forkMine.Claws);
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && remote.Extras.Claws != 0 && ObjectAlive(remote.Owner) && !FarFromCamera(remote.Owner)) ForkClaws(remote.Owner, remote.Hands, remote.Extras.Claws);
    }

    private unsafe void ForkClaws(nint who, HandHold?[] set, int claws) {
        for(var side = 0; side < 2 && side < set.Length; side++) {
            if((claws >> side & 1) == 0 || set[side] is not { Releasing: false, Away: false } hold || hold.Weight < .05f) continue;
            var pose = Pose(who, out _);
            if(pose == null || pose->ModelInSync == 0 || !Root(who, out _, out var rootTurn, out _)) return;
            var body = HandBody(who);
            var hand = BoneIndex(body, pose, HandBone[side]);
            if(hand < 0) continue;
            var into = BodyMath.Unit(Vector3.Transform(-hold.OutwardWorld, Quaternion.Inverse(rootTurn)), -Vector3.UnitY);
            var tree = Subtree(body, pose, hand);
            if(clawBefore.Length < tree.Length) clawBefore = new FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf[tree.Length];
            var before = clawBefore;
            for(var i = 0; i < tree.Length; i++) { var bone = BoneAt(pose, tree[i], hkaPose.PropagateOrNot.DontPropagate); if(bone != null) before[i] = *bone; }
            reachTouched.Clear();
            foreach(var (name, next, bend) in ForkClaw[side]) {
                int joint = BoneIndex(body, pose, name), end = BoneIndex(body, pose, next);
                if(joint < 0 || !Read(pose, joint, out var at, out var turned)) continue;
                // (a body without the third finger bone: on along the second)
                var way = end >= 0 && Read(pose, end, out var tip, out _) ? tip - at : Vector3.Transform(Vector3.UnitX, turned) * .02f;
                var axis = Vector3.Cross(BodyMath.Unit(way, Vector3.UnitZ), into);
                if(axis.Length() < .12f) continue;
                RotateSubtree(body, pose, joint, at, Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), bend * BodyMath.Deg * MathF.Min(hold.Weight, 1f)), reachTouched);
            }
            // (the hands' own record of these bones kept true to what's drawn - as FingerFollow does)
            for(var i = 0; i < tree.Length; i++) {
                var bone = BoneAt(pose, tree[i], hkaPose.PropagateOrNot.DontPropagate);
                if(bone != null && body.Last.TryGetValue(tree[i], out var last) && last.Valid && SameBone(last.Result, before[i])) body.Last[tree[i]] = new Written { Valid = true, Base = last.Base, Result = *bone };
            }
        }
    }
}
