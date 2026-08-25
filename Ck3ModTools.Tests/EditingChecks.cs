using Ck3ModTools.Clausewitz;
using Ck3ModTools.Events;
using Ck3ModTools.Game;

namespace Ck3ModTools.Tests;

/// <summary>
/// The checks that guard the app's most dangerous operation: writing over a modder's files.
///
/// The claim being tested is narrow and absolute. Changing one field of one event must change
/// exactly the bytes of that field, and nothing else in the file -- not the comments, not the blank
/// lines, not the indentation of the event three blocks down.
/// </summary>
internal static class EditingChecks
{
    public static void Run(GameRoot root)
    {
        Check.Section("Editing through the tree");

        string path = root.EventFiles()[0];
        string original = File.ReadAllText(path).Replace("\r\n", "\n");

        var database = EventDatabase.Load(root);
        var target = database.ById("tst.0003")!;

        target.Theme = "stewardship";
        target.Type = "letter_event";
        target.Hidden = true;

        string edited = target.Document.ToSource();

        Check.That("rewrote the theme in place", edited.Contains("theme = stewardship"));
        Check.That("rewrote the type in place", edited.Contains("type = letter_event"));
        Check.That("added the line that was not there", edited.Contains("hidden = yes"));

        Check.Equal("added exactly one line and changed nothing else",
            1, edited.Split('\n').Length - original.Split('\n').Length);

        Check.That("left the comment above another event alone",
            edited.Contains("# A plain character event with three options, one of which loops back."));

        Check.That("left the trailing comment on an option alone", edited.Contains("option = {\t\t# Accept"));

        Check.That("the result still parses",
            PdxParser.Parse(edited).Roots.Count(r => r.HasBlock) == 6);

        Check.That("reading it back sees the change",
            PdxParser.Parse(edited).Roots.First(r => r.KeyText == "tst.0003").Scalar("theme") == "stewardship");

        Check.Section("Editing is reversible");

        target.Theme = "default";
        target.Type = "character_event";
        target.Hidden = false;

        Check.That("undoing every change restores the file byte for byte",
            target.Document.ToSource() == original);

        Check.Section("Splicing a re-parsed event");

        // The path the source editor takes: parse what the user typed, then swap it in for the old
        // node while keeping the blank lines and comments that sat above it.
        var document = PdxDocument.Load(path);
        var old = document.Roots.First(r => r.KeyText == "tst.0006");
        var replacement = PdxParser.Parse("tst.0006 = {\n\ttype = character_event\n\ttitle = tst.0006.t\n}").Roots[0];

        Check.That("splices in the new node", document.ReplaceRoot(old, replacement));
        Check.That("kept the blank line above it", document.ToSource().Contains("}\n\ntst.0006 = {"));
        Check.That("the spliced document parses", PdxParser.Parse(document.ToSource()).Roots.Count > 0);
        Check.That("the new body is what was typed", document.ToSource().EndsWith("title = tst.0006.t\n}\n"),
            "…" + document.ToSource()[^40..].Replace("\n", "\\n"));

        Check.That("splicing a node that is not there fails rather than corrupting",
            !document.ReplaceRoot(old, replacement));

        Check.Section("Saving");

        string scratch = Path.Combine(Path.GetTempPath(), $"ck3modtools-save-{Guid.NewGuid():N}.txt");

        try
        {
            var reloaded = PdxDocument.Load(path);
            reloaded.Save(scratch);

            Check.That("a saved file is byte-identical to the one loaded",
                File.ReadAllBytes(scratch).SequenceEqual(File.ReadAllBytes(path)));

            Check.That("the UTF-8 BOM CK3 expects is preserved",
                File.ReadAllBytes(scratch)[..3].SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }));
        }
        finally
        {
            if (File.Exists(scratch)) File.Delete(scratch);
        }

        Check.Section("Node mutation helpers");

        var node = PdxParser.Parse("e = {\n\ta = 1\n}").Roots[0];

        node.SetChildScalar("b", "2");
        Check.Equal("adds a child on its own line at the sibling indent", "e = {\n\ta = 1\n\tb = 2\n}", node.ToSource());

        node.SetChildScalar("a", "9");
        Check.Equal("changes an existing child in place", "e = {\n\ta = 9\n\tb = 2\n}", node.ToSource());

        node.SetChildScalar("b", null);
        Check.Equal("removes a child", "e = {\n\ta = 9\n}", node.ToSource());

        node.SetChildScalar("c", "needs quotes");
        Check.That("quotes a value that needs it", node.ToSource().Contains("c = \"needs quotes\""));

        var quoted = PdxParser.Parse("k = \"old\"").Roots[0];
        quoted.SetValue("new");
        Check.Equal("keeps quoting on a value that was already quoted", "k = \"new\"", quoted.ToSource());
    }
}
