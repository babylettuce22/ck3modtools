using System.Text;

namespace Ck3ModTools.Clausewitz;

/// <summary>
/// A parsed script file: its top-level nodes, plus the tail of the file that belongs to none of
/// them.
///
/// Holds the original text alongside the tree so <see cref="RoundTrips"/> can prove the parse was
/// lossless before anything writes over the user's mod. Every save path in this app goes through
/// that check.
/// </summary>
public sealed class PdxDocument(List<PdxNode> roots, string epilogue, string source, string label)
{
    public List<PdxNode> Roots { get; } = roots;

    /// <summary>Source after the last root node — usually a trailing newline or a parting comment.</summary>
    public string Epilogue { get; set; } = epilogue;

    /// <summary>The file exactly as it was read, kept for the round-trip check.</summary>
    public string Source { get; } = source;

    /// <summary>Where this came from, for error messages. Usually the file path.</summary>
    public string Label { get; } = label;

    /// <summary>True when the file had a UTF-8 BOM. CK3 script files want one; see <see cref="Save"/>.</summary>
    public bool HadBom { get; init; }

    public static PdxDocument Load(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        string text = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));

        var document = PdxParser.Parse(text, path);
        return new PdxDocument(document.Roots, document.Epilogue, text, path) { HadBom = bom };
    }

    public string ToSource()
    {
        var sb = new StringBuilder(Source.Length + 64);
        foreach (var root in Roots) root.Write(sb);
        sb.Append(Epilogue);
        return sb.ToString();
    }

    /// <summary>
    /// Whether reprinting the untouched tree gives back the file byte for byte.
    ///
    /// Called before the tree is handed to anything that edits. A file that fails this is one the
    /// parser misread, and saving it would rewrite parts of it nobody asked to change — so the
    /// event loader marks those read-only and says which they are, rather than quietly proceeding.
    /// </summary>
    public bool RoundTrips() => ToSource() == Source;

    /// <summary>
    /// Writes the tree back, preserving the file's BOM and its newline convention.
    ///
    /// CK3 wants a BOM on script files under <c>common/</c>, <c>events/</c> and <c>history/</c>, and
    /// vanilla ships them that way. Rather than assert that, this keeps whatever the file already
    /// had — the file the game currently loads is the best evidence of what the game accepts, and a
    /// mod that has been round-tripped through another tool is not ours to re-opinionate.
    /// </summary>
    public void Save(string path)
    {
        string text = ToSource();
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: HadBom);
        File.WriteAllBytes(path, encoding.GetPreamble().Concat(encoding.GetBytes(text)).ToArray());
    }

    /// <summary>Replaces a top-level node in place, keeping the surrounding blank lines and comments.</summary>
    public bool ReplaceRoot(PdxNode old, PdxNode replacement)
    {
        int index = Roots.IndexOf(old);
        if (index < 0) return false;

        replacement.Leading = old.Leading;
        Roots[index] = replacement;
        return true;
    }
}
