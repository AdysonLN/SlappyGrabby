using System.Numerics;

namespace GrabbySlappy;

/// <summary>A pair at a pool table, as they say: where, and how they stand to the ball.</summary>
internal sealed record PoolSaid(string Key, int Seat, int Hand, bool Down, Vector2 Way, Vector2 Ball, float Pull, Vector2 Tilt);
