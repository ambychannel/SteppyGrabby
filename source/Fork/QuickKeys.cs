using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

// On the Quick Bar, what only had a key before (Keys), what the fork adds (Moves), and command buttons of your own (Commands).
// A key that's pressed: a click presses it. A key that's held: a click holds it down for you until the next one.
public sealed partial class Plugin {
    // (looked at from the bone update too: safe from both sides)
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> quickLatched = new();   // (held down from the bar)
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> quickPulse = new();      // (pressed from it: down till after this frame)

    /// <summary>A key setting, or its button: down now.</summary>
    internal static bool HotDown(string id, int combo) =>
        quickLatched.ContainsKey(id) || quickPulse.TryGetValue(id, out var till) && ImGui.GetFrameCount() <= till || combo != 0 && ComboDown(combo);

    private static void HotPress(string id) => quickPulse[id] = ImGui.GetFrameCount() + 1;   // (the bar's drawn last: seen by the next frame's look at the keys, and gone after it)

    private void HotLatch(string id) {
        if(quickLatched.TryRemove(id, out _)) return;
        // (one thing for the mouse at a time)
        if(id is "grab" or "group" or "kiss") foreach(var other in new[] { "grab", "group", "kiss" }) quickLatched.TryRemove(other, out _);
        if(id is "crouch" or "bend") foreach(var other in new[] { "crouch", "bend" }) quickLatched.TryRemove(other, out _);
        quickLatched[id] = 1;
    }

    /// <summary>Held from a bar that's gone (a fight, a cutscene, switched off): let go - there'd be no button left to do it with.</summary>
    private void UpdateQuickLatches() { if(!quickLatched.IsEmpty && !QuickBarShown()) quickLatched.Clear(); }

    private bool HotHeld(string id) => quickLatched.ContainsKey(id);

    // ---------------------------------------------------------------- the mouse's modes

    internal bool ForkScratching => forkMouse == ForkMouse.Scratch || HotDown("scratch", Fork.ScratchKey) && !typingNow;
    private bool forkMouseUsed, forkMouseGrabs;      // (the feet have the mouse this frame; Grab has)

    private void ForkMode(ForkMouse mode) {
        forkMouse = forkMouse == mode ? ForkMouse.Hands : mode;
        if(forkMouse != ForkMouse.Bite) kissBiting = false;
    }

    /// <summary>(Interaction.cs) One of the fork's mouse keys is held: the clicks are ours, as with the grab key.</summary>
    private bool ForkKeyHeld() => CapturingKey == 0 && (HotDown("feet", Fork.FeetKey) || HotDown("bite", Fork.BiteKey) || HotDown("scratch", Fork.ScratchKey) || HotDown("pull", Fork.GrabKey));

    /// <summary>(Interaction.cs) Whose the mouse is while a key's held: the feet's, the teeth's, Grab's - or, false for all, the hands'.</summary>
    private (bool Feet, bool Bite, bool Grab) ForkTakesMouse(bool held, bool grab) {
        if(!held) return (false, false, false);
        if(CapturingKey == 0 && HotDown("feet", Fork.FeetKey)) return (true, false, false);
        if(CapturingKey == 0 && HotDown("bite", Fork.BiteKey)) return (false, true, false);
        if(CapturingKey == 0 && HotDown("pull", Fork.GrabKey)) return (false, false, true);
        return (grab && forkMouse == ForkMouse.Feet, grab && forkMouse == ForkMouse.Bite, grab && forkMouse == ForkMouse.Grab);
    }

    // ---------------------------------------------------------------- on the bar

    private sealed record HotKey(string Id, string Label, FontAwesomeIcon Icon, bool Holds, string Tip, Func<Settings, int> Key, Action? Do = null, Func<bool>? On = null);

