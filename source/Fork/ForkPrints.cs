using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Aftertouch.Render;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// More that shows on skin, drawn as the marks are (ForkMarks.cs) and never on what's worn over it:
//   - Slapped red: one spot slapped over and over. Everyone's own screen counts the slaps it sees - nothing's sent for it.
//   - Lipstick: a kiss on skin leaves the kisser's, as their character has it on - or as they've set it.
//   - A bite, harder and harder as the mouse is drawn down: a gauge shows how much that skin takes. Past it, it bleeds.
// Not on genitals, not on a Lalafell or a child, and on a pair only as they've set it: as with every other mark.
public sealed partial class Plugin {
    private static Vector3? ColourOf(int packed) => packed is < 0 or > 0xFFFFFF ? null : new Vector3(packed >> 16 & 255, packed >> 8 & 255, packed & 255) / 255f;

    /// <summary>The colour of this one's blood, and how hard a bite their skin takes: as they've set it. (An NPC's: as it comes. An actor of yours: as yours.)</summary>
    private (Vector3 Blood, float Holds) ForkBloodOf(nint who) =>
        SelfActor()?.Address == who || LocalOne(who) ? (Fork.MarkColour, Fork.SkinHolds) : RemoteFor(who) is { } pair ? (pair.Extras.Blood, pair.Extras.SkinHolds) : (ForkSettings.Blood, .65f);

    // ---------------------------------------------------------------- slapped red

