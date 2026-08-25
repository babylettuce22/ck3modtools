using Ck3ModTools.Events;
using Ck3ModTools.Game;

namespace Ck3ModTools.Tests;

internal static class EventChecks
{
    public static void Run(GameRoot root)
    {
        Check.Section("Event reading");

        var database = EventDatabase.Load(root);

        Check.That("no file failed to parse",
            database.Issues.All(i => i.Severity != IssueSeverity.Error),
            string.Join(" | ", database.Issues.Select(i => i.Message)));

        Check.Equal("finds every event", 6, database.Events.Count);
        Check.Equal("finds the namespace", "tst", string.Join(",", database.Namespaces));
        Check.That("indexes by id", database.ById("tst.0001") is not null);
        Check.That("an unknown id is null", database.ById("nope.0001") is null);
        Check.That("every event is editable", database.Events.All(e => e.Editable));

        var first = database.ById("tst.0001")!;

        Check.Equal("reads type", "character_event", first.Type);
        Check.Equal("reads theme", "intrigue", first.Theme);
        Check.Equal("reads the title key", "tst.0001.t", first.TitleKey);
        Check.Equal("reads the desc key", "tst.0001.desc", first.DescKey);
        Check.Equal("carries the namespace", "tst", first.Namespace);
        Check.That("sees the trigger block", first.HasTrigger);
        Check.That("sees the immediate block", first.HasImmediate);
        Check.That("is not hidden", !first.Hidden);

        Check.Section("Options");

        var options = first.Options;
        Check.Equal("counts the options", 3, options.Count);
        Check.Equal("reads a plain name", "tst.0001.a", options[0].NameKey);
        Check.Equal("unwraps name = { text = ... }", "tst.0001.c", options[2].NameKey);
        Check.That("spots a per-option trigger", options[1].HasTrigger);
        Check.That("spots the fallback option", options[2].IsFallback);
        Check.That("keeps options in declaration order", options[0].Index == 0 && options[2].Index == 2);

        Check.Section("Hidden events");

        var hidden = database.ById("tst.0002")!;
        Check.That("reads hidden = yes", hidden.Hidden);
        Check.Equal("a hidden event has no options", 0, hidden.Options.Count);

        Check.Section("Descriptions that are not scalars");

        // desc = { first_valid = { triggered_desc = { trigger = { ... } desc = X }  desc = Y } }
        var letter = database.ById("tst.0004")!;
        var keys = letter.ReferencedLocKeys().ToList();

        Check.Equal("digs the first candidate out of first_valid", "tst.0004.greedy", letter.DescKey);
        Check.That("collects the fallback candidate too", keys.Contains("tst.0004.desc"), string.Join(",", keys));
        Check.That("does not mistake a trigger's scalar for a loc key",
            !keys.Contains("greedy"), string.Join(",", keys));
        Check.That("collects option names as loc keys", keys.Contains("tst.0004.a"));

        Check.Section("Link scanning");

        var links = first.Links;
        foreach (var link in links) Console.WriteLine($"        {link.Kind,-10} {link.Describe()}");

        Check.Equal("finds every link", 6, links.Count);

        Check.That("finds one written under if/limit",
            links.Any(l => l is { TargetId: "tst.0002", Kind: EventLinkKind.Immediate, Conditional: true, Delay: "3 days" }));

        Check.That("finds one written under else",
            links.Any(l => l is { TargetId: "tst.0003", Kind: EventLinkKind.Immediate, Conditional: true }));

        Check.That("reads a bare `trigger_event = id`",
            links.Any(l => l.TargetId == "tst.0003" && l.Delay is null));

        Check.That("finds an option link and renders its day range",
            links.Any(l => l is { TargetId: "tst.0004", Kind: EventLinkKind.Option, OptionIndex: 0, Delay: "5–10 days" }));

        Check.That("finds one nested inside a random_list",
            links.Any(l => l is { TargetId: "tst.0005", Kind: EventLinkKind.Option, Conditional: true }));

        Check.That("finds the self-link",
            links.Any(l => l is { TargetId: "tst.0001", Delay: "1 years" }));

        Check.That("finds the after link",
            links.Any(l => l is { TargetId: "tst.0006", Kind: EventLinkKind.After, Delay: "2 months" }));

        Check.That("names the option a link came from",
            links.Any(l => l.Origin.Contains("tst.0001.a")));

        Check.That("an event that fires nothing has no links", database.ById("tst.0006")!.Links.Count == 0);

        Check.Section("Dangling targets");

        var (all, dangling) = database.AllLinks();
        Check.Equal("counts every link in the folder", 8, all.Count);
        Check.Equal("spots the one id fired but not declared", "vanilla_ns.9999", string.Join(",", dangling));
    }
}
