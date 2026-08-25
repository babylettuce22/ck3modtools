using Ck3ModTools.Game;

namespace Ck3ModTools.Tests;

/// <summary>
/// Runs every check against the fixture mod and reports.
///
/// The fixture under <c>Fixture/</c> is a small mod written to look like vanilla rather than like
/// test data: BOMs where CK3 has them, tabs, comments mid-block, a <c>random_list</c>, a
/// <c>first_valid</c> description, an event that fires itself, and a link to an id the mod does not
/// declare. Every one of those is something that broke an earlier draft of the parser or the link
/// scanner, which is why they are all in one file.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        // Opt-in sweep over a folder this repository does not ship -- a real mod, or a CK3 install.
        // See CorpusCheck for why that is the more honest test of the parser.
        if (args is ["--corpus", var corpusPath, ..]) return CorpusCheck.Run(corpusPath);

        string fixturePath = args.Length > 0
            ? args[0]
            : Path.Combine(AppContext.BaseDirectory, "Fixture");

        var root = GameRoot.Resolve(fixturePath);

        if (root is null)
        {
            Console.Error.WriteLine($"Could not resolve the fixture mod at {fixturePath}.");
            return 2;
        }

        RootChecks.Run(root);
        ParserChecks.Run(root);
        EventChecks.Run(root);
        GraphChecks.Run(root);
        LocalizationChecks.Run(root);
        VocabularyChecks.Run(root);
        EditingChecks.Run(root);

        Console.WriteLine();
        Console.WriteLine(Check.Failures == 0
            ? $"All {Check.Total} checks passed."
            : $"{Check.Failures} of {Check.Total} checks FAILED.");

        return Check.Failures == 0 ? 0 : 1;
    }
}
