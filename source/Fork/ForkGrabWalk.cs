using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;

namespace GrabbySlappy;

// Grab, walking: whoever's taken hold of is walked along for real, in step with you - as on a leash, or hand in hand (LeadWalk.cs, WalkWithPair.cs), not
// only drawn bent after your hand. They keep the place they had against you when you took hold: ahead of you, beside you, facing as they did. You turn and
// they go round with you; pull them further than they bend and they step there.
//   - A pair: on their Leash permission - it's the same thing done to them, their character walked by their own game. Asked if they haven't ticked it. A no,
//     an older version, or "Pairs can move me" off: they're only bent, as with this off.
//   - They get free with "let go of everything", as off a leash. Not in a duty, PvP or GPose, nor mounted or carrying.
//   - An NPC, an actor of yours: on your screen, nobody to ask.
public sealed partial class Plugin {
    private const float GrabStepAfter = .15f, GrabFurthest = 2.2f;           // (m: pulled this much further than it was, they step after it; no further from you than this)
    private const int GrabWalkFrom = 2;                                      // (the fork's version that can be walked so: "v")

    /// <summary>What isn't anyone's place while this is on you (or them).</summary>
    private bool GrabWalkHere => Fork.GrabWalks && config.Enabled && config.LeadByHand && !Client.IsGPosing && !NoFollowHere && !CarryingNow && carriedByOwner == 0 && !SelfRiding();

    /// <summary>A hand of yours that has hold of someone else to walk them along (they may still have to say yes).</summary>
    private bool GrabLeadHold(HandHold? h, nint self) =>
        h is { Releasing: false, Away: false, Pull: not null, Weight: > PullOnceThere } && h.Actor != self && h.Actor != 0 && GrabWalkHere && !Mounted(h.Actor);

    private HandHold? MyGrabLeadOn(nint actor) {
        if(Objects.LocalPlayer is not { } self) return null;
        var real = PairOfCopy(actor) is var r and not 0 ? r : actor;
        foreach(var h in handsOwn) if(GrabLeadHold(h, self.Address) && (h!.Actor == actor || h.Actor == real || PairOfCopy(h.Actor) == real)) return h;
        return null;
    }

    /// <summary>This pair has hold of you to walk you along - whether you've said yes or not.</summary>
    private static bool GrabsMeAlong(RemotePlayer remote, nint self) {
        for(var side = 0; side < 2; side++) if((remote.Extras.PullWalks >> side & 1) != 0 && remote.Extras.Pulls[side] != null && remote.Hands[side] is { Releasing: false } h && h.Actor == self) return true;
        return false;
    }
    private bool GrabWalkAccepted(string uid) => Fork.MoveMe && PairTouchAllowed(uid) && IAcceptLeash(uid, false);
    private bool GrabWalksMe(RemotePlayer remote) => remote.Owner != 0 && SelfActor() is { } me && GrabsMeAlong(remote, me.Address) && GrabWalkAccepted(remote.Uid) && !SelfLalafell;
    /// <summary>...and you haven't: they're asking.</summary>
    private bool GrabWalkAsks(RemotePlayer remote, nint self) => remote.Owner != 0 && Fork.MoveMe && PairTouchAllowed(remote.Uid) && !SelfLalafell && GrabsMeAlong(remote, self) && !IAcceptLeash(remote.Uid, false);

    /// <summary>Agreed with this pair: yours on them and they take it, or theirs on you and you do.</summary>
    private bool GrabWalkAgreed(RemotePlayer remote) =>
        remote.Owner != 0 && (MyGrabLeadOn(remote.Owner) != null && GrabWalkTakes(remote) || GrabWalksMe(remote));
    private static bool GrabWalkTakes(RemotePlayer remote) => remote is { LeashAcceptsMe: true, LeashDeniesMe: false, Extras: { NotMoved: false, Version: >= GrabWalkFrom } };

    // ---------------------------------------------------------------- where they go (LeadWalk.cs)