    private HotKey[]? hotKeys;
    private HotKey[] HotKeys => hotKeys ??= new HotKey[] {
        new("grab", "Grab", FontAwesomeIcon.HandRock, true, "Holds the grab key for you: click someone to slap, hold to grab.", c => c.Key),
        new("group", "Group grab", FontAwesomeIcon.HandHoldingHeart, true, "Holds the group grab key: both sides at once.", c => c.GroupKey),
        new("lock", "Hand lock", FontAwesomeIcon.Lock, false, "Your hands stay where they hold - again: they let go.", c => c.HandLockKey, null, () => handLock),
        new("mirror", "Mirror hands", FontAwesomeIcon.ArrowsAltV, false, "Group grabs: one hand up, the other down.", c => c.UpDownMirrorKey, null, () => upDownMirror),
        new("slide", "Slide", FontAwesomeIcon.HandPointUp, true, "Your hand or mouth follows the mouse over the skin.", c => c.SlideKey),
        new("tail", "Grab tail", FontAwesomeIcon.Paw, false, "A hand takes your target's tail: walk off and they come along. A pair is asked first. Again: let go.", c => c.TailDragKey, TailDragCommand, () => tailDrag != null),
        new("letgo", "Let go of all", FontAwesomeIcon.HandSparkles, false, "Every hand, foot and leash lets go.", c => c.LetGoKey, () => LetGoOfEverything("the Quick Bar")),
        new("kiss", "Kiss with mouse", FontAwesomeIcon.KissWinkHeart, true, "Holds the kiss key: click where the kiss goes.", c => c.KissKey),
        new("crouch", "Crouch with wheel", FontAwesomeIcon.ArrowDown, true, "Holds the crouch key: the scroll wheel takes you down and up.", c => c.CrouchKey),
        new("undress", "Undress", FontAwesomeIcon.Tshirt, false, "Takes off what's under your hand. A pair is asked first.", c => c.UndressKey),
        new("aim", "Aim selfie camera", FontAwesomeIcon.Crosshairs, true, "Holds the phone's aim key.", c => c.PhoneAimKey),
        new("toystop", "Stop all toys", FontAwesomeIcon.StopCircle, false, "Every toy stops, toys turned off.", c => c.ToysStopKey, () => ToysPanic("the Quick Bar")),
        new("toymotion", "Toy motion", FontAwesomeIcon.ArrowsAltH, true, "Holds the Toybox's motion key.", c => c.ToyMotionKey),
        new("milk", "Milk", FontAwesomeIcon.Tint, true, "Holds the milk key.", c => c.MilkKey),
        new("climax", "Climax", FontAwesomeIcon.Heart, false, "As its key.", c => c.ClimaxKey, () => ClimaxCommand()),
        new("cum", "Cum", FontAwesomeIcon.TintSlash, false, "As its key.", c => c.CumKey, () => CumCommand()),
        new("cumaim", "Aimed cum", FontAwesomeIcon.Bullseye, false, "As its key.", c => c.CumAimKey, () => CumAimCommand()),
    };

    // (made once: each asks for how things are when it's looked at, none of them keeps any of it. The bar looks its slots up again every second)
    private QuickAction[]? quickKeysMade, quickMovesMade;
    private QuickAction[] QuickKeysAll() => quickKeysMade ??= Array.ConvertAll(HotKeys, QuickKey);
    private QuickAction[] QuickMovesAll() => quickMovesMade ??= new List<QuickAction>(QuickMoves()).ToArray();
    private QuickAction? QuickKeyFind(string id) => id.StartsWith("key:", StringComparison.Ordinal) ? QuickById(QuickKeysAll(), id) : null;
    private static QuickAction? QuickById(QuickAction[] all, string id) {
        foreach(var action in all) if(action.Id == id) return action;
        return null;
    }

    private QuickAction QuickKey(HotKey key) =>
        new("key:" + key.Id, key.Label, key.Icon, SettingsWindow.Teal, SettingsWindow.TealLit,
            () => !mainConfig.Enabled ? QuickOff : new((key.On?.Invoke() ?? key.Holds && HotHeld(key.Id)) ? QuickState.On : QuickState.Idle),
            () => { if(key.Holds) HotLatch(key.Id); else if(key.Do != null) key.Do(); else HotPress(key.Id); }) {
            Tip = key.Tip, Key = () => key.Key(mainConfig), OnTarget = key.Id == "tail",
            PressName = () => !key.Holds ? key.Label : HotHeld(key.Id) ? "Let go of the key" : "Hold the key down",
        };

