namespace GrabbySlappy;

// What a vape's and a water pipe's four colours are called, and some that go together.
internal static partial class PropNames {
    internal static (string[] Parts, (string Name, string Dyes)[] Sets) RpGlassWords(string type) => type switch {
        "rp_vape" => (RpPodParts, RpPodSets), "rp_vapepen" => (RpPenParts, RpPenSets), _ => (RpPipeParts, RpPipeSets) };
    private static readonly string[] RpPodParts = { "Body", "Panel", "Metal", "Liquid" }, RpPenParts = { "Body", "Mouthpiece", "Metal", "Liquid" }, RpPipeParts = { "Glass", "Rims", "Pipe and bowl", "Water" };
    private static readonly (string, string)[] RpPodSets = {
        ("Black and pink", "23252ce85a9bc9cdd4d97a1e"), ("All black", "1b1c202a2c323b3e44b8661a"), ("White and gold", "f1ede4e2c27ae3b65ae0a24a"), ("Baby pink", "f4b6ccfdeaf1e6dadff08fb4"), ("Lilac", "bfaee68f74cfd5d8de9a6fd0"),
        ("Mint", "a9dcc92f3a38d5d8de6fcfa8"), ("Sky", "8fbfeaf3f7fbd5d8de5aa9e0"), ("Red", "b3182b1d1c20c9cdd4d8432f"), ("Lime", "23252cb6e03ac9cdd49bd22a"), ("Sunset", "3b2350f0803ce3b65af0506a"),
    };
    private static readonly (string, string)[] RpPenSets = {
        ("Midnight", "2a2f6b17181cc9cdd46fd0c4"), ("All black", "1b1c2017181c3b3e44b8661a"), ("White and gold", "f1ede4f1ede4e3b65ae0a24a"), ("Baby pink", "f4b6ccfff5f9e6dadff08fb4"), ("Lilac", "bfaee6f4effcd5d8de9a6fd0"),
        ("Mint", "a9dcc9f2fbf7d5d8de6fcfa8"), ("Red", "b3182b17181cc9cdd4d8432f"), ("Purple", "5a2a8c17181cb9a6e0c05ae0"), ("Lime", "23252c23252cb6e03a9bd22a"),
    };
    private static readonly (string, string)[] RpPipeSets = {
        ("Clear", "dcebe8a9d3cbdcebe86cb9d2"), ("Ice blue", "cfe2f57fb4eacfe2f57fb4ea"), ("Green", "cfe8d25fae78a9d8b48fc9a0"), ("Pink", "f7d6e2f0559ff7a9c9f0a6c2"), ("Purple", "ddcff28d5fd0c9b0ec9a7fd8"),
        ("Amber", "f0dcbcd08a34e8c07ae0b060"), ("Black rims", "dfe4e61b1b2055585c7fa9b8"), ("Smoked", "8a8f964a4e55a0a5ab6f8792"),
    };
}
