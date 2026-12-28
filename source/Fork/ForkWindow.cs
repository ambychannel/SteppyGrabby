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
                foreach(var (mode, name, tip) in new[] { (ForkMouse.Hands, "Hands", "As ever: click slaps, hold grabs."), (ForkMouse.Feet, "Feet", "Left button left foot, right button right foot. Hold to place, click to stomp."),
                    (ForkMouse.Bite, "Teeth", "Click to bite."), (ForkMouse.Scratch, "Nails", "A hand resting on skin digs its nails in - slide it to scratch.") }) {
                    if(mode != ForkMouse.Hands) ImGui.SameLine();
                    if(Press(name, p.forkMouse == mode, tip) && p.forkMouse != mode) p.ForkMode(mode == ForkMouse.Hands ? p.forkMouse : mode);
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
                if(ImGui.CollapsingHeader("Bites and scratches", ImGuiTreeNodeFlags.DefaultOpen)) {
                    Tick("Show marks", ref fork.MarksShown, "Bite and scratch marks on anyone, on your screen.");
                    Tick("Marks on me", ref fork.MarksOnMe, "Off: no pair's bites or scratches leave a mark on you, on anyone's screen.");
                    Slider("Fade after", ref fork.MarkMinutes, .5f, 120f, "%.0f min", "How long a mark takes to go.");
                    Slider("Strength", ref fork.MarkStrength, .1f, 1f, "%.0f%%", "How strong they look.", 100f);
                    if(ImGui.ColorEdit3("Colour", ref fork.MarkColour, ImGuiColorEditFlags.NoInputs)) changed = true;
                    Slider("Mouth opens", ref fork.BiteOpen, .2f, 1f, "%.0f%%", "How wide you open for a bite.", 100f);
                    if(ImGui.Button("Wipe all marks")) p.ForkMarksClear();
                    if(fork.BitePairs.Count > 0) {
                        ImGui.SameLine();
                        if(ImGui.Button($"Ask me again before bites ({fork.BitePairs.Count})")) { fork.BitePairs.Clear(); changed = true; }
                        if(ImGui.IsItemHovered()) PluginTip.Text("Takes back every \"Always\" you gave a pair for biting.");
                    }
                }
                if(ImGui.CollapsingHeader("Keys")) {
                    ImGui.TextDisabled("Optional - everything here is on the Quick Bar too.");
                    Key("Feet", 25, fork.FeetKey, "Held: the mouse moves your feet.");
                    Key("Bite", 26, fork.BiteKey, "Held: a click bites.");
                    Key("Scratch", 27, fork.ScratchKey, "Held: as the grab key, with your nails out.");
                    Key("Bend", 28, fork.BendKey, "Held: the scroll wheel bends you over and back.");
                }
            } finally { ImGui.PopItemWidth(); }
            if(changed && !ImGui.IsAnyItemActive()) Kept();   // (a slider let go of: written once, not all the way along)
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
            default: return false;
        }
        NoteCombos();
        Save();
        return true;
    }
}
