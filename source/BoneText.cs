using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace GrabbySlappy;

/// <summary>A bone's name while it's looked up: the letters of $"j_te_{side}" one after another on the stack. The hands ask for a couple of
/// hundred bones a frame, each by a name put together on the spot - every one of them was a string, thrown away right after.
/// (Written as before: BoneIndex(body, pose, $"...") takes this one by itself, for anything put together of parts.)</summary>
[InterpolatedStringHandler]
internal ref struct BoneText {
    private const int Most = 48;   // (longer than any bone's; one that's longer still: a string after all)
    [InlineArray(Most)] private struct Letters { private char first; }
    private Letters letters;
    private int count;
    private string? whole;

    public BoneText(int literal, int parts) { Unsafe.SkipInit(out this); count = 0; whole = null; }

    [UnscopedRef] public readonly ReadOnlySpan<char> Text => whole != null ? whole : ((ReadOnlySpan<char>)letters)[..count];

    public void AppendLiteral(string text) => Add(text);
    public void AppendFormatted(string? text) => Add(text);
    public void AppendFormatted(char letter) { Span<char> one = [letter]; Add(one); }

    private void Add(scoped ReadOnlySpan<char> text) {
        if(whole == null && count + text.Length <= Most) {
            text.CopyTo(((Span<char>)letters)[count..]);
            count += text.Length;
        } else whole = string.Concat(Text, text);
    }
}