    private IEnumerable<QuickAction> QuickMoves() {
        QuickAction Mode(string id, string label, FontAwesomeIcon icon, ForkMouse mode, Func<int> key, string tip) =>
            Move(id, label, icon, () => forkMouse == mode, () => ForkMode(mode), tip, () => forkMouse == mode ? "Back to hands" : "Use with the grab key") with { Key = key };
        yield return Mode("grab", "Grab mode", FontAwesomeIcon.HandRock, ForkMouse.Grab, () => Fork.GrabKey, "What you take hold of comes along: a head, an arm, a leg, all of them. Hold and drag, then walk off with it. A click lets go.");
        yield return Move("grabgo", "Let go of grabs", FontAwesomeIcon.HandPaper, () => ForkPullsAny, () => ForkPullsOff(), "Both hands let go of what they were pulling along.");
        yield return Move("grabwalk", "Grab walks them", FontAwesomeIcon.PeopleArrows, () => Fork.GrabWalks, () => { Fork.GrabWalks = !Fork.GrabWalks; Save(); }, "On: whoever you've grabbed walks in step with you, for real. Off: a grab only bends and drags what's drawn.", () => Fork.GrabWalks ? "Only bend them" : "Walk them along");
        yield return Move("lockthem", "Lock them", FontAwesomeIcon.UserLock, () => ForkLocked(ForkLockThem()), () => ForkLockToggle(ForkLockThem()), "Whoever you hold, or your target, stays the way they've been moved. Either of you can undo it.", () => ForkLocked(ForkLockThem()) ? "Unlock them" : "Lock them in place") with { Key = () => Fork.LockKey };
        yield return Move("lockme", "Lock me", FontAwesomeIcon.Lock, () => SelfActor() is { } me && ForkLocked(me.Address), () => ForkLockToggle(SelfActor()?.Address ?? 0), "You stay the way you've been moved. Either of you can undo it.", () => SelfActor() is { } me && ForkLocked(me.Address) ? "Unlock me" : "Lock me in place");
        yield return Mode("feet", "Feet mode", FontAwesomeIcon.ShoePrints, ForkMouse.Feet, () => Fork.FeetKey, "The grab key moves your feet: left and right button, a foot each. Hold to place, click to stomp.");
        yield return Mode("bite", "Bite mode", FontAwesomeIcon.Tooth, ForkMouse.Bite, () => Fork.BiteKey, "The grab key bites where you click. Hold and draw the mouse down to bite harder: past a point it bleeds.");
        yield return Mode("scratch", "Scratch mode", FontAwesomeIcon.Paw, ForkMouse.Scratch, () => Fork.ScratchKey, "Hands resting on skin dig their nails in. Slide one to scratch.");
        yield return Move("hands", "Move hands", FontAwesomeIcon.HandPaper, () => ForkMovableHand(0)?.Tweak.Any == true || ForkMovableHand(1)?.Tweak.Any == true, () => forkWindow.IsOpen = true, "Sliders to turn, shift and close a hand that's on someone.");
        yield return Move("pickthem", "Only them", FontAwesomeIcon.UserFriends, () => Fork.PickWho == PickThem, () => ForkPickWho(PickThem), "The mouse goes through your own body: up close it's theirs you get hold of. Again: anyone.");
        yield return Move("pickme", "Only me", FontAwesomeIcon.User, () => Fork.PickWho == PickMe, () => ForkPickWho(PickMe), "The mouse only takes your own body. Again: anyone.");
        yield return Move("hair", "Head or hair", FontAwesomeIcon.HeadSideMask, () => Fork.HoldHead, () => { Fork.HoldHead = !Fork.HoldHead; Save(); }, "On: a click on someone's hair holds the head. Off: it pulls that lock.", () => Fork.HoldHead ? "Pull hair instead" : "Hold the head");
        yield return Move("handsback", "Hands as they were", FontAwesomeIcon.Undo, null, () => { for(var side = 0; side < 2; side++) if(ForkMovableHand(side) is { } hold) ForkTweak(hold, default); }, "Both hands back to how they lay before you moved them.");
        yield return Move("stompl", "Stomp left", FontAwesomeIcon.AngleDoubleDown, null, () => ForkStompHere(0), "Stomps with the left foot where it's put, or right in front of you.") with { Letter = "L" };
        yield return Move("stompr", "Stomp right", FontAwesomeIcon.AngleDoubleDown, null, () => ForkStompHere(1), "Stomps with the right foot where it's put, or right in front of you.") with { Letter = "R" };
        yield return Move("feetdown", "Feet down", FontAwesomeIcon.Walking, () => forkMine.Feet[0] != null || forkMine.Feet[1] != null, () => ForkFeetOff(), "Both feet back to where you stand.");
        yield return Move("bend", "Bend over", FontAwesomeIcon.Child, () => ForkBent, ForkBendToggle, "Bends you at the hips as far as set in Moves & marks. Again: upright.", () => ForkBent ? "Stand up" : "Bend over") with { Key = () => Fork.BendKey };
        yield return Move("bendmore", "Bend more", FontAwesomeIcon.AngleDown, null, () => ForkBendBy(10), "10 degrees further over.");
        yield return Move("bendless", "Bend less", FontAwesomeIcon.AngleUp, null, () => ForkBendBy(-10), "10 degrees back up.");
        yield return Move("pick", "Pick up", FontAwesomeIcon.HandHolding, () => ForkPicking, ForkPickUp, "Bends down, reaches for the floor and comes back up.");
        yield return Move("breathe", "Heavy breathing", FontAwesomeIcon.Wind, () => forkBreathing, ForkBreatheToggle, "Breathes hard until you turn it off. Depth and speed: Moves & marks.");
        yield return Move("catch", "Catch your breath", FontAwesomeIcon.Lungs, () => ForkCatching, ForkCatchBreath, "Out of breath now, calming down by itself.");
        yield return Move("faster", "Breathe faster", FontAwesomeIcon.Plus, null, () => { Fork.BreathRate = MathF.Min(70, Fork.BreathRate + 4); Save(); }, "4 breaths a minute more.") with { Letter = "B" };
        yield return Move("slower", "Breathe slower", FontAwesomeIcon.Minus, null, () => { Fork.BreathRate = MathF.Max(6, Fork.BreathRate - 4); Save(); }, "4 breaths a minute less.") with { Letter = "B" };
        yield return Move("down", "Crouch lower", FontAwesomeIcon.ChevronDown, null, () => crouchLevel = CrouchWheel(crouchLevel, CrouchStep * 4), "Down a step: squatting, kneeling, folded over.");
        yield return Move("up", "Crouch higher", FontAwesomeIcon.ChevronUp, null, () => crouchLevel = CrouchWheel(crouchLevel, -CrouchStep * 4), "Up a step.");
        yield return Move("stand", "Stand up", FontAwesomeIcon.Male, null, () => { crouchLevel = 0; ForkUpright(); ForkFeetOff(); }, "Out of a crouch, a bend, both feet down.");
        yield return Move("clean", "Wipe marks", FontAwesomeIcon.Eraser, () => forkMarks.Length > 0, () => ForkMarksClear(), "Every mark on your screen, gone.");
        yield return Move("window", "Moves & marks", FontAwesomeIcon.SlidersH, () => forkWindow.IsOpen, () => forkWindow.Toggle(), "Sliders for hands, feet, bending, breathing and marks.");
    }

