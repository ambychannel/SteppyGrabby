using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private ForkWindow forkWindow = null!;

    /// <summary>Moves &amp; marks: every slider the fork adds, in one place. (/slappy moves)</summary>
    private sealed class ForkWindow : Window {
        private readonly Plugin plugin;
        private bool changed;

        public ForkWindow(Plugin plugin) : base("Moves & marks###SteppyMoves", ImGuiWindowFlags.AlwaysAutoResize) => this.plugin = plugin;

        private int hand;      // (which one's moved below: 0 left, 1 right)

        public override void OnClose() => Kept();
        private void Kept() { if(!changed) return; changed = false; plugin.Fork.Tidy(); plugin.Save(); }

        private void Slider(string label, ref float value, float least, float most, string format, string tip, float shown = 1f) {
            var v = value * shown;
            if(ImGui.SliderFloat(label, ref v, least * shown, most * shown, format, ImGuiSliderFlags.AlwaysClamp)) { value = v / shown; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text(tip);
        }
        private void Tick(string label, ref bool value, string tip) {
            if(UiToggle(label, ref value)) changed = true;
            if(ImGui.IsItemHovered()) PluginTip.Text(tip);
        }
        private static bool Press(string label, bool on, string tip) {
            if(on) ImGui.PushStyleColor(ImGuiCol.Button, SettingsWindow.CoralLit);
            var pressed = ImGui.Button(label);
            if(on) ImGui.PopStyleColor();
            if(ImGui.IsItemHovered()) PluginTip.Text(tip);
            return pressed;
        }

        public override void Draw() {
            var (p, fork, mine) = (plugin, plugin.Fork, plugin.forkMine);
            if(p.CapturingKey != 0 || p.CaptureMouseGuard > 0) p.settingsWindow.UpdateKeyCapture(p.config);
            ImGui.PushItemWidth(ImGui.GetFontSize() * 13f);
            try {
                ImGui.TextUnformatted("The grab key moves");
                foreach(var (mode, name, tip) in new[] { (ForkMouse.Hands, "Hands", "As ever: click slaps, hold grabs."), (ForkMouse.Grab, "Grab", "What you take hold of comes along. Hold and drag, then walk off with it. A click lets go."),
                    (ForkMouse.Feet, "Feet", "Left button left foot, right button right foot. Hold to place, click to stomp."),
                    (ForkMouse.Bite, "Teeth", "Click to bite."), (ForkMouse.Scratch, "Nails", "A hand resting on skin digs its nails in - slide it to scratch.") }) {
                    if(mode != ForkMouse.Hands) ImGui.SameLine();
                    if(Press(name, p.forkMouse == mode, tip) && p.forkMouse != mode) p.ForkMode(mode == ForkMouse.Hands ? p.forkMouse : mode);
                }

                if(ImGui.CollapsingHeader("Hands", ImGuiTreeNodeFlags.DefaultOpen)) {
                    Tick("Reach anywhere", ref fork.FreeReach, "Your hands go where you click and stay till you let go: any angle, behind you, through anything. Off: they come off when an arm couldn't do it.");
                    if(!fork.FreeReach) ImGui.BeginDisabled();
                    Slider("Arms stretch", ref fork.ArmStretch, 0f, ForkSettings.StretchMost, "%.0f%% longer", "How much longer an arm may get for what it can't reach. 0%, as it comes: it points there, at arm's length.", 100f);
                    if(!fork.FreeReach) ImGui.EndDisabled();
                    ImGui.TextUnformatted("The mouse takes");
                    foreach(var (who, name, tip) in new[] { (PickAnyone, "Anyone", "Whoever's in front."), (PickThem, "Only them", "It goes through your own body: up close it's theirs you get hold of."), (PickMe, "Only me", "Your own body, whoever's in front of it.") }) {
                        ImGui.SameLine();
                        if(Press(name, fork.PickWho == who, tip)) { fork.PickWho = who; changed = true; }
                    }
                    Tick("Exact spot", ref fork.ExactSpot, "A hand goes to the very spot under the mouse, on a face too. Off: to the nearest point of the skin that's known, up to 2 cm off.");
                    Tick("Hold the head, not the hair", ref fork.HoldHead, "Clicking hair on someone's head holds the head. Off: it pulls that lock of hair.");
                    Tick("Hands close round horns", ref fork.GripHorns, "Grab a horn: your hand wraps it, as thick as it is. Drag to slide along it. Off: the hand lies on it.");
                    if(SelfActor() is { } self) {
                        static string Count(int? n) => n switch { null => "not looked at yet", 0 => "none", 1 => "1 horn", _ => $"{n} horns" };
                        var target = Targets.Target;
                        ImGui.TextDisabled($"Found on you: {Count(p.HornsOn(self.Address))}" + (target != null && target.Address != self.Address ? $". On your target: {Count(p.HornsOn(target.Address))}" : string.Empty));
                        if(ImGui.IsItemHovered()) PluginTip.Text("Someone's body is looked at once the mouse is over them with the grab key held.");
                    }
                    HandMoves(p, fork);
                }
                if(ImGui.CollapsingHeader("Grab", ImGuiTreeNodeFlags.DefaultOpen)) {
                    if(Press("Grab mode", p.forkMouse == ForkMouse.Grab, "The grab key takes hold and moves: hold and drag, scroll for nearer and further. Let go of the button and the hand keeps hold - walk off with them. A click lets go.")) p.ForkMode(ForkMouse.Grab);
                    ImGui.SameLine();
                    if(Press("Let go", p.ForkPullsAny, "Both hands let go of what they were pulling along.")) p.ForkPullsOff();
                    Slider("How heavy", ref fork.GrabWeight, 0f, 1f, "%.0f%%", "0%: at once after your hand. 100%: it lags behind and swings through.", 100f);
                    Slider("How loose", ref fork.GrabLoose, 0f, 1f, "%.0f%%", "How loosely their body hangs together. 0%: stiff, back in place at once. 100%: floppy, it swings on after you let go.", 100f);
                    var mySelf = SelfActor()?.Address ?? 0;
                    var them = p.ForkLockThem();
                    if(Press(p.ForkLocked(mySelf) ? "Unlock me" : "Lock me in place", p.ForkLocked(mySelf), "You stay the way you've been moved, instead of going back. Either of you can undo it.")) p.ForkLockToggle(mySelf);
                    ImGui.SameLine();
                    if(them == 0) ImGui.BeginDisabled();
                    if(Press((p.ForkLocked(them) ? "Unlock " : "Lock ") + (them == 0 ? "them" : p.NameOf(them)) + "###lockthem", p.ForkLocked(them), "Whoever you hold, or your target: they stay the way they've been moved. Moved again, they stay where you let go. Either of you can undo it.")) p.ForkLockToggle(them);
                    if(them == 0) ImGui.EndDisabled();
                    Tick("They walk along with you", ref fork.GrabWalks, "Whoever you've grabbed walks in step with you, for real - as on a leash. They keep their place against you as you walk and turn. A pair's Leash permission counts for it. Off: a grab only bends and drags what's drawn.");
                    Tick("Keep hold after the button", ref fork.GrabStays, "Off: letting go of the mouse button lets go of them, unless your hands are locked.");
                    Tick("Pairs can move me", ref fork.MoveMe, "Off: a pair's grab holds you, but moves nothing of you, on anyone's screen. Nor can they walk you along, or lock you in place.");
                }
                if(ImGui.CollapsingHeader("Feet", ImGuiTreeNodeFlags.DefaultOpen)) {
                    if(Press("Stomp left", false, "Where it's put, or in front of you.")) p.ForkStompHere(0);
                    ImGui.SameLine();
                    if(Press("Stomp right", false, "Where it's put, or in front of you.")) p.ForkStompHere(1);
                    ImGui.SameLine();
                    if(Press("Feet down", mine.Feet[0] != null || mine.Feet[1] != null, "Both back to where you stand.")) p.ForkFeetOff();
                    Tick("Feet stay where they're put", ref fork.FeetStay, "Off: a foot comes back as you let go of the button.");
                    Slider("Heel to toes", ref fork.FootSpot, 0f, 1f, "%.0f%%", "Which part of the sole goes on the spot: 0% the heel, 100% the ball of the foot.", 100f);
                    Slider("Stomp strength", ref fork.StompStrength, 0f, 2f, "%.0f%%", "How hard a body takes your stomps.", 100f);
                }
                if(ImGui.CollapsingHeader("Bending over", ImGuiTreeNodeFlags.DefaultOpen)) {
                    if(Press(p.ForkBent ? "Stand up" : "Bend over", p.ForkBent, "As far as the slider below says.")) p.ForkBendToggle();
                    ImGui.SameLine();
                    if(Press("Pick something up", p.ForkPicking, "Down, a hand to the floor, and back up.")) p.ForkPickUp();
                    var (over, side, twist) = (mine.Over, mine.Side, mine.Twist);
                    Live("Forward", ref over, -30f, 110f); Live("Sideways", ref side, -45f, 45f); Live("Twist", ref twist, -60f, 60f);
                    if((over, side, twist) != (mine.Over, mine.Side, mine.Twist)) { p.ForkBendShape(); (mine.Over, mine.Side, mine.Twist) = (over, side, twist); }
                    Slider("Bend over button", ref fork.BendTo, 5f, 110f, "%.0f deg", "How far the Bend over button goes.");
                    var shape = (fork.BendCurl, fork.BendKnees, fork.BendLookUp);
                    Slider("Hips or back", ref fork.BendCurl, 0f, 1f, "%.0f%%", "0%: folded at the hips with a straight back. 100%: mostly a rounded back.", 100f);
                    Slider("Knees", ref fork.BendKnees, 0f, 1f, "%.0f%%", "How much the knees bend with it.", 100f);
                    Slider("Look ahead", ref fork.BendLookUp, 0f, 1f, "%.0f%%", "How far the head comes back up.", 100f);
                    if(shape != (fork.BendCurl, fork.BendKnees, fork.BendLookUp)) p.ForkBendShape();
                }
                if(ImGui.CollapsingHeader("Breathing", ImGuiTreeNodeFlags.DefaultOpen)) {
                    if(Press("Heavy breathing", p.forkBreathing, "On until you turn it off.")) p.ForkBreatheToggle();
                    ImGui.SameLine();
                    if(Press("Catch your breath", p.ForkCatching, "Out of breath now, calming down by itself.")) p.ForkCatchBreath();
                    Slider("Speed", ref fork.BreathRate, 6f, 70f, "%.0f a minute", "Breaths a minute. Resting is about 14, out of breath 40 and up.");
                    Slider("Depth", ref fork.BreathDepth, 0f, 1f, "%.0f%%", "How much the chest and shoulders heave.", 100f);
                    Slider("Calms down in", ref fork.BreathRecovery, 5f, 180f, "%.0f s", "How long Catch your breath takes.");
                    Tick("Breath sounds", ref fork.BreathSound, "Yours and your pairs', on your side.");
                }
                if(ImGui.CollapsingHeader("Bites, scratches, slaps, lipstick", ImGuiTreeNodeFlags.DefaultOpen)) {
                    Tick("Show marks", ref fork.MarksShown, "Marks on anyone, on your screen.");
                    Tick("Marks on me", ref fork.MarksOnMe, "Off: no pair leaves a mark on you, on anyone's screen.");
                    if(ImGui.ColorEdit3("My blood", ref fork.MarkColour, ImGuiColorEditFlags.NoInputs)) changed = true;
                    if(ImGui.IsItemHovered()) PluginTip.Text("The colour of every bite, scratch and slap mark on you, whoever leaves it. Theirs is theirs to choose.");
                    Slider("My skin holds to", ref fork.SkinHolds, .25f, 1f, "%.0f%%", "A bite harder than this makes you bleed. 100%: none does.", 100f);
                    Slider("Fade after", ref fork.MarkMinutes, .5f, 120f, "%.0f min", "How long a mark takes to go.");
                    Slider("Strength", ref fork.MarkStrength, .1f, 1f, "%.0f%%", "How strong they look.", 100f);
                    Slider("Mouth opens", ref fork.BiteOpen, .2f, 1f, "%.0f%%", "How wide you open for a bite.", 100f);
                    if(ImGui.Button("Wipe all marks")) p.ForkMarksClear();
                    ImGui.Spacing();
                    Tick("Slaps redden the skin", ref fork.SlapsRedden, "On anyone, on your screen: one spot slapped over and over.");
                    if(fork.SlapsRedden) {
                        Slider("After", ref fork.RedAfter, 2f, 30f, "%.0f slaps", "On one spot, close together. Half as many count after 45 seconds.");
                        Slider("How red", ref fork.RedStrength, .1f, 1f, "%.0f%%", "At its reddest.", 100f);
                    }
                    ImGui.TextUnformatted("My kisses leave");
                    if(ImGui.IsItemHovered()) PluginTip.Text("Kisses on skin, not mouth to mouth. On bare skin only.");
                    foreach(var (which, name, tip) in new[] { (0, "What I wear", "Your lipstick's colour, as your character has it on. None on: nothing."), (1, "This colour", "For make-up that's painted into a face mod: the plugin can't see that."), (2, "Nothing", "No lipstick marks.") }) {
                        ImGui.SameLine();
                        if(Press(name + "##lips", fork.LipMarks == which, tip)) { fork.LipMarks = which; changed = true; }
                    }
                    if(fork.LipMarks == 1 && ImGui.ColorEdit3("My lipstick", ref fork.LipColour, ImGuiColorEditFlags.NoInputs)) changed = true;
                }
                if(ImGui.CollapsingHeader("Keys")) {
                    ImGui.TextDisabled("Optional - everything here is on the Quick Bar too.");
                    Key("Grab", 29, fork.GrabKey, "Held: what your hand takes hold of comes along.");
                    Key("Only them", 30, fork.PickKey, "The mouse goes through your own body. Again: anyone.");
                    Key("Lock", 31, fork.LockKey, "Whoever you hold - or your target, or you - stays as they're put. Again: unlocked.");
                    Key("Feet", 25, fork.FeetKey, "Held: the mouse moves your feet.");
                    Key("Bite", 26, fork.BiteKey, "Held: a click bites.");
                    Key("Scratch", 27, fork.ScratchKey, "Held: as the grab key, with your nails out.");
                    Key("Bend", 28, fork.BendKey, "Held: the scroll wheel bends you over and back.");
                }
            } finally { ImGui.PopItemWidth(); }
            if(changed && !ImGui.IsAnyItemActive()) Kept();   // (a slider let go of: written once, not all the way along)
        }

        /// <summary>A hand that's on something, moved from there.</summary>
        private void HandMoves(Plugin p, ForkSettings fork) {
            ImGui.Spacing();
            ImGui.TextUnformatted("Move a hand that's on someone");
            if(ImGui.IsItemHovered()) PluginTip.Text("Lock your hands (or keep hold), then move them here.");
            HandHold? left = p.ForkMovableHand(0), right = p.ForkMovableHand(1);
            if(left == null && right == null) ImGui.TextDisabled("No hand on anyone.");
            else {
                if((hand == 0 ? left : right) == null) hand = 1 - hand;
                foreach(var side in new[] { 0, 1 }) {
                    if(side == 1) ImGui.SameLine();
                    var there = (side == 0 ? left : right) != null;
                    if(!there) ImGui.BeginDisabled();
                    if(Press(side == 0 ? "Left hand" : "Right hand", hand == side && there, "Which hand the sliders move.")) hand = side;
                    if(!there) ImGui.EndDisabled();
                }
                var hold = (hand == 0 ? left : right)!;
                ImGui.SameLine();
                if(Press("As it was", hold.Tweak.Any, "Back to where it lay by itself.")) p.ForkTweak(hold, default);
                var t = hold.Tweak;
                var (along, thumb, lift, turn, tilt, roll, curl) = (t.Fingers * 100f, t.Thumb * 100f, t.Lift * 100f, t.Turn, t.Tilt, t.Roll, t.Curl);
                Move("Turn", ref turn, -HandTweak.TurnMost, HandTweak.TurnMost, "%.0f deg", "Flat on the spot. The wheel does it too, with the grab key held.");
                Move("Toward the fingers", ref along, -HandTweak.SlideMost * 100f, HandTweak.SlideMost * 100f, "%.1f cm", "Along the skin, and on past it. Ctrl-click any of these to type a number.");
                Move("Toward the thumb", ref thumb, -HandTweak.SlideMost * 100f, HandTweak.SlideMost * 100f, "%.1f cm", "Along the skin.");
                Move("Off the skin", ref lift, HandTweak.LiftLeast * 100f, HandTweak.LiftMost * 100f, "%.1f cm", "Below 0 it presses in.");
                Move("Tilt", ref tilt, -HandTweak.TiltMost, HandTweak.TiltMost, "%.0f deg", "The fingertips up, or the heel of the hand.");
                Move("Roll", ref roll, -HandTweak.TiltMost, HandTweak.TiltMost, "%.0f deg", "The thumb's side up, or the little finger's.");
                Move("Close the fingers", ref curl, HandTweak.CurlLeast, HandTweak.CurlMost, "%.0f deg", "Below 0 they open.");
                var to = new HandTweak(along / 100f, thumb / 100f, lift / 100f, turn, tilt, roll, curl);
                if(to != t) p.ForkTweak(hold, to);
            }
            Tick("Next grabs start the same", ref fork.KeepTweak, "A new grab takes over how you last moved that hand.");
            Tick("Wheel turns the hand", ref fork.WheelTurns, "With the grab key held, the wheel turns the hand nearest the mouse. Ears, tails and hair: it still sets how thick they are.");
        }

        private static void Move(string label, ref float value, float least, float most, string format, string tip) {
            ImGui.SliderFloat(label, ref value, least, most, format, ImGuiSliderFlags.AlwaysClamp);
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) value = 0;
            if(ImGui.IsItemHovered()) PluginTip.Text(tip + " Right-click: back to 0.");
        }

        private static void Live(string label, ref float value, float least, float most) {
            ImGui.SliderFloat(label, ref value, least, most, "%.0f deg", ImGuiSliderFlags.AlwaysClamp);
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) value = 0;
            if(ImGui.IsItemHovered()) PluginTip.Text("Right-click: back to 0.");
        }

        private void Key(string label, int which, int combo, string tip) {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(label);
            if(ImGui.IsItemHovered()) PluginTip.Text(tip);
            ImGui.SameLine(ImGui.GetFontSize() * 5f);
            plugin.settingsWindow.BindingButton(which, combo, ImGui.GetFontSize() * 11f);
            ImGui.SameLine();
            if(ImGui.SmallButton($"Clear##{which}") && combo != 0) plugin.ForkKeySet(which, 0);
        }
    }

    /// <summary>One of the fork's keys set (0: none). Its numbers go on from the others' (SettingsWindow.cs).</summary>
    internal bool ForkKeySet(int which, int combo) {
        switch(which) {
            case 25: Fork.FeetKey = combo; break;
            case 26: Fork.BiteKey = combo; break;
            case 27: Fork.ScratchKey = combo; break;
            case 28: Fork.BendKey = combo; break;
            case 29: Fork.GrabKey = combo; break;
            case 30: Fork.PickKey = combo; break;
            case 31: Fork.LockKey = combo; break;
            default: return false;
        }
        NoteCombos();
        Save();
        return true;
    }
}