    private sealed class SlapSpot { public nint Who; public Vector3 Rest; public float Heat; public double At; public SkinMark? Mark; }
    private readonly List<SlapSpot> slapSpots = new();                      // (UI)
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Who, int Vertex, Vector3 At, Vector3 Out)> slapsAsked = new();   // (where on their skin that is: looked up in the bone update)
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Who, Vector3 Spot)> slapsLanded = new();
    private const float SlapSame = .075f;                                   // (m: nearer than this it's the same spot)
    private const int RedsEach = 6;

    private void ForkSlapped(RemotePlayer? by, in Target t, int vertex) =>
        ForkSlapped(by, t.Actor, ZoneDef.All[t.Zone].Kind, null, vertex, t.Centre, Vector3.Transform(t.Outward, t.RootRotation));

    /// <summary>A slap that's landed. By: a pair's (null: yours). Of: the reading of their skin the vertex is from (null: the one there is).</summary>
    private void ForkSlapped(RemotePlayer? by, nint who, ZoneKind kind, SkinCloud? of, int vertex, Vector3 at, Vector3 outward) {
        if(!Fork.SlapsRedden || !Fork.MarksShown || kind is ZoneKind.Penis or ZoneKind.Balls or ZoneKind.Hair or ZoneKind.Tail or ZoneKind.Ears || slapsAsked.Count >= 16) return;
        if(of != null && (!skins.TryGetValue(who, out var now) || now != of)) vertex = -1;
        if(by == null ? !ForkMarksOn(who) : !ForkTheirsMay(by, who) || (SelfActor()?.Address == who ? !Fork.MarksOnMe : RemoteFor(who) is { Extras.MarksOff: true })) return;
        slapsAsked.Enqueue((who, vertex, at, outward));
    }

    /// <summary>(The bone update) where on their skin, at rest, each slap has landed.</summary>
    private unsafe void ForkSlapsNow() {
        while(slapsAsked.TryDequeue(out var slap)) {
            if(!ObjectAlive(slap.Who) || !skins.TryGetValue(slap.Who, out var cloud) || !cloud.Done) continue;
            var on = slap.Vertex;
            if((uint)on >= cloud.Vertices.Count) {
                var pose = Pose(slap.Who, out _);
                if(pose == null || pose->ModelInSync == 0 || !Root(slap.Who, out var root, out var turn, out var scale)) continue;
                ForkSkinAgain(slap.Who);
                var body = BodyFor(slap.Who);
                var back = Quaternion.Inverse(turn);
                Vector3 at = Vector3.Transform(slap.At - root, back) / scale, way = Vector3.Transform(slap.Out, back);
                on = -1;
                var best = .22f * .22f;
                // (a part's circle is in the middle of it: the skin nearest that, on the side it was hit)
                for(var i = 0; i < cloud.Vertices.Count; i += 2) {
                    if(!SkinPointNow(body, pose, cloud, cloud.Vertices[i], out var here, out var faces)) continue;
                    var far = Vector3.DistanceSquared(here, at);
                    if(far >= best || Vector3.Dot(faces, way) < .35f || !ForkSkinOk(cloud, cloud.Vertices[i])) continue;
                    (best, on) = (far, i);
                }
                if(on < 0) continue;
            }
            if(ForkSkinOk(cloud, cloud.Vertices[on]) && slapsLanded.Count < 16) slapsLanded.Enqueue((slap.Who, cloud.Vertices[on].Rest));
        }
    }

    /// <summary>(UI) one more slap there: hotter - and past so many, red.</summary>
    private void ForkSlapAt(nint who, Vector3 rest) {
        var now = clock.Elapsed.TotalSeconds;
        SlapSpot? spot = null;
        foreach(var one in slapSpots) if(one.Who == who && Vector3.Distance(one.Rest, rest) is var far && far < SlapSame && (spot == null || far < Vector3.Distance(spot.Rest, rest))) spot = one;
        if(spot == null) {
            if(slapSpots.Count >= 48) slapSpots.RemoveAt(0);
            slapSpots.Add(spot = new() { Who = who, Rest = rest, At = now });
        }
        (spot.Heat, spot.At) = (BodyMath.SlapHeat(spot.Heat, (float)(now - spot.At)) + 1f, now);
        var red = BodyMath.SlapRed(spot.Heat, Fork.RedAfter);
        if(!(red > 0f)) return;
        // (as red as it's been, till that's faded - and the time it takes from the last slap on)
        if(spot.Mark is { } mark && Array.IndexOf(forkMarks, mark) >= 0) {
            var left = BodyMath.MarkLeft((float)((now - mark.At) / (Fork.MarkMinutes * 60)));
            (mark.Hard, mark.At) = (MathF.Max(mark.Hard * left, red), now);
            return;
        }
        var reds = Array.FindAll(forkMarks, m => m.Red && m.Who == who);
        if(reds.Length >= RedsEach) forkMarks = Array.FindAll(forkMarks, m => m != reds[0]);
        spot.Mark = ForkMark(new SkinMark { Who = who, Seq = ++forkMarkSeq, Red = true, RestAt = spot.Rest, Hard = red });
    }

    /// <summary>(UI, every frame) slaps and kisses that have landed.</summary>
    private void UpdateForkPrints() {
        while(slapsLanded.TryDequeue(out var slap)) ForkSlapAt(slap.Who, slap.Spot);
        while(forkKisses.TryDequeue(out var kiss)) ForkKissed(kiss);
        var now = clock.Elapsed.TotalSeconds;
        for(var i = slapSpots.Count - 1; i >= 0; i--) if(!ObjectAlive(slapSpots[i].Who) || BodyMath.SlapHeat(slapSpots[i].Heat, (float)(now - slapSpots[i].At)) < .2f) slapSpots.RemoveAt(i);
    }

    // ---------------------------------------------------------------- lipstick

    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint From, nint On, int Vertex, float Turn, Vector3? Worn)> forkKisses = new();

    /// <summary>(The bone update, Kiss.cs) a kiss is there, on skin.</summary>
    private void KissLands(nint from, nint on, int vertex, float turn) {
        // (a pair's comes from them)
        if(Fork.LipMarks == 2 || forkKisses.Count >= 8 || SelfActor()?.Address != from && !LocalOne(from)) return;
        forkKisses.Enqueue((from, on, vertex, turn, LipstickOn(from)));
    }

    private void ForkKissed((nint From, nint On, int Vertex, float Turn, Vector3? Worn) kiss) {
        if((Fork.LipMarks == 1 && SelfActor()?.Address == kiss.From ? Fork.LipColour : kiss.Worn) is not { } colour || !ForkSkinOk(kiss.On, kiss.Vertex) || !ForkMarksOn(kiss.On)) return;
        ForkMark(new SkinMark { Who = kiss.On, Seq = ++forkMarkSeq, Path = new[] { kiss.Vertex }, Turn = kiss.Turn, Lips = true, Tint = colour });
    }

    /// <summary>The lipstick someone's drawn with, whatever put it there (the game, Glamourer). Null: none.</summary>
    private static unsafe Vector3? LipstickOn(nint who) {
        var drawn = (CharacterBase*)((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who)->DrawObject;
        if(drawn == null || drawn->GetModelType() != CharacterBase.ModelType.Human) return null;
        var human = (Human*)drawn;
        // (a Hrothgar's: that number's their fur)
        if(human->Customize.Race == 7 || !human->Customize.Lipstick || human->CustomizeParameterCBuffer == null) return null;
        var look = human->CustomizeParameterTypedCBuffer.TryGetBuffer();
        if(look.Length == 0) return null;
        var c = look[0].LipColor;
        if(!(c.W > .04f) || !float.IsFinite(c.X + c.Y + c.Z)) return null;
        // (kept squared there)
        return new Vector3(MathF.Sqrt(Math.Clamp(c.X, 0f, 1f)), MathF.Sqrt(Math.Clamp(c.Y, 0f, 1f)), MathF.Sqrt(Math.Clamp(c.Z, 0f, 1f)));
    }

    private void ForkLipsState(StringBuilder text, double now) {
        var sent = 0;
        for(var i = forkMarks.Length - 1; i >= 0 && sent < ForkMarksSent; i--) {
            var m = forkMarks[i];
            if(!m.Lips || m.From.Length > 0 || m.Ident.Length == 0 || m.Path.Length == 0 || now - m.At > ForkMarkSentFor) continue;
            text.Append(sent++ == 0 ? ",\"l\":[" : ",").Append('[').Append(m.Seq).Append(",\"").Append(m.Ident).Append("\",").Append(m.Path[0]).Append(',').Append((int)MathF.Round(m.Turn)).Append(',').Append((int)EffectSprite.Colour(m.Tint)).Append(']');
        }
        if(sent > 0) text.Append(']');
    }

    private void ReceiveForkLips(RemotePlayer remote, JsonElement x) {
        if(!x.TryGetProperty("l", out var list) || list.ValueKind != JsonValueKind.Array) return;
        var read = 0;
        foreach(var one in list.EnumerateArray()) {
            if(++read > ForkMarksSent) break;
            if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() != 5 || one[1].ValueKind != JsonValueKind.String || !Whole(one[0], out var seq) || !Whole(one[2], out var vertex) || !Whole(one[3], out var turn) || !Whole(one[4], out var packed) ||
               vertex is < 0 or >= 1000000 || ColourOf(packed) is not { } colour || !TakesForkMark(remote, one[1].GetString() ?? string.Empty, seq, true, out var whom)) continue;
            ForkMark(new SkinMark { Who = whom, From = remote.Uid, Seq = seq, Path = new[] { vertex }, Turn = Math.Clamp(turn, -180, 180), Lips = true, Tint = colour });
        }
        static bool Whole(JsonElement e, out int n) { n = 0; return e.ValueKind == JsonValueKind.Number && e.NumInt32(out n); }
    }

    // ---------------------------------------------------------------- a bite, how hard

    private SkinMark? biteMine;                  // (yours, while your teeth are still in it)
    private float biteHard, biteBrokeFor;        // (how hard now; how long since it gave: for the gauge)
    private bool biteWas;

    /// <summary>(UI, Kiss.cs, inside its window over the screen) the mouse drawn down: harder. And the gauge.</summary>
    private void ForkBiteInput(ImDrawListPtr draw, Vector2 mouse, bool down) {
        if(kissMine is not { } on || on.Vertex < 0) { biteWas = false; return; }
        if(!biteWas) (biteWas, biteHard, biteBrokeFor) = (true, BodyMath.BiteHard(0f), -1f);
        if(down) biteHard = BodyMath.BiteHard((mouse.Y - kissPressMouse.Y) / (190f * UiScale));
        ForkBiteGauge(draw, mouse, ForkMarksOn(on.Actor) ? ForkBloodOf(on.Actor).Holds : 1f, ForkBloodOf(on.Actor).Blood);
    }

    /// <summary>(UI, every frame) the mark your teeth are making: as deep as they've been.</summary>
    private void UpdateForkBite() {
        if(!kissBiting || kissMine is not { } on) { biteMine = null; biteWas = false; return; }
        if(biteMine is not { } mark) return;
        if(mark.Who != on.Actor) { biteMine = null; return; }
        if(biteHard <= mark.Hard + .004f) return;
        mark.Hard = biteHard;
        mark.At = clock.Elapsed.TotalSeconds;
    }

    /// <summary>Beside the mouse: how hard you bite, where that skin gives, and whether it has.</summary>
    private void ForkBiteGauge(ImDrawListPtr draw, Vector2 mouse, float holds, Vector3 blood) {
        var u = UiScale;
        float wide = 12f * u, high = 128f * u;
        var bottom = mouse + new Vector2(34f * u, high * .5f);
        var top = bottom + new Vector2(wide, -high);
        var breaks = holds < .995f;
        var hard = biteMine == null ? 0f : biteHard;
        var broken = breaks && biteMine != null && biteMine.Hard >= holds;
        // (how near it is to giving: green, amber, red)
        var strain = Math.Clamp(hard / MathF.Max(breaks ? holds : 1.2f, .01f), 0f, 1f);
        var colour = strain < .6f ? Vector3.Lerp(new(.36f, .80f, .47f), new(.96f, .76f, .26f), strain / .6f) : Vector3.Lerp(new(.96f, .76f, .26f), new(.93f, .24f, .20f), (strain - .6f) / .4f);
        if(broken) colour = blood;
        static uint Ink(Vector3 c, float a) => ImGui.ColorConvertFloat4ToU32(new Vector4(c, a));
        draw.AddRectFilled(new Vector2(bottom.X - 3f * u, top.Y - 3f * u), new Vector2(top.X + 3f * u, bottom.Y + 3f * u), 0xB0101014, 5f * u);
        // (at its limit it shakes)
        var shake = strain > .85f && !broken && hard > 0f ? MathF.Sin((float)clock.Elapsed.TotalSeconds * 55f) * u * (strain - .85f) * 9f : 0f;
        draw.AddRectFilled(new Vector2(bottom.X + shake, bottom.Y - high * hard), new Vector2(top.X + shake, bottom.Y), Ink(colour, .95f), 3f * u);
        if(breaks) {
            var y = bottom.Y - high * holds;
            draw.AddLine(new Vector2(bottom.X - 5f * u, y), new Vector2(top.X + 5f * u, y), 0xFFFFFFFF, 2f * u);
        }
        draw.AddRect(new Vector2(bottom.X - 3f * u, top.Y - 3f * u), new Vector2(top.X + 3f * u, bottom.Y + 3f * u), broken ? Ink(blood, 1f) : 0x60FFFFFFu, 5f * u);
        void Say(string text, float y, uint ink) {
            var at = new Vector2(top.X + 10f * u, y);
            draw.AddText(at + new Vector2(1f, 1f), 0xC0000000, text);
            draw.AddText(at, ink, text);
        }
        var line = ImGui.GetTextLineHeight();
        Say($"Bite {hard * 100f:0}%", bottom.Y - line, 0xFFFFFFFF);
        if(broken) Say("Bleeding", bottom.Y - high * holds - line * .5f, 0xFFFFFFFF);
        else if(breaks) Say(strain > .85f ? "About to break" : "Skin breaks", bottom.Y - high * holds - line * .5f, strain > .85f ? 0xFF50A0FFu : 0xC0FFFFFFu);
        else Say("Won't bleed", top.Y, 0xA0FFFFFFu);
        // (it gives: a ring, going out)
        if(broken && biteBrokeFor < 0f) biteBrokeFor = 0f;
        if(broken && biteBrokeFor < .45f) {
            biteBrokeFor += MathF.Min(ImGui.GetIO().DeltaTime, .1f);
            var t = Math.Clamp(biteBrokeFor / .45f, 0f, 1f);
            draw.AddCircle(mouse, (10f + 34f * t) * u, Ink(blood, 1f - t), 32, 3f * u);
        }
    }

    // ---------------------------------------------------------------- blood

    /// <summary>(The bone update) a bite that's harder than that skin takes: it runs - down, as they're stood or lie at that moment, over bare skin only.</summary>
    private unsafe void ForkBleeds(SkinMark m, Body body, hkaPose* pose, SkinCloud cloud, float holds, double now) {
        var much = BodyMath.Bleeds(m.Hard, holds);
        if(much <= 0f || m.From0 < 0) { m.Bleeds = 0f; return; }
        if(!m.Bled) {
            var v = cloud.Vertices[m.From0];
            if(!Root(m.Who, out _, out var turn, out _) || !SkinPointNow(body, pose, cloud, v, out var at, out _)) return;
            var way = Vector3.Transform(-Vector3.UnitY, Quaternion.Inverse(turn));
            if(!RestFrom(body, pose, cloud, v, at, out var here) || !RestFrom(body, pose, cloud, v, at + way * .01f, out var there)) return;
            (m.Bled, m.BledAt, m.Down) = (true, now, BodyMath.Unit(there - here, -Vector3.UnitY));
        }
        // (more of it as it goes deeper, a step at a time)
        if(m.BleedsRead == cloud.Read && much < m.Bleeds + .12f && m.Bleeds > 0f) return;
        (m.Bleeds, m.BleedsRead) = (MathF.Max(much, m.Bleeds), cloud.Read);
        m.Trickles = TrickleShape(cloud, cloud.Vertices[m.From0], m.Down, m.Turn, m.Bleeds);
    }

    /// <summary>Where it runs: from the teeth's dents on down over the skin, till there's something worn over it, or no more of it.</summary>
    private static MarkPoint[][] TrickleShape(SkinCloud cloud, SkinVertex v, Vector3 down, float turned, float much) {
        var normal = BodyMath.Unit(v.RestNormal, Vector3.UnitZ);
        var up = BodyMath.Unit(Vector3.UnitY - normal * normal.Y, Vector3.UnitZ);
        var across = Vector3.Cross(up, normal);
        var turn = Quaternion.CreateFromAxisAngle(normal, turned * BodyMath.Deg);
        var runs = new List<MarkPoint[]>();
        // (which dents, and how far each goes, of the longest)
        Span<(int Dent, float Long)> from = stackalloc (int, float)[] { (8, 1f), (12, .72f), (10, .46f), (5, .60f), (1, .38f) };
        var dents = BodyMath.BiteDents();
        var many = 2 + (int)MathF.Round(3f * much);
        for(var i = 0; i < many && i < from.Length; i++) {
            var (at, _) = dents[from[i].Dent];
            var spot = v.Rest + Vector3.Transform(across * at.X + up * at.Y, turn);
            var facing = normal;
            const float step = .0042f;
            var steps = Math.Clamp((int)MathF.Round((.022f + .070f * much) * from[i].Long / step), 2, 24);
            var line = new List<MarkPoint>(steps + 1);
            for(var s = 0; s <= steps; s++) {
                var along = s / (float)steps;
                // (thinner on its way, a drop at its end)
                var size = (.0011f + .0008f * much) * (1f - .45f * along) * (s >= steps - 1 ? 1.75f : 1f);
                if(MarkOn(cloud, spot, facing, size) is not { } dab) break;
                line.Add(dab);
                facing = dab.Own.RestNormal;
                var way = down - facing * Vector3.Dot(down, facing);
                if(way.Length() < .16f) break;                                // (level there: it stays where it is)
                way = Vector3.Normalize(way);
                spot = dab.Own.Rest + (way + Vector3.Cross(facing, way) * (.24f * MathF.Sin(s * .9f + i * 2.1f))) * step;
            }
            if(line.Count > 1) runs.Add(line.ToArray());
        }
        return runs.ToArray();
    }
}
