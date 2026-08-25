using System.Drawing;

namespace Ck3ModTools.Events;

/// <summary>One box on the canvas: an event, or an id something fires that this root does not declare.</summary>
public sealed class GraphNode(string id, Ck3Event? @event)
{
    public string Id { get; } = id;

    /// <summary>Null for an id referenced but not declared here — a vanilla event a mod fires, usually.</summary>
    public Ck3Event? Event { get; } = @event;

    public bool IsExternal => Event is null;

    public List<GraphEdge> Outgoing { get; } = [];
    public List<GraphEdge> Incoming { get; } = [];

    /// <summary>Column, left to right. Assigned by <see cref="GraphLayout"/>.</summary>
    public int Layer { get; set; }

    /// <summary>Position within the column, top to bottom.</summary>
    public int Order { get; set; }

    public RectangleF Bounds { get; set; }

    public PointF ExitPoint => new(Bounds.Right, Bounds.Top + Bounds.Height / 2);
    public PointF EntryPoint => new(Bounds.Left, Bounds.Top + Bounds.Height / 2);

    /// <summary>Second line in the box: the event's title text, its type, or why it is hollow.</summary>
    public string Subtitle { get; set; } = "";

    public override string ToString() => Id;
}

/// <summary>One arrow: a single <c>trigger_event</c> written somewhere in the source event.</summary>
public sealed class GraphEdge(GraphNode from, GraphNode to, EventLink link)
{
    public GraphNode From { get; } = from;
    public GraphNode To { get; } = to;
    public EventLink Link { get; } = link;

    /// <summary>
    /// True when the edge points back to an earlier column, which means the chain has a cycle.
    ///
    /// Cycles are normal in CK3 — a "keep going" option that re-fires the same event is a standard
    /// shape — so these are drawn as a routed loop rather than treated as a problem. They are only
    /// singled out at all because the layering has to ignore them to terminate.
    /// </summary>
    public bool IsBackEdge { get; set; }

    /// <summary>Bezier control points filled in by the layout: start, two controls, end.</summary>
    public PointF[] Path { get; set; } = [];
}

/// <summary>
/// The event chain as a drawable graph, built from whichever events the list is currently showing.
///
/// Built per view rather than once for the whole root, because "every event in vanilla" is forty
/// thousand edges and no layout makes that legible. The interesting question is always a local one
/// — what does this chain do — so the builder takes a seed set and a hop count and grows outward
/// from there.
/// </summary>
public sealed class EventGraph
{
    private readonly Dictionary<string, GraphNode> _nodes = new(StringComparer.OrdinalIgnoreCase);

    public List<GraphNode> Nodes { get; } = [];
    public List<GraphEdge> Edges { get; } = [];

    /// <summary>The bounding box of every laid-out node, used to fit the view.</summary>
    public RectangleF Extent { get; private set; }

    /// <summary>
    /// True when the expansion hit its node cap and stopped early.
    ///
    /// Worth surfacing rather than silently cropping: a graph that is missing half a chain looks
    /// exactly like a chain that ends there, and a modder who cannot tell the two apart will
    /// conclude the wrong thing about their mod.
    /// </summary>
    public bool Truncated { get; private set; }

    /// <summary>
    /// Grows a graph outward from <paramref name="seeds"/>.
    ///
    /// <paramref name="hops"/> is how far to follow links away from the seed set, in both
    /// directions — an event that fires the seed is as much part of the chain as one the seed
    /// fires, and a modder tracing "where does this come from" needs the former. Zero means the
    /// seeds and the links strictly between them, which is what the by-file and by-namespace views
    /// want.
    ///
    /// <paramref name="maxNodes"/> is a legibility bound, not a performance one. Some vanilla
    /// namespaces reach a thousand events through two hops, and no layout of a thousand boxes tells
    /// anyone anything; the graph stops growing there and says it did.
    /// </summary>
    public static EventGraph Build(EventDatabase database, IEnumerable<Ck3Event> seeds, int hops, int maxNodes = 350)
    {
        var graph = new EventGraph();

        // Reverse index, built once: an event knows what it fires, but nothing knows what fires it
        // without reading every other event first.
        var incoming = new Dictionary<string, List<EventLink>>(StringComparer.OrdinalIgnoreCase);
        foreach (var @event in database.Events)
        {
            foreach (var link in @event.Links)
            {
                if (link.TargetId.Length == 0) continue;

                if (!incoming.TryGetValue(link.TargetId, out var sources))
                    incoming[link.TargetId] = sources = [];

                sources.Add(link);
            }
        }

        var included = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var frontier = new List<string>();

        foreach (var seed in seeds)
        {
            if (included.Count >= maxNodes) { graph.Truncated = true; break; }
            if (included.Add(seed.Id)) frontier.Add(seed.Id);
        }

        for (int hop = 0; hop < hops && frontier.Count > 0; hop++)
        {
            var next = new List<string>();

            foreach (string id in frontier)
            {
                if (included.Count >= maxNodes) { graph.Truncated = true; break; }

                if (database.ById(id) is { } @event)
                {
                    foreach (var link in @event.Links)
                        if (link.TargetId.Length > 0 && included.Add(link.TargetId)) next.Add(link.TargetId);
                }

                // Backwards as well as forwards: an event that fires the seed is as much part of
                // the chain as one the seed fires, and "where does this come from" is the question
                // a modder most often cannot answer by reading a single file.
                if (incoming.TryGetValue(id, out var sources))
                    foreach (var link in sources)
                        if (included.Add(link.SourceId)) next.Add(link.SourceId);
            }

            frontier = next;
        }

        foreach (string id in included) graph.NodeFor(id, database.ById(id));

        // Edges last, so both ends already exist. A target outside the included set is skipped
        // rather than pulled in: the hop count is the user's answer to how much to show, and
        // quietly exceeding it is how these views become unreadable.
        foreach (string id in included)
        {
            var @event = database.ById(id);
            if (@event is null) continue;

            foreach (var link in @event.Links)
            {
                if (link.TargetId.Length == 0) continue;
                if (!graph._nodes.TryGetValue(link.TargetId, out var target)) continue;

                var edge = new GraphEdge(graph._nodes[id], target, link);
                graph.Edges.Add(edge);
                edge.From.Outgoing.Add(edge);
                edge.To.Incoming.Add(edge);
            }
        }

        GraphLayout.Apply(graph);
        return graph;
    }

    private GraphNode NodeFor(string id, Ck3Event? @event)
    {
        if (_nodes.TryGetValue(id, out var existing)) return existing;

        var node = new GraphNode(id, @event)
        {
            Subtitle = @event is null ? "not in this folder" : @event.Type ?? "character_event",
        };

        _nodes[id] = node;
        Nodes.Add(node);
        return node;
    }

    public GraphNode? Find(string id) => _nodes.GetValueOrDefault(id);

    internal void SetExtent(RectangleF extent) => Extent = extent;
}
