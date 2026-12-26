using System;
using System.Collections.Generic;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy {
    /// <summary>(What PairAudio.cs uses of the settings.)</summary>
    internal sealed class Settings {
        public Dictionary<ulong, PairAudioSettings> PairAudio = new();
        public ulong SyncOwner;
    }
}

namespace GrabbySlappy.Tests {
    /// <summary>Which of the pairs are heard (source/PairAudio.cs).</summary>
    internal static class PairCases {
        private const nint Direct = 1, Auto = 2, Special = 3, NotAllowed = 4, Nobody = 5;   // (Special: an auto pair with choices of its own)

        private static (Settings Settings, PairSounds Pairs) Made() {
            var settings = new Settings { SyncOwner = 7 };
            return (settings, new PairSounds(settings, who => who switch {
                Direct => ("CODE", true), Auto => ("char", false), Special => ("other", false), NotAllowed => (string.Empty, false), _ => null,
            }, ident => ident == "other"));
        }

        private static string Heard(PairSounds pairs) {
            var heard = string.Empty;
            foreach(var who in new[] { Direct, Auto, Special, NotAllowed, Nobody }) if(pairs.Allow(who, out _)) heard += who;
            return heard;
        }

        internal static void Run() {
            var (settings, pairs) = Made();
            Check("pairs: all heard but one who may send nothing", Heard(pairs) == "1235", Heard(pairs));
            Check("...yours and a stranger's through no channel", pairs.Allow(0, out var none) && none == null && pairs.Allow(Nobody, out none) && none == null);
            Check("...one who isn't heard through none either", !pairs.Allow(NotAllowed, out none) && none == null);
            Check("...a pair's through the same one each time", pairs.Allow(Direct, out var one) && pairs.Allow(Direct, out var again) && one != null && one == again && one.Direct);

            Check("hearing pairs and reading their defaults save nothing", !pairs.AllMuted && !pairs.DirectMuted &&
                !pairs.Muted("char", false, false) && pairs.Override("char") == null && pairs.AutoNames.Count == 0 && settings.PairAudio.Count == 0);
            pairs.DirectMuted = true;
            Check("direct pairs muted: the others heard", Heard(pairs) == "235", Heard(pairs));
            pairs.Refresh();
            Check("...what's sounding of them stopped, of nobody else", one!.Stopped && pairs.Allow(Auto, out var auto) && !auto!.Stopped);
            pairs.Mute("CODE", false, null);
            Check("...one of them with a setting of its own: heard", Heard(pairs) == "1235", Heard(pairs));
            pairs.Mute("CODE", null, null);
            Check("...that taken back: as the group is", Heard(pairs) == "235", Heard(pairs));

            (settings, pairs) = Made();
            settings.PairAudio[settings.SyncOwner] = new() { AutoMuted = true };
            Check("auto pairs muted: not one with choices of its own", Heard(pairs) == "135", Heard(pairs));

            (_, pairs) = Made();
            pairs.Allow(Auto, out auto);
            pairs.Mute("char", true, "Somebody");
            Check("one muted: stopped, not heard, its name kept", auto!.Stopped && Heard(pairs) == "135" && pairs.AutoNames["char"] == "Somebody", Heard(pairs));
            pairs.Promote("CODE", "char");
            Check("...a direct pair now: muted by the code", Heard(pairs) == "235" && pairs.AutoNames.Count == 0 && pairs.Override("char") == null, Heard(pairs));

            (settings, pairs) = Made();
            pairs.AllMuted = true;
            Check("all muted: yours and strangers' are heard", Heard(pairs) == "5" && pairs.Allow(0, out _), Heard(pairs));
            settings.SyncOwner = 8;
            pairs.Mute("char", null, "Somebody");
            pairs.Promote("CODE", "char");
            Check("...another character: nothing to clear or promote", Heard(pairs) == "1235" && !settings.PairAudio.ContainsKey(8), Heard(pairs));
            pairs.Mute("CODE", false, null);
            Check("...their first edit saves even an explicit unmute", settings.PairAudio.Count == 2 && settings.PairAudio[7].AllMuted && pairs.Override("CODE") == false);

            (_, pairs) = Made();
            pairs.Allow(Direct, out one);
            pairs.Allow(Auto, out auto);
            Check("nothing of theirs was heard yet", pairs.HeardUntil("CODE") == 0 && pairs.HeardUntil("nobody") == 0);
            one!.Heard(SoundEngine.SoundRate);
            Check("...a second of it: known until when", pairs.HeardUntil("CODE") - Environment.TickCount64 is > 500 and <= 1000);
            pairs.Sweep();
            Check("...looked through: both still there", !one.Stopped && !auto!.Stopped);
            pairs.Clear();
            Check("cleared: all stopped, and new channels from then on", one.Stopped && auto!.Stopped && pairs.HeardUntil("CODE") == 0 && pairs.Allow(Direct, out again) && again != one);
        }
    }
}
