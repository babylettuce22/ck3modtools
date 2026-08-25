using System.Drawing;

namespace Ck3ModTools.Events;

/// <summary>
/// Places the nodes of an <see cref="EventGraph"/> in columns, left to right, in the order the chain
/// runs.
///
/// A layered (Sugiyama-style) layout, which is the right family for this because event chains are
/// directed and shallow: a player's path through one reads as a sequence of steps, and any layout
/// that does not put "fires" to the right of "fired by" fights what the reader is looking for.
/// Four passes:
///
/// <list type="number">
/// <item>Find back edges, so a chain that loops does not make layering diverge.</item>
/// <item>Assign columns by longest path, so an event sits one right of its latest predecessor.</item>
/// <item>Order within each column by repeated median sweeps, which is what untangles the arrows.</item>
/// <item>Nudge rows toward the average of each node's neighbours, so long runs come out straight.</item>
/// </list>
///
/// Deliberately not exact. The optimal versions of steps 3 and 4 are NP-hard and the heuristics are
/// what everyone actually ships; the goal here is a picture a modder can read, not a minimum.
/// </summary>
public static class GraphLayout
{
    public const float NodeWidth = 190f;
    public const float NodeHeight = 52f;

    private const float ColumnGap = 90f;
    private const float RowGap = 22f;
    private const float Margin = 40f;

    public static void Apply(EventGraph graph)
    {
        if (graph.Nodes.Count == 0)
        {
            graph.SetExtent(RectangleF.Empty);
            return;
        }

        MarkBackEdges(graph);
        AssignLayers(graph);

        var columns = BuildColumns(graph);
        OrderColumns(columns);

        AssignPositions(columns);
        StraightenRows(columns);

        RouteEdges(graph);
        graph.SetExtent(Measure(graph));
    }

    /// <summary>
    /// Marks the edges that close a cycle, by depth-first search: an edge to a node still on the
    /// stack is one.
    ///
    /// Iterative rather than recursive because a long vanilla chain is thousands of nodes deep in
    /// the worst case and this runs on the UI thread's stack.
    /// </summary>
    private static void MarkBackEdges(EventGraph graph)
    {
        var state = new Dictionary<GraphNode, int>(); // 0 unseen, 1 on stack, 2 done
        var stack = new Stack<(GraphNode Node, int NextEdge)>();

        foreach (var start in graph.Nodes)
        {
            if (state.GetValueOrDefault(start) != 0) continue;

            state[start] = 1;
            stack.Push((start, 0));

            while (stack.Count > 0)
            {
                var (node, index) = stack.Pop();

                if (index >= node.Outgoing.Count)
                {
                    state[node] = 2;
                    continue;
                }

                stack.Push((node, index + 1));

                var edge = node.Outgoing[index];
                int target = state.GetValueOrDefault(edge.To);

                if (target == 1) { edge.IsBackEdge = true; continue; }
                if (target == 2) continue;

                state[edge.To] = 1;
                stack.Push((edge.To, 0));
            }
        }
    }

    /// <summary>
    /// Longest-path layering over the graph with back edges removed.
    ///
    /// Relaxed repeatedly rather than topologically sorted, because the node list is not in
    /// dependency order and building a sort is the same work. The bound is the node count: each
    /// sweep advances at least one node's layer or the layout is settled.
    /// </summary>
    private static void AssignLayers(EventGraph graph)
    {
        foreach (var node in graph.Nodes) node.Layer = 0;

        for (int sweep = 0; sweep < graph.Nodes.Count; sweep++)
        {
            bool changed = false;

            foreach (var edge in graph.Edges)
            {
                if (edge.IsBackEdge || edge.From == edge.To) continue;

                if (edge.To.Layer < edge.From.Layer + 1)
                {
                    edge.To.Layer = edge.From.Layer + 1;
                    changed = true;
                }
            }

            if (!changed) break;
        }
    }

    private static List<List<GraphNode>> BuildColumns(EventGraph graph)
    {
        int width = 0;
        foreach (var node in graph.Nodes) width = Math.Max(width, node.Layer);

        var columns = new List<List<GraphNode>>(width + 1);
        for (int i = 0; i <= width; i++) columns.Add([]);

        // Seeded in a stable order — id, then declaration — so opening the same chain twice gives
        // the same picture. A layout that reshuffles on reload is one nobody trusts.
        foreach (var node in graph.Nodes.OrderBy(n => n.Id, StringComparer.OrdinalIgnoreCase))
            columns[node.Layer].Add(node);

        for (int layer = 0; layer < columns.Count; layer++)
            for (int i = 0; i < columns[layer].Count; i++)
                columns[layer][i].Order = i;

        return columns;
    }

    /// <summary>
    /// Median heuristic, swept forward and back a fixed number of times.
    ///
    /// Each node moves to the median row of its neighbours in the column it was just compared
    /// against; nodes with no neighbours there stay put, which is what the <c>-1</c> sentinel is
    /// for. Twelve sweeps is well past where vanilla-sized chains stop improving and is still
    /// instant.
    /// </summary>
    private static void OrderColumns(List<List<GraphNode>> columns)
    {
        for (int pass = 0; pass < 12; pass++)
        {
            bool forward = pass % 2 == 0;

            if (forward)
                for (int layer = 1; layer < columns.Count; layer++) Sweep(columns[layer], useIncoming: true);
            else
                for (int layer = columns.Count - 2; layer >= 0; layer--) Sweep(columns[layer], useIncoming: false);
        }

        static void Sweep(List<GraphNode> column, bool useIncoming)
        {
            var keys = new Dictionary<GraphNode, double>(column.Count);

            foreach (var node in column)
            {
                var rows = new List<int>();

                foreach (var edge in useIncoming ? node.Incoming : node.Outgoing)
                {
                    var other = useIncoming ? edge.From : edge.To;
                    if (other != node) rows.Add(other.Order);
                }

                keys[node] = rows.Count == 0 ? -1 : Median(rows);
            }

            // A stable sort that leaves the -1 nodes where they were: ordering by the key alone
            // would sweep every unconnected node to the top of the column on every pass.
            var settled = column.Where(n => keys[n] >= 0).OrderBy(n => keys[n]).ToList();
            int taken = 0;

            for (int i = 0; i < column.Count; i++)
                if (keys[column[i]] >= 0) column[i] = settled[taken++];

            for (int i = 0; i < column.Count; i++) column[i].Order = i;
        }

        static double Median(List<int> values)
        {
            values.Sort();
            int middle = values.Count / 2;
            return values.Count % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2.0;
        }
    }

