using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace GrabbySlappy;

public sealed partial class Plugin {
    /// <summary>The plugin this is a fork of is loaded: this one doesn't start. Both would pose the same bones and answer to the same commands.</summary>
    private static void ForkAlone() {
        bool there;
        try { there = Interface.InstalledPlugins.Any(p => p.InternalName == "GrabbySlappy" && p.IsLoaded); } catch(Exception) { return; }
        if(!there) return;
        const string say = "Steppy & Grabby can't run beside Slappy & Grabby. Turn Slappy & Grabby off in /xlplugins, then turn this one on again.";
        Chat.PrintError(say);
        throw new InvalidOperationException(say);
    }

    /// <summary>The first time: your settings from Slappy &amp; Grabby taken over, your pairs and your sync code with them - they can't both be on, so
    /// you're still only one of you. Only read: its own files stay as they are. Null: none there, or they can't be read.</summary>
    private static Settings? ForkInherits() {
        try {
            var own = Interface.ConfigFile;
            var folder = own.DirectoryName;
            if(own.Exists || folder == null) return null;
            var theirs = Path.Combine(folder, "GrabbySlappy.json");
            if(!File.Exists(theirs)) return null;
            // (written with the other plugin's name in every "$type": passed over, everything's what its field is)
            var read = Newtonsoft.Json.JsonConvert.DeserializeObject<Settings>(File.ReadAllText(theirs), new Newtonsoft.Json.JsonSerializerSettings {
                TypeNameHandling = Newtonsoft.Json.TypeNameHandling.None });
            if(read == null) return null;
            if(read.QuickBar is not { On: true }) read.QuickBar = new();
            var codes = Path.Combine(folder, "GrabbySlappy", "sync", "known_codes.json");
            var here = Path.Combine(Interface.GetPluginConfigDirectory(), "sync", "known_codes.json");
            if(File.Exists(codes) && !File.Exists(here)) { Directory.CreateDirectory(Path.GetDirectoryName(here)!); File.Copy(codes, here); }
            return read;
        } catch(Exception ex) { Log.Warning($"[fork] Slappy & Grabby's settings couldn't be taken over: {ex.Message}"); return null; }
    }

    /// <summary>/slappy (or /steppy) moves, feet, bite, scratch, hands, stomp [left|right], bend [degrees], pick up, breathe [a minute], catch breath, marks clear, stay [me].</summary>
    private bool ForkCommand(string arg) {
        var words = arg.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if(words.Length == 0) return false;
        var rest = words.Length > 1 ? words[1] : string.Empty;
        var number = float.TryParse(rest, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && float.IsFinite(n) ? n : (float?)null;
        switch(words[0]) {
            case "moves": forkWindow.Toggle(); return true;
            case "feet": if(rest is "down" or "off") ForkFeetOff(); else { ForkMode(ForkMouse.Feet); ForkModeSaid(); } return true;
            case "bite": ForkMode(ForkMouse.Bite); ForkModeSaid(); return true;
            case "scratch": ForkMode(ForkMouse.Scratch); ForkModeSaid(); return true;
            case "grab" when rest == "walk":
                Fork.GrabWalks = !Fork.GrabWalks;
                Save();
                Say(Fork.GrabWalks ? "[Steppy & Grabby] whoever you grab walks along with you." : "[Steppy & Grabby] a grab only bends them.");
                return true;
            case "grab": if(rest is "off" or "stop") ForkPullsOff(); else { ForkMode(ForkMouse.Grab); ForkModeSaid(); } return true;
            case "stay":
                ForkLockToggle(rest is "me" ? SelfActor()?.Address ?? 0 : ForkLockThem());
                return true;
            case "hands": forkMouse = ForkMouse.Hands; ForkModeSaid(); return true;
            case "stomp": ForkStompHere(rest is "left" or "l" ? 0 : 1); return true;
            case "bend": if(number is { } degrees) { ForkBendShape(); forkMine.Over = Math.Clamp(degrees, -30f, 110f); } else ForkBendToggle(); return true;
            case "pick" or "pickup": ForkPickUp(); return true;
            case "breathe": if(number is { } rate) { Fork.BreathRate = Math.Clamp(rate, 6f, 70f); forkCatchAt = -1; forkBreathing = true; Save(); } else ForkBreatheToggle(); return true;
            case "catch": ForkCatchBreath(); return true;
            case "marks": if(rest == "clear") ForkMarksClear(); else forkWindow.IsOpen = true; return true;
            default: return false;
        }
    }

    private void ForkModeSaid() => Say("[Steppy & Grabby] " + forkMouse switch {
        ForkMouse.Feet => $"feet: hold {ComboLabel(config.Key)} - left button left foot, right button right foot. Hold to place, click to stomp. /slappy feet again: hands.",
        ForkMouse.Bite => $"teeth: hold {ComboLabel(config.Key)} and click where to bite - keep hold and draw the mouse down to bite harder. /slappy bite again: hands.",
        ForkMouse.Grab => $"grab: hold {ComboLabel(config.Key)}, take hold of someone and drag - they come along. Let go of the button to keep hold, click to let go. /slappy grab again: hands.",
        ForkMouse.Scratch => $"nails: hold {ComboLabel(config.Key)}, put a hand on skin and slide it. /slappy scratch again: hands.",
        _ => "the grab key is your hands' again.",
    });
}
