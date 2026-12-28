namespace GrabbySlappy;

// (made by toon.py, the sheets with it: the race's letters, three layers of them after each other)
/// <summary>The race's own letters: where each is on its sheet, how wide.</summary>
internal static class RaceLetters {
    internal const string All = "0123456789:./!?'-,+%ABCDEFGHIJKLMNOPQRSTUVWXYZ"; internal const int Across = 12, Down = 12; internal const float Wide = 1.71875f, High = 1.75000f;   // (a place on the sheet, in letters' heights)
    internal static readonly (float From, float To)[] Ends = { (0.430f, 1.324f), (0.508f, 1.201f), (0.453f, 1.262f), (0.477f, 1.252f), (0.412f, 1.279f), (0.449f, 1.264f), (0.443f, 1.260f), (0.447f, 1.240f), (0.439f, 1.293f), (0.445f, 1.297f), (0.637f, 1.062f), (0.664f, 1.051f), (0.641f, 1.111f), (0.664f, 1.070f), (0.465f, 1.299f), (0.693f, 1.057f), (0.605f, 1.090f), (0.699f, 1.080f), (0.428f, 1.262f), (0.176f, 1.496f), (0.414f, 1.293f), (0.445f, 1.305f), (0.471f, 1.303f), (0.387f, 1.293f), (0.475f, 1.299f), (0.512f, 1.295f), (0.424f, 1.254f), (0.395f, 1.316f), (0.504f, 1.248f), (0.438f, 1.258f), (0.406f, 1.326f), (0.451f, 1.291f), (0.340f, 1.426f), (0.398f, 1.307f), (0.410f, 1.307f), (0.453f, 1.291f), (0.379f, 1.295f), (0.389f, 1.338f), (0.473f, 1.250f), (0.449f, 1.338f), (0.398f, 1.320f), (0.416f, 1.336f), (0.340f, 1.389f), (0.416f, 1.348f), (0.436f, 1.342f), (0.436f, 1.268f) };
}
