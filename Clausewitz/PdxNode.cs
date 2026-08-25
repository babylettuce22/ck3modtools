using System.Text;

namespace Ck3ModTools.Clausewitz;

/// <summary>
/// One item of a Paradox script file, holding enough of the original source to reprint itself byte
/// for byte.
///
/// Every node carries the raw text that sat around it — the comments, blank lines and tabs a modder
/// wrote — rather than a normalised shape. That is the whole point of the type: a tool that
/// reformats a 4,000-line vanilla event file to change one <c>days = 3</c> is a tool nobody dares
/// point at their mod. Editing sets <see cref="Value"/> or splices children and leaves every other
/// byte of the file exactly where it was.
///
/// The shape is deliberately loose because Clausewitz is. A node is any of:
/// <list type="bullet">
/// <item><c>key = value</c> — <see cref="Key"/>, <see cref="Operator"/>, <see cref="Value"/>.</item>
/// <item><c>key = { ... }</c> — the same, with <see cref="HasBlock"/> and <see cref="Children"/>.</item>
/// <item><c>key { ... }</c> — no operator; the game accepts it and vanilla uses it.</item>
/// <item><c>value</c> alone — a list element such as the <c>1 2 3</c> inside <c>color = { 1 2 3 }</c>,
///       where <see cref="Key"/> holds the token and <see cref="IsBare"/> is set.</item>
/// <item><c>{ ... }</c> alone — an anonymous block, as found in lists of lists.</item>
/// </list>
///
/// Nothing here validates. It does not know what an event is, which effects exist, or whether a
/// scope resolves — CK3 and ck3-tiger answer that better, and a parser that guesses would reject
/// files the game accepts.
/// </summary>
public sealed class PdxNode
{
    /// <summary>Raw source between the previous node and this one: whitespace, blank lines, comments.</summary>
    public string Leading { get; set; } = "";

    /// <summary>The key token exactly as written, quotes included. Null only for an anonymous block.</summary>
    public string? Key { get; set; }

    /// <summary>Whitespace between the key and the operator (or the opening brace).</summary>
    public string KeyOpGap { get; set; } = "";

    /// <summary><c>=</c>, <c>==</c>, <c>!=</c>, <c>&gt;=</c>, <c>&lt;=</c>, <c>&gt;</c>, <c>&lt;</c> or
    /// <c>?=</c>. Null when the item is a bare token or a brace directly follows the key.</summary>
    public string? Operator { get; set; }

    /// <summary>Whitespace between the operator and the value or opening brace.</summary>
    public string OpValueGap { get; set; } = "";

    /// <summary>The scalar right-hand side exactly as written, quotes included. Null for blocks.</summary>
    public string? Value { get; set; }

    /// <summary>True when this node's value is a <c>{ ... }</c> block, even an empty one.</summary>
    public bool HasBlock { get; set; }

    public List<PdxNode> Children { get; } = [];

    /// <summary>Raw source between the last child and the closing brace.</summary>
    public string InnerTrailing { get; set; } = "";

    /// <summary>True when the item is a lone token in a list rather than a <c>key = value</c> pair.</summary>
    public bool IsBare { get; set; }

    /// <summary>Byte offset of the node's first token in the file it was parsed from.</summary>
    public int SourceStart { get; set; }

    /// <summary>1-based line the node starts on, for "go to file" and for error messages.</summary>
    public int Line { get; set; }

    // ---------------------------------------------------------------- reading

    /// <summary>The key with any surrounding quotes stripped. Empty for an anonymous block.</summary>
    public string KeyText => Unquote(Key) ?? "";

    /// <summary>The scalar value with any surrounding quotes stripped, or null for a block.</summary>
    public string? ValueText => Unquote(Value);

    /// <summary>First child with this key, matched case-insensitively as the game does.</summary>
    public PdxNode? Find(string key)
    {
        foreach (var child in Children)
            if (!child.IsBare && string.Equals(child.KeyText, key, StringComparison.OrdinalIgnoreCase))
                return child;
        return null;
    }

    public IEnumerable<PdxNode> FindAll(string key)
    {
        foreach (var child in Children)
            if (!child.IsBare && string.Equals(child.KeyText, key, StringComparison.OrdinalIgnoreCase))
                yield return child;
    }

    /// <summary>The unquoted scalar under <paramref name="key"/>, or null if absent or a block.</summary>
    public string? Scalar(string key) => Find(key)?.ValueText;

    /// <summary>Every node beneath this one, this one excluded, depth first in source order.</summary>
    public IEnumerable<PdxNode> Descendants()
    {
        foreach (var child in Children)
        {
            yield return child;
            foreach (var deeper in child.Descendants()) yield return deeper;
        }
    }

