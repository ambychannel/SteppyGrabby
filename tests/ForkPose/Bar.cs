using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

// The hotbar's own actions: every slot it comes with does something, each made once and found by its id. The nails' bones; the marks' picture.
unsafe sealed partial class Tests {
    private string? Found(string id) => (Call("QuickMoveFind", id) ?? Call("QuickKeyFind", id)) is { } action ? (string)action.GetType().GetProperty("Id", All)!.GetValue(action)! : null;

    private void Bar() {
        Set(me, "forkWindow", RuntimeHelpers.GetUninitializedObject(P.GetNestedType("ForkWindow", All)!));
        var bars = plugin.GetType("GrabbySlappy.QuickBarSettings")!;
        var slots = ((string?[])bars.GetMethod("DefaultSlots", All)!.Invoke(null, null)!).Where(s => s != null).Select(s => s!).ToArray();
        // (the main window's buttons: made of what's going on in the game, so read from where they're written - the ones left out there aren't there)
        var file = Path.Combine(Path.GetDirectoryName(plugin.Location)!, "../../../../SettingsWindow.cs");
        var tiles = File.Exists(file) ? File.ReadLines(file).Select(l => Regex.Match(l, "^\\s*\\(\"([a-z]+)\", \\w*Icon")).Where(m => m.Success).Select(m => "main:" + m.Groups[1].Value).ToHashSet() : null;
        Is(tiles == null || tiles.Count >= 10, "the main window's buttons read");
        foreach(var slot in slots) Is(Found(slot) == slot || slot.StartsWith("main:") && (tiles == null || tiles.Contains(slot)), $"the slot {slot} does something");
        Is(slots.Distinct().Count() == slots.Length, "no slot twice");
        // one saved by 1.0.0, with the tail button that did nothing
        var kept = Activator.CreateInstance(bars, true)!;
        var had = (string?[])bars.GetField("Slots", All)!.GetValue(kept)!;
        (had[3], had[4], had[5], had[59]) = ("main:tail", null, "  ", "cmd:/hug");
        bars.GetMethod("Tidy", All)!.Invoke(kept, null);
        had = (string?[])bars.GetField("Slots", All)!.GetValue(kept)!;
        Is(had[3] == "key:tail" && had[4] == null && had[5] == null && had[59] == "cmd:/hug", "a saved bar kept, its tail button put right");
        // each there, by its own id, the same one every time
        foreach(var (all, find) in new[] { ("QuickMovesAll", "QuickMoveFind"), ("QuickKeysAll", "QuickKeyFind") }) {
            var ids = ((IEnumerable)Call(all)!).Cast<object>().Select(a => (string)a.GetType().GetProperty("Id", All)!.GetValue(a)!).ToArray();
            Is(ids.Distinct().Count() == ids.Length, all + ": every id its own");
            foreach(var id in ids) Is(Found(id) == id && ReferenceEquals(Call(find, id), Call(find, id)), find + ": found, and made once");
            Console.WriteLine($"        {all}: {ids.Length} - {string.Join(' ', ids.Select(i => i[(i.IndexOf(':') + 1)..]))}");
        }
        foreach(var none in new[] { "", "move:", "key:", "move:nothing", "key:nothing", "main:kiss", "xmove:bend", "Move:bend" }) Is(Found(none) == null, "nothing found for what's nobody's");
    }

    private void Claws() {
        var both = (Array)P.GetField("ForkClaw", All)!.GetValue(null)!;
        var bends = new[] { -9f, 30f, -9f, 32f, -9f, 32f, -8f, 28f };
        var names = new[] { "j_hito_a_", "j_hito_b_", "j_hito_b_", "iv_hito_c_", "j_naka_a_", "j_naka_b_", "j_naka_b_", "iv_naka_c_", "j_kusu_a_", "j_kusu_b_", "j_kusu_b_", "iv_kusu_c_", "j_ko_a_", "j_ko_b_", "j_ko_b_", "iv_ko_c_" };
        for(var side = 0; side < 2; side++) {
            var one = (Array)both.GetValue(side)!;
            Is(one.Length == 8, "the nails: eight joints a hand");
            for(var i = 0; i < one.Length; i++) {
                var (bone, next, bend) = ((string, string, float))one.GetValue(i)!;
                var end = side == 0 ? "l" : "r";
                Is(bone == names[i * 2] + end && next == names[i * 2 + 1] + end && bend == bends[i], "the nails: the right bones, bent as far as before");
            }
        }
        foreach(var (table, start) in new[] { ("ForkThigh", "j_asi_a_"), ("ForkKnee", "j_asi_b_"), ("ForkAnkle", "j_asi_d_"), ("BallOfFoot", "j_asi_e_"), ("ShoulderBone", "j_sako_"), ("HandBone", "j_te_"), ("UpperArm", "j_ude_a_") })
            Is(((string[])P.GetField(table, All)!.GetValue(null)!).SequenceEqual(new[] { start + "l", start + "r" }), table + ": left, then right");
        // the marks' one picture, out of the pack that goes with the plugin
        var pack = Path.Combine(Path.GetDirectoryName(plugin.Location)!, "GrabbySlappy.RpProps.zip");
        if(!File.Exists(pack)) { Console.WriteLine("        (no props' pack beside it: the marks' picture not looked at)"); return; }
        using var from = File.OpenRead(pack);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var read = (byte[])P.GetMethod("ForkAtlas", All)!.Invoke(null, new object[] { from })!;
        Console.WriteLine($"        the marks' picture: {read.Length:N0} bytes in {watch.ElapsedMilliseconds} ms, {Convert.ToHexString(SHA256.HashData(read))[..16]}");
        var left = read.Length;
        for(var size = 1024; size > 0 && left > 0; size >>= 1) left -= size * size;   // (every size down, one after another: as EffectRenderer's Levels has it)
        Is(left == 0 && read.Any(b => b != 0), "the marks' picture is all there", read.Length);
    }
}
