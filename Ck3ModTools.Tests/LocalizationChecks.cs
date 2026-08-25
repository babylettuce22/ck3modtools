using Ck3ModTools.Game;

namespace Ck3ModTools.Tests;

internal static class LocalizationChecks
{
    public static void Run(GameRoot root)
    {
        Check.Section("Localisation");

        var loc = Localization.Load(root);

        Check.Equal("reads every key", 15, loc.Count);

        // Two layouts, both normal: files in localization/english/, and files dropped straight into
        // localization/ that name their language in the filename. The game loads both.
        Check.Equal("reads a file inside the language folder", "A Whisper in the Hall", loc.Get("tst.0001.t"));
        Check.Equal("reads a *_l_english.yml sitting outside one",
            "The seal is unbroken.", loc.Get("tst.0004.desc"));
        Check.That("knows when a key is missing", !loc.Has("tst.0002.t"));
        Check.That("a null key is not a crash", loc.Get(null) is null);
        Check.That("skips the l_english header", !loc.Keys.Any(k => k.StartsWith("l_")));

        Check.Equal("strips data functions and formatting for a preview",
            "Your steward leans close. , he says, there is a matter of some delicacy.",
            Localization.Preview(loc.Get("tst.0001.desc")!));

        Check.Equal("leaves plain text alone", "The days pass.", Localization.Preview(loc.Get("tst.0003.desc")!));

        Check.Section("Localisation layering");

        // A mod inherits vanilla's text for keys it does not redefine. Without the fallback every
        // vanilla-titled event in a mod reads "no localisation found", which trains the user to
        // ignore the one warning worth reading.
        var fallback = Localization.Load(root);
        var empty = Localization.Load(root);
        empty.Overlay(fallback);

        Check.That("a key found in the fallback resolves", empty.Get("tst.0001.t") is not null);
        Check.That("a key in neither layer is still missing", empty.Get("nothing.at.all") is null);
    }
}