    /// <summary>One of the led, by a grab: a while on. At: you; yaw: the way you face.</summary>
    private void GrabLedStep(LedOne l, HandHold hold, Vector3 at, float yaw, float dt) {
        var pull = hold.Pull!;
        if(!l.ByGrab || !ReferenceEquals(l.GrabOf, pull)) {
            // (as they stand and face against you now)
            (l.ByGrab, l.GrabOf) = (true, pull);
            (l.GrabSpot, l.GrabTurn, l.GrabFrom, l.GrabGoes) = (Vector3.Transform(Horizontal(l.At - at), Quaternion.CreateFromAxisAngle(Vector3.UnitY, -yaw)), WrapAngle(l.Facing - yaw), pull.At, false);
        }
        var before = l.At;
        var spot = at + Vector3.Transform(BodyMath.GrabSpot(l.GrabSpot, pull.At - l.GrabFrom, GrabStepAfter, GrabFurthest), Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw));
        var (to, goes) = BodyMath.InStep(Horizontal(l.At), Horizontal(spot), Horizontal(selfStep), selfVelocity.Length(), l.GrabGoes, dt);
        l.GrabGoes = goes;
        l.At = new Vector3(to.X, l.At.Y, to.Z);
        PushOffYou(l, at, Vector3.Transform(Vector3.UnitX, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)), MathF.Min(.32f, l.GrabSpot.Length()), hold.Side);
        l.At.Y = LedFeetY(l, dt);
        l.Moved = Vector3.Lerp(l.Moved, Horizontal(l.At - before) / dt, 1 - MathF.Exp(-dt * 8));
        l.Facing = TurnToward(l.Facing, yaw + l.GrabTurn, 7f * dt);
        (l.MimicAnim, l.FaceToFace, l.WasTrailing) = (0, false, false);
    }

    // ---------------------------------------------------------------- every frame (UI)

    // (whoever's walked along now, by any grab that's seen here: they stand on their own feet, only bent by it - read by the bone update)
    private volatile HashSet<nint> grabLedNow = new();
    private readonly Dictionary<nint, int> grabWalkSaid = new();             // (whom you've been told about: 1 asked, 2 walked along, 3 can't be)
    private bool grabWalkedSaid;

    private void UpdateForkGrabWalk() {
        HashSet<nint>? now = null;
        var self = Objects.LocalPlayer?.Address ?? 0;
        foreach(var h in handsOwn) {
            if(!GrabLeadHold(h, self)) continue;
            var who = h!.Actor;
            var pair = RemoteFor(who);
            var takes = pair == null ? !IsPlayer(who) || LocalOne(who) : GrabWalkTakes(pair);
            if(takes) (now ??= new()).Add(who);
            var say = takes ? 2 : pair == null || pair.LeashDeniesMe || pair.Extras.NotMoved || pair.Extras.Version < GrabWalkFrom ? 3 : 1;
            if(grabWalkSaid.TryGetValue(who, out var said) && said == say) continue;
            grabWalkSaid[who] = say;
            if(pair == null) continue;
            if(say == 1) Say($"[Steppy & Grabby] asked {NameOf(who)} - once they accept, they walk along with you.");
            if(say == 2 && said == 1) Say($"[Steppy & Grabby] {NameOf(who)} said yes - they walk along with you.");
            if(say == 3) Say($"[Steppy & Grabby] {NameOf(who)} isn't walked along: {(pair.Extras.Version < GrabWalkFrom ? "they need this version too" : pair.Extras.NotMoved ? "they've set that nobody moves them" : "they said no")}. Your grab only bends them.");
        }
        if(grabWalkSaid.Count > 0 && !ForkPullsAny) grabWalkSaid.Clear();
        var walked = false;
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || remote.Extras.PullWalks == 0) continue;
            for(var side = 0; side < 2; side++) {
                if((remote.Extras.PullWalks >> side & 1) == 0 || remote.Extras.Pulls[side] == null || remote.Hands[side] is not { Releasing: false } h || h.Actor == 0) continue;
                if(h.Actor == self) { if(!GrabWalksMe(remote)) continue; walked = true; }
                else if(RemoteFor(h.Actor) is not { Extras.NotMoved: false } other || !other.LeashAccepts.Contains(remote.Uid)) continue;
                (now ??= new()).Add(h.Actor);
            }
            if(walked && !grabWalkedSaid) { grabWalkedSaid = true; Say($"[Steppy & Grabby] {NameOf(remote.Owner)} walks you along. /slappy stop, or your let go key, gets you free."); }
        }
        if(!walked) grabWalkedSaid = false;
        if(now == null ? grabLedNow.Count > 0 : !now.SetEquals(grabLedNow)) grabLedNow = now ?? new();
    }
}
