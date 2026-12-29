
namespace GrabbySlappy;

/// <summary>A pair at a card table, as they say: where, how they sit and look, what they've heard from whom.</summary>
internal sealed record CardPair(string Key, string Line, bool Sat, bool Deals, float Yaw, float Pitch, bool Peeks, string[]? Hears = null, int No = 0);