    /// <summary>The bare tokens directly inside this block, as in <c>{ 0.5 0.2 0.1 }</c>.</summary>
    public IEnumerable<string> BareTokens()
    {
        foreach (var child in Children)
            if (child.IsBare) yield return child.KeyText;
    }

    // ---------------------------------------------------------------- editing

    /// <summary>
    /// Replaces the scalar right-hand side, quoting only if the old one was quoted or the new text
    /// needs it. Turns a block node into a scalar one if called on a block, which is how the
    /// inspector can rewrite a field it does not otherwise understand.
    /// </summary>
    public void SetValue(string text)
    {
        bool wasQuoted = Value is { Length: >= 2 } v && v[0] == '"';
        Value = wasQuoted || NeedsQuotes(text) ? Quote(text) : text;

        if (HasBlock)
        {
            HasBlock = false;
            Children.Clear();
            InnerTrailing = "";
        }

        Operator ??= "=";
        if (KeyOpGap.Length == 0) KeyOpGap = " ";
        if (OpValueGap.Length == 0) OpValueGap = " ";
        IsBare = false;
    }

    /// <summary>
    /// Sets <c>key = value</c> among the children, adding the line if it is not already there and
    /// removing it when <paramref name="text"/> is null.
    /// </summary>
    public void SetChildScalar(string key, string? text)
    {
        var existing = Find(key);

        if (text is null)
        {
            if (existing is not null) Children.Remove(existing);
            return;
        }

        if (existing is not null) { existing.SetValue(text); return; }

        var node = new PdxNode { Key = key, KeyOpGap = " ", Operator = "=", OpValueGap = " " };
        node.SetValue(text);
        node.Leading = ChildIndent();
        Children.Add(node);
    }

    /// <summary>
    /// Leading trivia to give a freshly added child so it lands on its own line at the same indent
    /// as its siblings.
    ///
    /// Copied off the last existing child rather than computed from a depth counter, because a file
    /// indented with tabs and one indented with four spaces both have to come back out the way they
    /// went in, and the file itself is the only honest source for which this is.
    /// </summary>
    private string ChildIndent()
    {
        for (int i = Children.Count - 1; i >= 0; i--)
        {
            string leading = Children[i].Leading;
            int lastBreak = leading.LastIndexOf('\n');
            if (lastBreak >= 0) return "\n" + leading[(lastBreak + 1)..];
        }

        // No child sits on its own line yet, so there is nothing to copy. One level in from
        // whatever the closing brace is indented to keeps the block readable either way.
        int trailingBreak = InnerTrailing.LastIndexOf('\n');
        string closeIndent = trailingBreak >= 0 ? InnerTrailing[(trailingBreak + 1)..] : "";
        return "\n" + closeIndent + "\t";
    }

    // ---------------------------------------------------------------- printing

    /// <summary>The node exactly as it appeared in the file, its leading trivia included.</summary>
    public string ToSource()
    {
        var sb = new StringBuilder();
        Write(sb);
        return sb.ToString();
    }

    /// <summary>The node without its leading trivia — what the raw-text editor shows and re-parses.</summary>
    public string ToBodySource()
    {
        var sb = new StringBuilder();
        string saved = Leading;
        Leading = "";
        try { Write(sb); } finally { Leading = saved; }
        return sb.ToString();
    }

    public void Write(StringBuilder sb)
    {
        sb.Append(Leading);
        if (Key is not null) sb.Append(Key);

        if (Operator is not null) sb.Append(KeyOpGap).Append(Operator);

        if (HasBlock)
        {
            sb.Append(OpValueGap).Append('{');
            foreach (var child in Children) child.Write(sb);
            sb.Append(InnerTrailing).Append('}');
        }
        else if (Value is not null)
        {
            sb.Append(OpValueGap).Append(Value);
        }
    }

    public override string ToString() => ToBodySource();

    // ---------------------------------------------------------------- helpers

    public static string? Unquote(string? token)
    {
        if (token is null) return null;
        if (token.Length >= 2 && token[0] == '"' && token[^1] == '"')
            return token[1..^1].Replace("\\\"", "\"");
        return token;
    }

    public static string Quote(string text) => '"' + text.Replace("\"", "\\\"") + '"';

    private static bool NeedsQuotes(string text)
    {
        if (text.Length == 0) return true;
        foreach (char c in text)
            if (char.IsWhiteSpace(c) || c is '{' or '}' or '=' or '#' or '"') return true;
        return false;
    }
}
