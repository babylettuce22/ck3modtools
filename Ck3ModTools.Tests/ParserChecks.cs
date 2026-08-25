using Ck3ModTools.Clausewitz;
using Ck3ModTools.Game;

namespace Ck3ModTools.Tests;

/// <summary>
/// The round-trip checks, which are the ones that matter most.
///
/// Everything the app is allowed to write to a user's mod rests on the claim that parsing and
/// reprinting a file returns it byte for byte. Each case below is a construct that broke that claim
/// at some point during the parser's development.
/// </summary>
internal static class ParserChecks
{
    public static void Run(GameRoot root)
    {
        Check.Section("Parser round-trip");

        foreach (string path in root.EventFiles().Concat(AllCommon(root)))
        {
            var document = PdxDocument.Load(path);
            Check.That($"round-trips {root.Relative(path)}", document.RoundTrips());
        }

        foreach (var (label, text) in Cases)
        {
            var document = PdxParser.Parse(text, label);
            string printed = document.ToSource();

            Check.That($"round-trips: {label}", printed == text,
                printed == text ? null : $"got “{Escape(printed)}”");
        }

        Check.Section("Parser rejection");

        Check.Throws<FormatException>("unclosed block", () => PdxParser.Parse("a = { b = 1"));
        Check.Throws<FormatException>("stray closing brace", () => PdxParser.Parse("a = 1 }"));
        Check.Throws<FormatException>("operator with no value", () => PdxParser.Parse("a = }"));

        Check.Section("Parser structure");

        var parsed = PdxParser.Parse("a = { b = 1  c = { 0.5 0.2 }  \"quoted key\" = yes }");
        var a = parsed.Roots[0];

        Check.That("reads a block", a.HasBlock);
        Check.Equal("finds a nested scalar", "1", a.Scalar("b"));
        Check.Equal("finds a bare token list", "0.5 0.2", string.Join(" ", a.Find("c")!.BareTokens()));
        Check.Equal("unquotes a quoted key", "yes", a.Scalar("quoted key"));
        Check.Equal("counts descendants", 5, a.Descendants().Count());
        Check.That("a missing key is null, not an exception", a.Scalar("nope") is null);

        var operators = PdxParser.Parse("t = { a >= 1  b != 2  c ?= 3 }").Roots[0];
        Check.Equal("keeps >= as written", ">=", operators.Find("a")!.Operator);
        Check.Equal("keeps != as written", "!=", operators.Find("b")!.Operator);
        Check.Equal("keeps ?= as written", "?=", operators.Find("c")!.Operator);

        Check.Section("Line numbers");

        var lined = PdxParser.Parse("# comment\n\nfirst = { }\n\nsecond = { }\n");
        Check.Equal("first block's line", 3, lined.Roots[0].Line);
        Check.Equal("second block's line", 5, lined.Roots[1].Line);
    }

    private static IEnumerable<string> AllCommon(GameRoot root) =>
        Directory.Exists(root.CommonDir)
            ? Directory.EnumerateFiles(root.CommonDir, "*.txt", SearchOption.AllDirectories)
            : [];

    /// <summary>Each of these is a shape found in vanilla script, or one a mod is allowed to write.</summary>
    private static readonly (string Label, string Text)[] Cases =
    [
        ("empty file", ""),
        ("comment only", "# nothing here\n"),
        ("no trailing newline", "a = 1"),
        ("empty block", "a = { }"),
        ("block with no operator", "types Foo { x = 1 }"),
        ("every comparison operator", "x = { a >= 1  b <= 2  c != 3  d < 4  e > 5  f ?= 6 }"),
        ("bare token list", "color = { 0.5 0.2 0.1 }"),
        ("anonymous nested blocks", "list = { { a = 1 } { b = 2 } }"),
        ("escaped quote in a string", "desc = \"he said \\\"no\\\" loudly\""),
        ("backslash in a path", "icon = \"gfx\\interface\\icon.dds\""),
        ("comments in every position", "# top\na = 1 # trailing\n\n# gap\nb = { # inner\n\tc = 2 # deep\n} # after\n# end\n"),
        ("windows line endings", "a = 1\r\nb = 2\r\n"),
        ("mixed tabs and CRLF", "a = {\r\n\t\tb = 1\r\n}\r\n"),
        ("script variables", "@x = 10\ny = @x"),
        ("inline script parameters", "effect = { add_gold = $AMOUNT$ }"),
        ("scope colons", "trigger = { scope:actor = { is_alive = yes } }"),
        ("data functions in a string", "text = \"[ROOT.Char.GetFirstName] rides out\""),
        ("negative and decimal numbers", "m = { a = -0.5  b = +2  c = .25 }"),
        ("deeply nested", "a = { b = { c = { d = { e = { f = 1 } } } } }"),

        // Constructs that appear in vanilla but not in the fixture mod. The bar for each is
        // round-trip safety rather than a faithful tree: the parser is allowed to read `@[ x * 2 ]`
        // as a run of loose tokens, because it never has to understand the maths -- it only has to
        // put every byte back. Reading them as structure is what would make them dangerous.
        ("inline maths", "a = { value = @[ base * 2 ] }"),
        ("inline maths, no spaces", "a = { value = @[base*2] }"),
        ("inline script parameter with default", "effect = { add_gold = $GOLD|10$ }"),
        ("inline script conditional block", "e = {\n\t[[ISBAD]\n\t\tadd_stress = 10\n\t]\n}"),
        ("a parameter used as a key", "x = { $ITEM$ = yes }"),
        ("scope chain", "t = { scope:actor.house.house_head = { is_alive = yes } }"),
        ("comparison with no spaces", "t = { gold>=100 }"),
        ("no spaces anywhere", "a={b=1 c=2}"),
        ("hsv colour", "c = hsv{ 0.5 0.2 0.1 }"),
        ("block after a quoted head", "blockoverride \"icon\" { x = 1 }"),
        ("trailing whitespace on a line", "a = 1   \n\t\nb = 2\n"),
        ("non-ascii in a value", "name = \"\u00c6var \u00derson\"\n"),
    ];

    private static string Escape(string text) => text.Replace("\n", "\\n").Replace("\t", "\\t").Replace("\r", "\\r");
}
