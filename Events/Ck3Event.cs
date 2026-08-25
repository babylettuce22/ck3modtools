using Ck3ModTools.Clausewitz;

namespace Ck3ModTools.Events;

/// <summary>
/// One event, as a view over the <see cref="PdxNode"/> it was read from rather than as a copy of
/// it.
///
/// The distinction matters for editing: the fields below are read out of <see cref="Node"/> on
/// demand and the setters write straight back into it, so the tree stays the single source of truth
/// and saving is just reprinting the document. Nothing here caches a value that the raw editor
/// could then contradict.
/// </summary>
public sealed class Ck3Event
{
    public Ck3Event(PdxNode node, PdxDocument document, string filePath, string @namespace)
    {
        Node = node;
        Document = document;
        FilePath = filePath;
        Namespace = @namespace;
    }

    public PdxNode Node { get; internal set; }

    public PdxDocument Document { get; }

    public string FilePath { get; }

    /// <summary>The <c>namespace</c> declared above this event in its file, or "" if there was none.</summary>
    public string Namespace { get; }

    /// <summary><c>my_ns.0001</c> — the key the block is declared under, and how it is referenced.</summary>
    public string Id => Node.KeyText;

    public int Line => Node.Line;

    /// <summary>
    /// False when the file this came from did not survive a parse/reprint round trip.
    ///
    /// Such a file is still shown and still browsable — the parse is good enough to read — but
    /// saving it could rewrite bytes nobody asked to change, so the editor refuses to write it and
    /// says why instead.
    /// </summary>
    public bool Editable { get; init; } = true;

    // ---------------------------------------------------------------- fields

    /// <summary><c>character_event</c>, <c>letter_event</c>, <c>court_event</c>, and so on.</summary>
    public string? Type
    {
        get => Node.Scalar("type");
        set => Node.SetChildScalar("type", value);
    }

    public string? TitleKey => LocKeyOf("title");

    public string? DescKey => LocKeyOf("desc");

    public string? Theme
    {
        get => Node.Scalar("theme");
        set => Node.SetChildScalar("theme", value);
    }

    /// <summary><c>scope = none</c> on an event that runs without a character in scope.</summary>
    public string? Scope => Node.Scalar("scope");

    /// <summary>
    /// Whether the event fires without showing a window.
    ///
    /// Read from <c>hidden = yes</c>, which is what vanilla writes. A hidden event has no title and
    /// no options, so the list and the graph both draw it differently — it is a step in a chain
    /// rather than something a player ever sees.
    /// </summary>
    public bool Hidden
    {
        get => IsYes(Node.Scalar("hidden"));
        set => Node.SetChildScalar("hidden", value ? "yes" : null);
    }

    /// <summary>An event with no <c>on_action</c> or parent pointing at it, declared as such.</summary>
    public bool Orphan => IsYes(Node.Scalar("orphan"));

    public bool HasTrigger => Node.Find("trigger") is not null;

    public bool HasImmediate => Node.Find("immediate") is not null;

    /// <summary>The <c>option = { }</c> blocks in declaration order — what the player can pick.</summary>
    public List<Ck3EventOption> Options
    {
        get
        {
            var options = new List<Ck3EventOption>();
            int index = 0;
            foreach (var node in Node.FindAll("option"))
                options.Add(new Ck3EventOption(node, index++));
            return options;
        }
    }

    /// <summary>Every event this one can fire, found by walking the whole block. See <see cref="EventLinkScanner"/>.</summary>
    public List<EventLink> Links => EventLinkScanner.Scan(this);

    // ---------------------------------------------------------------- display

    /// <summary>
    /// Every localisation key this event references in a slot the game will try to look up.
    ///
    /// Used by the validation pass to flag an event whose title key does not exist, which is the
    /// single most common thing wrong with a half-finished event chain and shows up in game as a
    /// raw key in the title bar.
    /// </summary>
    public IEnumerable<string> ReferencedLocKeys()
    {
        foreach (string slot in (string[])["title", "desc", "left_portrait", "flavor"])
        {
            var node = Node.Find(slot);
            if (node is null) continue;

            foreach (string key in LocKeysIn(node)) yield return key;
        }

        foreach (var option in Options)
            if (option.NameKey is { Length: > 0 } key)
                yield return key;
    }

    private string? LocKeyOf(string slot)
    {
        var node = Node.Find(slot);
        if (node is null) return null;
        foreach (string key in LocKeysIn(node)) return key;
        return null;
    }

    /// <summary>
    /// The loc keys inside a title or desc slot, which is not always a scalar.
    ///
    /// <c>desc = my.0001.desc</c> is the easy case. The others are <c>first_valid</c>,
    /// <c>random_valid</c> and <c>triggered_desc</c>, which wrap one or more candidates in blocks;
    /// all of them bottom out in a <c>desc</c> or <c>text</c> scalar, so the rule is "any scalar
    /// under a slot that is not part of a trigger".
    /// </summary>
    private static IEnumerable<string> LocKeysIn(PdxNode slot)
    {
        if (!slot.HasBlock)
        {
            if (slot.ValueText is { Length: > 0 } scalar) yield return scalar;
            yield break;
        }

        foreach (var node in slot.Descendants())
        {
            // A trigger inside a triggered_desc is conditions, not text; every scalar under it is a
            // scope or a value and none of them is a loc key.
            if (node.HasBlock) continue;
            if (!node.IsBare && node.KeyText is not ("desc" or "text")) continue;
            if (HasTriggerAncestor(slot, node)) continue;

            string? key = node.IsBare ? node.KeyText : node.ValueText;
            if (!string.IsNullOrEmpty(key)) yield return key;
        }
    }

    private static bool HasTriggerAncestor(PdxNode slot, PdxNode target)
    {
        foreach (var child in slot.Children)
        {
            if (child.KeyText is "trigger" or "limit" && Contains(child, target)) return true;
            if (HasTriggerAncestor(child, target)) return true;
        }
        return false;
    }

    private static bool Contains(PdxNode parent, PdxNode target)
    {
        foreach (var node in parent.Descendants())
            if (ReferenceEquals(node, target)) return true;
        return false;
    }

    internal static bool IsYes(string? value) =>
        string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Id;
}

/// <summary>One <c>option = { }</c> block: the button a player sees, and what pressing it does.</summary>
public sealed class Ck3EventOption(PdxNode node, int index)
{
    public PdxNode Node { get; } = node;

    /// <summary>Zero-based position among the event's options, which is also its order on screen.</summary>
    public int Index { get; } = index;

    /// <summary>
    /// The loc key for the button text.
    ///
    /// <c>name = my.0001.a</c> most of the time, but <c>name = { text = ... trigger = { ... } }</c>
    /// when the wording changes with circumstance, so the block form is unwrapped here rather than
    /// reported as missing.
    /// </summary>
    public string? NameKey
    {
        get
        {
            var name = Node.Find("name");
            if (name is null) return null;
            if (!name.HasBlock) return name.ValueText;

            foreach (var child in name.Descendants())
                if (!child.HasBlock && child.KeyText == "text") return child.ValueText;

            return null;
        }
    }

    /// <summary>True when the option only appears under conditions.</summary>
    public bool HasTrigger => Node.Find("trigger") is not null;

    public bool IsFallback => Ck3Event.IsYes(Node.Scalar("fallback"));
}