    private static void AssignPositions(List<List<GraphNode>> columns)
    {
        for (int layer = 0; layer < columns.Count; layer++)
        {
            float x = Margin + layer * (NodeWidth + ColumnGap);

            for (int row = 0; row < columns[layer].Count; row++)
            {
                float y = Margin + row * (NodeHeight + RowGap);
                columns[layer][row].Bounds = new RectangleF(x, y, NodeWidth, NodeHeight);
            }
        }
    }

    /// <summary>
    /// Pulls each node toward the average height of what it connects to, keeping columns in order
    /// and never closer than the row gap.
    ///
    /// This is the pass that turns a staircase of arrows into a straight run. Without it a chain of
    /// five events each firing exactly one successor is drawn as a diagonal, because every node
    /// lands at row 0 of its own column only by accident.
    /// </summary>
    private static void StraightenRows(List<List<GraphNode>> columns)
    {
        for (int pass = 0; pass < 6; pass++)
        {
            bool forward = pass % 2 == 0;

            for (int i = 0; i < columns.Count; i++)
            {
                var column = columns[forward ? i : columns.Count - 1 - i];
                if (column.Count == 0) continue;

                foreach (var node in column)
                {
                    float sum = 0;
                    int count = 0;

                    foreach (var edge in node.Incoming)
                        if (edge.From != node) { sum += Center(edge.From); count++; }

                    foreach (var edge in node.Outgoing)
                        if (edge.To != node) { sum += Center(edge.To); count++; }

                    if (count == 0) continue;

                    float target = sum / count - NodeHeight / 2;
                    node.Bounds = node.Bounds with { Y = target };
                }

                Separate(column);
            }
        }

        static float Center(GraphNode node) => node.Bounds.Y + node.Bounds.Height / 2;

        // Restores the column's own ordering after the pull, which is what keeps the picture from
        // developing crossings the ordering pass had already removed.
        static void Separate(List<GraphNode> column)
        {
            column.Sort((a, b) => a.Bounds.Y.CompareTo(b.Bounds.Y));

            float floor = Margin;
            for (int i = 0; i < column.Count; i++)
            {
                if (column[i].Bounds.Y < floor) column[i].Bounds = column[i].Bounds with { Y = floor };
                floor = column[i].Bounds.Bottom + RowGap;
                column[i].Order = i;
            }
        }
    }

    /// <summary>
    /// Gives every edge its curve.
    ///
    /// Three shapes. A normal edge is a horizontal-tangent cubic, so it leaves the right of one box
    /// and arrives at the left of the next without ever pointing backwards. A self-link is a loop
    /// off the top. A back edge is bowed well above or below the boxes rather than run through
    /// them, since the one thing a reader must be able to tell about a cycle is that it is one.
    /// </summary>
    private static void RouteEdges(EventGraph graph)
    {
        foreach (var edge in graph.Edges)
        {
            var start = edge.From.ExitPoint;
            var end = edge.To.EntryPoint;

            if (edge.From == edge.To)
            {
                float top = edge.From.Bounds.Top;
                float midX = edge.From.Bounds.Left + edge.From.Bounds.Width / 2;

                edge.Path =
                [
                    new PointF(midX + 20, top),
                    new PointF(midX + 55, top - 55),
                    new PointF(midX - 55, top - 55),
                    new PointF(midX - 20, top),
                ];
                continue;
            }

            if (edge.IsBackEdge || end.X < start.X)
            {
                // Bowed under the shorter of the two boxes, so the loop stays near what it links
                // rather than sweeping across the whole canvas.
                float bottom = Math.Max(edge.From.Bounds.Bottom, edge.To.Bounds.Bottom) + 46;
                start = new PointF(edge.From.Bounds.Left + edge.From.Bounds.Width / 2, edge.From.Bounds.Bottom);
                end = new PointF(edge.To.Bounds.Left + edge.To.Bounds.Width / 2, edge.To.Bounds.Bottom);

                edge.Path =
                [
                    start,
                    new PointF(start.X, bottom),
                    new PointF(end.X, bottom),
                    end,
                ];
                continue;
            }

            float reach = Math.Max(40f, (end.X - start.X) * 0.45f);
            edge.Path =
            [
                start,
                new PointF(start.X + reach, start.Y),
                new PointF(end.X - reach, end.Y),
                end,
            ];
        }
    }

    private static RectangleF Measure(EventGraph graph)
    {
        float minX = float.MaxValue, minY = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue;

        foreach (var node in graph.Nodes)
        {
            minX = Math.Min(minX, node.Bounds.Left);
            minY = Math.Min(minY, node.Bounds.Top);
            maxX = Math.Max(maxX, node.Bounds.Right);
            maxY = Math.Max(maxY, node.Bounds.Bottom);
        }

        // Room for the back-edge bows, which are routed below the lowest box.
        return RectangleF.FromLTRB(minX - Margin, minY - Margin, maxX + Margin, maxY + Margin + 60);
    }
}
