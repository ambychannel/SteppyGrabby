using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Numerics;

namespace GrabbySlappy;

// Locked in place: someone who's been moved with Grab stays as they've been put, instead of going back once they're let go of - till it's unlocked.
// Still locked they can be moved on: they stay where they're let go of then.
//   - Either of you locks and unlocks either of you: the last one to say so has it. Each lock has a number, higher than any before it.
//   - On whoever Grab may go on: a pair whose touch isn't taken, or who has it set that nobody moves them, isn't locked - and your own is always yours to undo.
//   - How they're put goes along with it: everyone sees the same. Whoever's locked says so too, so it holds when the one who did it has gone.
public sealed partial class Plugin {
    /// <summary>One body's lock. Never changed, only another put in its place: the bone update reads it too. Put: how they're put (null: not looked at yet).</summary>
    private sealed record BodyLock(nint Who, string Ident, int Number, bool On, string? Put, bool Mine, double At);
    /// <summary>The same as a pair says it.</summary>
    private readonly record struct LockSaid(string Ident, int Number, string Put);

    private const int LocksMost = 24, LocksSent = 3;
    private const double UnlockSaidFor = 25;                     // (s: an unlock goes along that long)
    private volatile BodyLock[] forkLocks = Array.Empty<BodyLock>();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Who, string Put)> forkLockPuts = new();   // (the bone update's: how someone's put)

    private BodyLock? ForkLockOf(nint who, string ident) {
        foreach(var one in forkLocks) if(ident.Length > 0 ? one.Ident == ident : one.Who == who && one.Ident.Length == 0) return one;
        return null;
    }
    private string ForkIdent(nint who) => SelfActor() is { } me && me.Address == who ? MyIdent() : IdentOf(who) ?? string.Empty;
    internal bool ForkLocked(nint who) => who != 0 && ForkLockOf(who, ForkIdent(who)) is { On: true };

    private void ForkLockSet(BodyLock to) {
        var all = new List<BodyLock>(forkLocks);
        all.RemoveAll(one => to.Ident.Length > 0 ? one.Ident == to.Ident : one.Who == to.Who && one.Ident.Length == 0);
        all.Add(to);
        if(all.Count > LocksMost) all.RemoveRange(0, all.Count - LocksMost);
        forkLocks = all.ToArray();
    }

    /// <summary>The next number: above every one there's been for them - and above any from before the plugin was last loaded, by the clock.</summary>
    private static int LockNumber(int last) => Math.Max(last + 1, (int)Math.Clamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1_790_000_000, 1, int.MaxValue / 2));

    /// <summary>You lock someone as they are now, or unlock them.</summary>
    internal void ForkLockToggle(nint who) {
        if(who == 0) { Say("[Steppy & Grabby] nobody to lock: take hold of someone, or target them."); return; }
        var ident = ForkIdent(who);
        var had = ForkLockOf(who, ident);
        var self = SelfActor()?.Address == who;
        if(had is not { On: true } && !self && (!ForkMay(who) || RemoteFor(who) is { Extras.NotMoved: true })) { Say($"[Steppy & Grabby] {NameOf(who)} can't be moved, or locked."); return; }
        ForkLockSet(new(who, ident, LockNumber(had?.Number ?? 0), had is not { On: true }, null, true, clock.Elapsed.TotalSeconds));
    }

    /// <summary>Who the lock's for: whoever a hand of yours has hold of, then your target. 0: nobody.</summary>
    internal nint ForkLockThem() {
        var me = SelfActor()?.Address ?? 0;
        for(var pulls = 0; pulls < 2; pulls++)
            foreach(var hold in handsOwn) if(hold is { Releasing: false, Away: false } && (pulls == 1 || hold.Pull != null) && hold.Actor != me && hold.Actor != 0 && ForkMay(hold.Actor)) return hold.Actor;
        return Targets.Target is { } target && target.Address != me && (ForkLocked(target.Address) || ForkMay(target.Address)) ? target.Address : 0;
    }

    /// <summary>The key: whoever you have hold of, or your target - nobody: you.</summary>
    private void UpdateForkLockKey() {
        var down = CapturingKey == 0 && HotDown("stay", Fork.LockKey);
        var pressed = down && !forkLockKeyWas;
        forkLockKeyWas = down;
        if(pressed && !typingNow) ForkLockToggle(ForkLockThem() is var them and not 0 ? them : SelfActor()?.Address ?? 0);
    }
    private bool forkLockKeyWas;

    /// <summary>(Let go of everything) you, unlocked - and with <paramref name="all"/>, the lot forgotten.</summary>
    private void ForkLocksOff(bool all) {
        if(all) { forkLocks = Array.Empty<BodyLock>(); return; }
        if(SelfActor() is { } me && ForkLocked(me.Address)) ForkLockToggle(me.Address);
    }

    /// <summary>(UI, every frame) what pairs say, how someone's put, and what's over.</summary>
    private void UpdateForkLocks() {
        UpdateForkLockKey();
        while(forkLockPuts.TryDequeue(out var put))
            if(ForkLockOf(put.Who, ForkIdent(put.Who)) is { On: true } on && on.Put != put.Put)
                // (first looked at: that lock's. Moved since: a new one, so nobody goes on with the one before)
                ForkLockSet(on with { Who = put.Who, Put = put.Put, Mine = true, Number = on.Put == null ? on.Number : LockNumber(on.Number), At = clock.Elapsed.TotalSeconds });
        var now = clock.Elapsed.TotalSeconds;
        var mine = MyIdent();
        var self = SelfActor()?.Address ?? 0;
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0) continue;
            foreach(var said in remote.Extras.Locks) {
                var known = ForkLockOf(0, said.Ident);
                if(known != null && said.Number <= known.Number && !(said.Number == known.Number && known.On && said.Put.Length > 0 && string.CompareOrdinal(said.Put, known.Put ?? string.Empty) > 0)) continue;
                var whom = said.Ident == mine ? self : byIdent.TryGetValue(said.Ident, out var found) ? found : 0;
                // (an unlock's always taken. Locked: as their grab would move that one)
                if(said.Put.Length > 0 && (!ForkTheirsMay(remote, whom) || (whom == self ? !Fork.MoveMe : whom != remote.Owner && RemoteFor(whom) is { Extras.NotMoved: true }))) continue;
                if(said.Put.Length == 0 && known is not { On: true }) continue;
                if(whom == self && (known is { On: true }) != said.Put.Length > 0) Say($"[Steppy & Grabby] {NameOf(remote.Owner)} {(said.Put.Length > 0 ? "locked you in place. /slappy stay me undoes it." : "unlocked you.")}");
                ForkLockSet(new(whom, said.Ident, said.Number, said.Put.Length > 0, said.Put.Length > 0 ? said.Put : null, said.Ident == mine, now));
            }
        }
        if(forkLocks.Length == 0) return;
        var changed = false;
        var all = new List<BodyLock>(forkLocks);
        for(var i = all.Count - 1; i >= 0; i--) {
            var one = all[i];
            if(one.Ident.Length > 0 && (one.Ident == mine || !ObjectAlive(one.Who)) && (one.Ident == mine ? self : byIdent.TryGetValue(one.Ident, out var again) ? again : 0) is var who && who != one.Who) { one = all[i] = one with { Who = who }; changed = true; }
            // (undone and everyone's heard; or nobody near says it any more: whoever did has gone, and so has the one it's on, or it's off there)
            var over = !one.On ? now - one.At > UnlockSaidFor : !one.Mine && now - one.At > 5 && !LockHeard(one) || !ObjectAlive(one.Who) && now - one.At > 60 ||
                one.On && one.Who != 0 && one.Who == self && !one.Mine && !Fork.MoveMe || one.On && one.Ident.Length == 0 && !ObjectAlive(one.Who);
            if(!over) continue;
            all.RemoveAt(i);
            changed = true;
        }
        if(changed) forkLocks = all.ToArray();

        bool LockHeard(BodyLock one) {
            foreach(var remote in remotes.Values) if(remote.Owner != 0) foreach(var said in remote.Extras.Locks) if(said.Ident == one.Ident && said.Number == one.Number) return true;
            return false;
        }
    }

    // ---------------------------------------------------------------- the bone update (ForkGrab.cs)

    /// <summary>Whoever's locked is posed too, held or not.</summary>
    private void ForkLockedToo() {
        foreach(var one in forkLocks) if(one.On && one.Who != 0 && !forkPulled.ContainsKey(one.Who) && ObjectAlive(one.Who) && !PassedOut(one.Who)) forkPulled[one.Who] = new PulledBody();
    }

    /// <summary>One body as its lock has it now. False: not locked.</summary>
    private bool ForkLockedAs(nint who, PulledBody s) {
        BodyLock? on = null;
        foreach(var one in forkLocks) if(one.On && one.Who == who) on = one;
        if(on == null) { if(s.Lock != 0) ForkLockGone(s); return false; }
        if(s.Lock == on.Number) return true;
        s.Lock = on.Number;
        if(on.Put is { } put && LockRead(put) is { } numbers) ForkLockPut(s, numbers);
        else { ForkLockNow(s); if(forkLockPuts.Count < 16) forkLockPuts.Enqueue((who, LockPacked(s))); }
        return true;
    }

    /// <summary>Moved on while it's locked, by a hand of yours that's let go of them now: that's how they're put from here on.</summary>
    private void ForkLockMoved(nint who, PulledBody s, bool held) {
        if(held) { foreach(var (hold, _, _) in forkPullsNow) s.ByMe |= hold.Actor == who && (ReferenceEquals(hold, handsOwn[0]) || ReferenceEquals(hold, handsOwn[1])); return; }
        if(!s.WasHeld) return;
        if(s.ByMe && forkLockPuts.Count < 16) forkLockPuts.Enqueue((who, LockPacked(s)));
        s.ByMe = false;
    }

    private static void ForkLockNow(PulledBody s) {
        s.Body.Keep();
        s.Feet.Keep();
        foreach(var limb in s.Limbs) if(limb.On) limb.Keep();
    }
    private static void ForkLockGone(PulledBody s) {
        s.Lock = 0;
        s.Body.Unlock();
        s.Feet.Unlock();
        foreach(var limb in s.Limbs) limb.Locked = false;
    }

    // ---- how someone's put, as numbers: every joint, where the two feet stand, then each limb that isn't as it hangs

    private const int PutNumbers = BodyPull.Numbers + 4;
    private const int LimbNumbers = 6;
    private static string LockPacked(PulledBody s) {
        var bytes = new List<byte>(96);
        void Add(float v) { var n = (short)Math.Clamp(MathF.Round(v * 1000f), -32000, 32000); bytes.Add((byte)n); bytes.Add((byte)(n >> 8)); }
        foreach(var v in s.Body.Kept) Add(v);
        for(var side = 0; side < 2; side++) { Add(s.Feet.Kept(side).X); Add(s.Feet.Kept(side).Z); }
        var which = 0;
        for(var i = 0; i < 4; i++) if(s.Limbs[i] is { On: true, Locked: true }) which |= 1 << i;
        bytes.Add((byte)which);
        for(var i = 0; i < 4; i++) {
            if((which >> i & 1) == 0) continue;
            var (a, b) = (s.Limbs[i].KeptUpper, s.Limbs[i].KeptBend);
            Add(a.X); Add(a.Y); Add(a.Z); Add(b.X); Add(b.Y); Add(b.Z);
        }
        return Convert.ToBase64String(bytes.ToArray());
    }

    /// <summary>...and back: the joints' numbers, which limbs, theirs. Null: not one of those.</summary>
    private static float[]? LockRead(string text) {
        if(text.Length is 0 or > 180) return null;
        var bytes = new byte[text.Length];
        if(!Convert.TryFromBase64String(text, bytes, out var length)) return null;
        const int joints = PutNumbers * 2;
        if(length <= joints || bytes[joints] > 15) return null;
        int which = bytes[joints], limbs = BitOperations.PopCount((uint)which);
        if(length != joints + 1 + limbs * LimbNumbers * 2) return null;
        var numbers = new float[PutNumbers + 1 + limbs * LimbNumbers];
        for(int i = 0, at = 0; i < numbers.Length; i++) {
            if(i == PutNumbers) { numbers[i] = which; at++; continue; }
            numbers[i] = (short)(bytes[at] | bytes[at + 1] << 8) / 1000f;
            at += 2;
        }
        for(var i = PutNumbers + 1; i < numbers.Length; i++) numbers[i] = Math.Clamp(numbers[i], -7f, 7f);
        return numbers;
    }

    private static void ForkLockPut(PulledBody s, float[] numbers) {
        s.Body.Keep(numbers.AsSpan(0, BodyPull.Numbers));
        const int feet = BodyPull.Numbers;
        s.Feet.Keep(new(Math.Clamp(numbers[feet], -4f, 4f), 0, Math.Clamp(numbers[feet + 1], -4f, 4f)), new(Math.Clamp(numbers[feet + 2], -4f, 4f), 0, Math.Clamp(numbers[feet + 3], -4f, 4f)));
        var which = (int)numbers[PutNumbers];
        var at = PutNumbers + 1;
        for(var i = 0; i < 4; i++) {
            if((which >> i & 1) == 0) { s.Limbs[i].Locked = false; continue; }
            s.Limbs[i].Keep(new(numbers[at], numbers[at + 1], numbers[at + 2]), new(numbers[at + 3], numbers[at + 4], numbers[at + 5]));
            at += LimbNumbers;
        }
    }

    // ---------------------------------------------------------------- sent, received (ForkState.cs)

    private void ForkLocksState(StringBuilder text) {
        var n = 0;
        var now = clock.Elapsed.TotalSeconds;
        var locks = forkLocks;
        for(var i = locks.Length - 1; i >= 0 && n < LocksSent; i--) {
            var one = locks[i];
            if(!one.Mine || one.Ident.Length == 0 || one.On && one.Put == null || !one.On && now - one.At > UnlockSaidFor) continue;
            text.Append(n++ == 0 ? ",\"lk\":[" : ",").Append("[\"").Append(one.Ident).Append("\",").Append(one.Number).Append(",\"").Append(one.On ? one.Put : string.Empty).Append("\"]");
        }
        if(n > 0) text.Append(']');
    }

    private static void ReceiveForkLocks(BodyExtras to, JsonElement x) {
        to.Locks = Array.Empty<LockSaid>();
        if(!x.TryGetProperty("lk", out var list) || list.ValueKind != JsonValueKind.Array) return;
        List<LockSaid>? said = null;
        foreach(var one in list.EnumerateArray()) {
            if(said?.Count >= LocksSent) break;
            if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() != 3 || one[0].ValueKind != JsonValueKind.String || one[1].ValueKind != JsonValueKind.Number || one[2].ValueKind != JsonValueKind.String ||
               one[0].GetString() is not { Length: > 0 and <= 96 } ident || !one[1].NumInt32(out var number) || number is <= 0 or > int.MaxValue / 2 + 1_000_000 || one[2].GetString() is not { Length: <= 180 } put) continue;
            if(put.Length > 0 && LockRead(put) == null) continue;
            (said ??= new()).Add(new(ident, number, put));
        }
        if(said != null) to.Locks = said.ToArray();
    }
}
