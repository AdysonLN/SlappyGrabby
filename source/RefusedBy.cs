using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>Whose something somebody has turned off - "*": everyone's but those allowed.</summary>
internal sealed record RefusedBy(HashSet<string> Denies, HashSet<string> Allows) {
    internal bool Refuses(string ident) => Denies.Contains(ident) || (Denies.Contains("*") && !Allows.Contains(ident));
}
