using Ck3ModTools.Clausewitz;

namespace Ck3ModTools.Tests;

/// <summary>
/// Round-trips every script file under a folder and reports what did not survive.
///
/// This is the check that decides whether the app will let you edit a file at all, run over real
/// content instead of over a fixture. The fixture is written to cover constructs; a real mod or a
/// real install is written by people who did not know what this parser would find hard, which is
/// exactly why it is the better test.
///
/// Opt-in, because it needs a folder this repository does not ship:
/// <code>dotnet run --project Ck3ModTools.Tests -- --corpus "C:\...\Crusader Kings III\game"</code>
///
/// Anything it reports is a parser gap worth fixing. Until it is, the app marks those files
/// read-only rather than risking them, so a failure here is a limitation rather than a hazard.
/// </summary>
internal static class CorpusCheck
{
    private static readonly string[] ScriptExtensions = [".txt", ".gui", ".mod", ".info"];

    public static int Run(string path)
    {
        if (!Directory.Exists(path))
        {
            Console.Error.WriteLine($"No such folder: {path}");
            return 2;
        }

        Console.WriteLine($"Round-tripping every script file under {path}");
        Console.WriteLine();

        int survived = 0, differed = 0, threw = 0, nodes = 0;
        long bytes = 0;

        foreach (string file in Directory
            .EnumerateFiles(path, "*.*", SearchOption.AllDirectories)
            .Where(f => ScriptExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            string shown = file[(path.Length + 1)..];

            PdxDocument document;
            try
            {
                document = PdxDocument.Load(file);
            }
            catch (Exception ex) when (ex is FormatException or IOException)
            {
                threw++;
                Console.WriteLine($"THREW  {shown}");
                Console.WriteLine($"         {ex.Message}");
                continue;
            }

            bytes += new FileInfo(file).Length;
            nodes += document.Roots.Sum(r => 1 + r.Descendants().Count());

            if (document.RoundTrips()) { survived++; continue; }

            differed++;
            Report(shown, document);
        }

        Console.WriteLine();
        Console.WriteLine($"{survived:N0} round-tripped · {differed:N0} differed · {threw:N0} failed to parse");
        Console.WriteLine($"{nodes:N0} nodes over {bytes / 1024:N0} KiB");

        return differed + threw == 0 ? 0 : 1;
    }

    /// <summary>
    /// Prints the first place the reprint diverges, with the surrounding text from both sides.
    ///
    /// A whole-file diff is useless here: one dropped tab shifts everything after it, and what is
    /// needed to fix the parser is the byte where it first went wrong, not the thousand that
    /// followed.
    /// </summary>
    private static void Report(string shown, PdxDocument document)
    {
        string original = document.Source;
        string printed = document.ToSource();

        int at = 0;
        while (at < original.Length && at < printed.Length && original[at] == printed[at]) at++;

        int line = original.AsSpan(0, Math.Min(at, original.Length)).Count('\n') + 1;

        Console.WriteLine($"DIFFER {shown}  — first difference on line {line}");
        Console.WriteLine($"         read    “{Window(original, at)}”");
        Console.WriteLine($"         printed “{Window(printed, at)}”");
    }

    private static string Window(string text, int at)
    {
        int from = Math.Max(0, at - 30);
        int to = Math.Min(text.Length, at + 40);

        return text[from..to].Replace("\n", "\\n").Replace("\t", "\\t").Replace("\r", "\\r");
    }
}
