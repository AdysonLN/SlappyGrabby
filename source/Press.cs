using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

/// <summary>Tracks an active mouse press for grabbing, sliding on skin, group mirroring, or approaching a target.</summary>
internal sealed class Press {
    public Target Target;
    public Vector2 StartMouse;
    public Vector2? LeanMouse;        // where the mouse was as your other hand last slid along something (null: it's moved on since)
    public double StartTime;
    public bool Grabbing;
    public Target? Pair;          // group grab: the other cheek / breast, moved along with it
    public bool Hands;            // grabbed with your character's hand(s), not by dragging
    public ImGuiMouseButton Button;   // left click: your left hand; right click: your right hand
    internal int Side => Button == ImGuiMouseButton.Right ? 1 : 0;
    public int Vertex = -1;           // the skin point clicked (the hand goes there), -1: by circle
    public SurfaceHit Hit;            // (...and where on the skin's surface: a hand resting on the skin lands right there)
    public HandHold? Touch;           // a hand resting on the skin (anywhere): it slides along under the mouse
    public bool Approaching;          // too far for your hand: walking over to them (the button still held) - grabbed once in reach
    public DateTime ApproachAt;
    public DateTime? ArrivedAt;       // (got there and the hand still doesn't reach: a moment more, then the normal grab)
    public bool Closer;               // (got there and still not: stepping right up to them)
    public Vector3 ActorAtPress;      // (where they stood when it started: the part moves on with them)
}
