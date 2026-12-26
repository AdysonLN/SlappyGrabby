using System.Globalization;
using System.Text;

namespace GrabbySlappy;

/// <summary>What the writers of your state (StateOut.cs) have in common: put straight into its text, as it's all written some 30 times a second.</summary>
internal static class StateText {
    /// <summary>A number as pairs are told it (never "NaN": nobody could read the rest).</summary>
    internal static StringBuilder Number(this StringBuilder text, float v) => float.IsFinite(v) ? text.Append(CultureInfo.InvariantCulture, $"{v:0.###}") : text.Append('0');
}

/// <summary>A list in your state, with its word: there from its first on, nothing at all with none.</summary>
internal ref struct StateList(StringBuilder text, string word) {
    private bool any;

    /// <summary>Another one: what's added now.</summary>
    internal StringBuilder Next() {
        if(any) return text.Append(',');
        any = true;
        return text.Append(",\"").Append(word).Append("\":[");
    }
    internal void Name(string one) => Next().Append('"').Append(one).Append('"');
    internal readonly void End() { if(any) text.Append(']'); }
}