    private QuickAction Move(string id, string label, FontAwesomeIcon icon, Func<bool>? on, Action press, string tip, Func<string>? name = null) =>
        new("move:" + id, label, icon, SettingsWindow.Coral, SettingsWindow.CoralLit,
            () => !mainConfig.Enabled ? QuickOff : new(on?.Invoke() == true ? QuickState.On : QuickState.Idle), press) { Tip = tip, PressName = name };

    private QuickAction? QuickMoveFind(string id) => id.StartsWith("move:", StringComparison.Ordinal) ? QuickById(QuickMovesAll(), id) : null;

    /// <summary>A stomp without the mouse: where that foot's put - else on the floor a step ahead.</summary>
    private void ForkStompHere(int side) {
        if(SelfActor() is not { } self || !Root(self.Address, out var at, out var turn, out var scale)) return;
        if(forkMine.Feet[side] == null) {
            var spot = at + Vector3.Transform(new Vector3(side == 0 ? .10f : -.10f, 0f, .24f) * scale, turn);
            var floor = FloorUnder(spot, spot.Y) is { } ground && MathF.Abs(ground - spot.Y) < .4f ? ground : spot.Y;
            forkMine.Feet[side] = new(0, -1, spot with { Y = floor }, Vector3.UnitY, 0f, 0f, Fork.FootSpot);
            (footOnce[side], footFrom[side], footFarFor[side]) = (true, self.Position, 0f);
        }
        ForkStomp(side);
    }

    // ---------------------------------------------------------------- your own commands

    private IEnumerable<QuickAction> QuickCommands() { foreach(var command in Fork.Commands) yield return QuickCommand(command); }
    private QuickAction? QuickCommandFind(string id) => QuickRest(id, "cmd:") is { Length: > 1 } command && command[0] == '/' ? QuickCommand(command) : null;

    private QuickAction QuickCommand(string command) =>
        new("cmd:" + command, command, FontAwesomeIcon.Terminal, SettingsWindow.Violet, SettingsWindow.VioletLit, () => default, () => {
            // (a plugin's command, or one of the game's - an emote: exactly as if you'd typed it)
            if(!Commands.ProcessCommand(command)) GameCommand(command);
        }) { Tip = "Runs " + command, PressName = () => "Run", Letter = command.Length > 1 ? command[1..2].ToUpperInvariant() : null };

    internal bool QuickCommandAdd(string text) {
        text = text.Trim().ReplaceLineEndings(" ");
        if(text.Length is < 2 or > 180 || text[0] != '/' || Fork.Commands.Contains(text)) return false;
        Fork.Commands.Add(text);
        Save();
        return true;
    }
}
