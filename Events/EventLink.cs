using Ck3ModTools.Clausewitz;

namespace Ck3ModTools.Events;

/// <summary>Where in an event a link was written, which is what the graph colours edges by.</summary>
public enum EventLinkKind
{
    /// <summary>Fires the moment this event does, before the player sees anything.</summary>
    Immediate,

    /// <summary>Fires when the player picks a particular option.</summary>
    Option,

    /// <summary>Fires once the window closes, whichever option was picked.</summary>
    After,

    /// <summary>Fires when the event's own trigger fails, in place of showing it.</summary>
    OnTriggerFail,

    /// <summary>Anywhere else — an effect block this tool has no special knowledge of.</summary>
    Other,
}

/// <summary>
/// One <c>trigger_event</c> written inside an event: an edge of the chain.
///
/// Kept as a record of what was written rather than of what will happen. A link under an <c>if</c>
/// is still one link, marked <see cref="Conditional"/>; the graph draws it dashed rather than
/// pretending to know whether the condition holds. Working out which branch actually runs is the
/// game's job and a static tool that claimed to would be wrong in exactly the cases that matter.
/// </summary>
public sealed class EventLink
{
    public required string SourceId { get; init; }

    /// <summary>The event fired. Empty when the link names only an <c>on_action</c>.</summary>
    public required string TargetId { get; init; }

    /// <summary>Set when the link is <c>trigger_event = { on_action = ... }</c> instead of an id.</summary>
    public string? OnAction { get; init; }

    public required EventLinkKind Kind { get; init; }

    /// <summary>Human-readable place in the event: "immediate", "option 2", "after".</summary>
    public required string Origin { get; init; }

    /// <summary>Which option, when <see cref="Kind"/> is <see cref="EventLinkKind.Option"/>.</summary>
    public int OptionIndex { get; init; } = -1;

    /// <summary><c>days = 3</c> and friends, rendered as "3 days". Null for an immediate fire.</summary>
    public string? Delay { get; init; }

    /// <summary>
    /// True when the link sits under an <c>if</c>, a <c>random_list</c>, a <c>while</c> or any other
    /// construct that may not run. Drawn dashed.
    /// </summary>
    public bool Conditional { get; init; }

    /// <summary>The <c>trigger_event</c> node itself, so selecting an edge can jump to the line.</summary>
    public required PdxNode Node { get; init; }

    public string Describe()
    {
        string target = TargetId.Length > 0 ? TargetId : $"on_action:{OnAction}";
        string delay = Delay is null ? "" : $" after {Delay}";
        string maybe = Conditional ? " (conditional)" : "";
        return $"{Origin} → {target}{delay}{maybe}";
    }
}

/// <summary>
/// Finds every <c>trigger_event</c> inside an event and works out where it was written.
///
/// A single recursive walk, carrying two things down: the section the walk started in (which
/// becomes the link's <see cref="EventLink.Kind"/>) and whether it has passed through anything
/// conditional on the way. Doing it as one walk rather than as a set of special cases per effect
/// block is what makes it find links inside constructs this tool has never heard of — a
/// <c>trigger_event</c> nested six deep inside a <c>random_list</c> in a <c>scripted_effect</c>
/// call's parameters still turns up.
/// </summary>
public static class EventLinkScanner
{
    /// <summary>
    /// Blocks whose contents may or may not execute. Anything under one of these produces a
    /// conditional link.
    /// </summary>
    private static readonly HashSet<string> Branching = new(StringComparer.OrdinalIgnoreCase)
    {
        "if", "else_if", "else", "trigger_if", "trigger_else_if", "trigger_else",
        "random", "random_list", "while", "switch", "limit",
        "random_in_list", "every_in_list", "ordered_in_list",
    };

    public static List<EventLink> Scan(Ck3Event @event)
    {
        var links = new List<EventLink>();

        Walk(@event.Node.Find("immediate"), EventLinkKind.Immediate, "immediate");
        Walk(@event.Node.Find("after"), EventLinkKind.After, "after");
        Walk(@event.Node.Find("on_trigger_fail"), EventLinkKind.OnTriggerFail, "on_trigger_fail");

        foreach (var option in @event.Options)
        {
            string label = option.NameKey is { Length: > 0 } name
                ? $"option {option.Index + 1} ({name})"
                : $"option {option.Index + 1}";

            Walk(option.Node, EventLinkKind.Option, label, option.Index);
        }

        // Anything left: an effect block at the top of the event that is not one of the named
        // sections. Rare, but a mod that puts trigger_event somewhere unusual should still show an
        // edge rather than a silently missing one.
        foreach (var child in @event.Node.Children)
        {
            if (child.KeyText is "immediate" or "after" or "on_trigger_fail" or "option") continue;
            if (child.KeyText is "trigger" or "desc" or "title") continue;
            Walk(child, EventLinkKind.Other, child.KeyText);
        }

        return links;

        void Walk(PdxNode? root, EventLinkKind kind, string origin, int optionIndex = -1)
        {
            if (root is null) return;
            Descend(root, conditional: false);

            void Descend(PdxNode node, bool conditional)
            {
                foreach (var child in node.Children)
                {
                    if (string.Equals(child.KeyText, "trigger_event", StringComparison.OrdinalIgnoreCase))
                    {
                        var link = Read(child, conditional);
                        if (link is not null) links.Add(link);
                        continue;
                    }

                    if (child.HasBlock)
                        Descend(child, conditional || Branching.Contains(child.KeyText));
                }
            }

            EventLink? Read(PdxNode node, bool conditional)
            {
                string target;
                string? onAction = null;
                string? delay = null;

                if (!node.HasBlock)
                {
                    // trigger_event = my_ns.0001
                    target = node.ValueText ?? "";
                }
                else
                {
                    target = node.Scalar("id") ?? "";
                    onAction = node.Scalar("on_action");
                    delay = ReadDelay(node);
                }

                if (target.Length == 0 && onAction is null) return null;

                return new EventLink
                {
                    SourceId = @event.Id,
                    TargetId = target,
                    OnAction = onAction,
                    Kind = kind,
                    Origin = origin,
                    OptionIndex = optionIndex,
                    Delay = delay,
                    Conditional = conditional,
                    Node = node,
                };
            }
        }
    }

    /// <summary>
    /// The delay on a <c>trigger_event</c> block, rendered for display.
    ///
    /// The unit keys are alternatives, not additive, and each may be a plain number or a range
    /// block (<c>days = { 3 10 }</c>), so both forms are folded to one string here rather than at
    /// every place that wants to show a delay.
    /// </summary>
    private static string? ReadDelay(PdxNode node)
    {
        foreach (string unit in (string[])["days", "weeks", "months", "years"])
        {
            var found = node.Find(unit);
            if (found is null) continue;

            if (!found.HasBlock) return $"{found.ValueText} {unit}";

            var range = found.BareTokens().ToList();
            if (range.Count >= 2) return $"{range[0]}–{range[1]} {unit}";
            if (range.Count == 1) return $"{range[0]} {unit}";
        }

        return null;
    }
}
