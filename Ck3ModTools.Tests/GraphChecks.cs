using Ck3ModTools.Events;
using Ck3ModTools.Game;

namespace Ck3ModTools.Tests;

internal static class GraphChecks
{
    public static void Run(GameRoot root)
    {
        Check.Section("Graph building");

        var database = EventDatabase.Load(root);
        var seed = database.ById("tst.0001")!;

        var full = EventGraph.Build(database, [seed], hops: 3);

        Check.Equal("reaches every event plus the external one", 7, full.Nodes.Count);
        Check.That("draws the undeclared id as external", full.Find("vanilla_ns.9999")!.IsExternal);
        Check.That("declared events are not external", full.Find("tst.0003")!.IsExternal == false);
        Check.That("did not need to truncate", !full.Truncated);

        // tst.0001 links to 0002-0006 and to itself, so one hop away is six nodes.
        Check.Equal("one hop reaches the direct neighbours", 6, EventGraph.Build(database, [seed], hops: 1).Nodes.Count);
        Check.Equal("no hops is the seed alone", 1, EventGraph.Build(database, [seed], hops: 0).Nodes.Count);

        Check.That("the node cap truncates rather than growing without bound",
            EventGraph.Build(database, database.Events, hops: 3, maxNodes: 3).Truncated);

        Check.Section("Graph traversal");

        // Reached backwards: tst.0006 fires nothing, so it can only be in a graph seeded on it if
        // the walk follows incoming links too.
        var backwards = EventGraph.Build(database, [database.ById("tst.0006")!], hops: 1);
        Check.That("follows links backwards as well as forwards", backwards.Find("tst.0001") is not null);

        Check.Section("Layout");

        Check.That("no two boxes overlap", NoOverlap(full));
        Check.That("every edge got a route", full.Edges.All(e => e.Path.Length == 4));
        Check.That("the extent covers every box", full.Nodes.All(n => full.Extent.Contains(n.Bounds)));

        Check.That("a source sits left of what it fires",
            full.Find("tst.0001")!.Bounds.Left < full.Find("tst.0006")!.Bounds.Left);

        Check.That("the cycle is marked so layering terminates",
            full.Edges.Any(e => e.IsBackEdge || e.From == e.To));

        // The layout is seeded in id order rather than in hash order, so the same chain has to draw
        // the same way twice. A picture that reshuffles on reload is one nobody trusts.
        var again = EventGraph.Build(database, [seed], hops: 3);
        Check.That("is deterministic across runs",
            full.Nodes.OrderBy(n => n.Id, StringComparer.Ordinal).Select(n => n.Bounds)
                .SequenceEqual(again.Nodes.OrderBy(n => n.Id, StringComparer.Ordinal).Select(n => n.Bounds)));

        Check.Section("Layout on awkward shapes");

        Check.That("an empty graph lays out without throwing",
            EventGraph.Build(database, [], hops: 0).Nodes.Count == 0);

        var lone = EventGraph.Build(database, [database.ById("tst.0006")!], hops: 0);
        Check.That("a single node gets a sane extent", lone.Extent.Width > 0 && lone.Extent.Height > 0);
    }

    private static bool NoOverlap(EventGraph graph)
    {
        for (int i = 0; i < graph.Nodes.Count; i++)
            for (int j = i + 1; j < graph.Nodes.Count; j++)
                if (graph.Nodes[i].Bounds.IntersectsWith(graph.Nodes[j].Bounds))
                    return false;

        return true;
    }
}
