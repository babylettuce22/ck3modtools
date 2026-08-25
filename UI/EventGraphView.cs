using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Ck3ModTools.Events;

namespace Ck3ModTools.UI;

/// <summary>
/// The canvas: an <see cref="EventGraph"/> drawn as boxes and arrows, with pan, zoom and selection.
///
/// Custom-painted rather than assembled out of controls. A vanilla chain runs to a few hundred
/// nodes, and a few hundred <see cref="Panel"/>s with paint handlers is a window that stutters when
/// you drag it; one <see cref="OnPaint"/> over a transform is a window that does not. It also means
/// zoom is a matrix rather than a font-size argument, so text and arrows scale together.
///
/// The one thing worth knowing before reading it: everything below is in <b>world</b> coordinates —
/// the space the layout assigned — and <see cref="_view"/> is the only thing that knows about
/// pixels. Hit testing inverts the transform rather than duplicating the arithmetic, which is what
/// keeps clicking accurate at every zoom level.
/// </summary>
internal sealed class EventGraphView : Control
{
    private EventGraph? _graph;
    private readonly Matrix _view = new();

    private float _zoom = 1f;
    private PointF _pan;

    private GraphNode? _selected;
    private GraphNode? _hovered;
    private GraphEdge? _hoveredEdge;

    private bool _dragging;
    private Point _dragFrom;
    private PointF _panFrom;

    public EventGraphView()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable,
            true);

        BackColor = Theme.GraphBackground;
        TabStop = true;
    }

    /// <summary>Raised when the user picks a node, so the list and the inspector can follow along.</summary>
    public event Action<GraphNode>? NodeSelected;

    /// <summary>Raised on double-click, which means "take me to this event" rather than "show me it".</summary>
    public event Action<GraphNode>? NodeActivated;

    public GraphNode? Selected => _selected;

    public void Show(EventGraph? graph, string? focusId = null)
    {
        _graph = graph;
        _selected = focusId is null ? null : graph?.Find(focusId);
        _hovered = null;
        _hoveredEdge = null;

        if (_selected is not null) CenterOn(_selected);
        else ZoomToFit();

        Invalidate();
    }

    /// <summary>Selects a node without re-laying-out, for when the list selection changes.</summary>
    public void Select(string id)
    {
        var node = _graph?.Find(id);
        if (node is null) return;

        _selected = node;
        CenterOn(node);
        Invalidate();
    }

    // ---------------------------------------------------------------- view

    public void ZoomToFit()
    {
        var extent = _graph?.Extent ?? RectangleF.Empty;
        if (extent.Width <= 0 || extent.Height <= 0 || ClientSize.Width <= 0)
        {
            _zoom = 1f;
            _pan = PointF.Empty;
            return;
        }

        // Capped at 1: a two-node chain blown up to fill a 1080p window looks broken, and there is
        // nothing more to see at 400% than at 100%.
        _zoom = Math.Min(1f, Math.Min(ClientSize.Width / extent.Width, ClientSize.Height / extent.Height));
        _zoom = Math.Max(0.05f, _zoom);

        _pan = new PointF(
            ClientSize.Width / 2f - (extent.Left + extent.Width / 2) * _zoom,
            ClientSize.Height / 2f - (extent.Top + extent.Height / 2) * _zoom);
    }

    private void CenterOn(GraphNode node)
    {
        if (_zoom <= 0) _zoom = 1f;

        _pan = new PointF(
            ClientSize.Width / 2f - (node.Bounds.Left + node.Bounds.Width / 2) * _zoom,
            ClientSize.Height / 2f - (node.Bounds.Top + node.Bounds.Height / 2) * _zoom);
    }

    private void SyncTransform()
    {
        _view.Reset();
        _view.Translate(_pan.X, _pan.Y);
        _view.Scale(_zoom, _zoom);
    }

    private PointF ToWorld(Point screen)
    {
        // The inverse of the paint transform, so a click lands where the user sees the pixel rather
        // than where an independently written formula thinks it should.
        using var inverse = _view.Clone();
        inverse.Invert();

        var points = new[] { new PointF(screen.X, screen.Y) };
        inverse.TransformPoints(points);
        return points[0];
    }

    // ---------------------------------------------------------------- input

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_graph is null) return;

        var anchor = ToWorld(e.Location);

        float factor = e.Delta > 0 ? 1.12f : 1 / 1.12f;
        float wanted = Math.Clamp(_zoom * factor, 0.08f, 4f);
        if (Math.Abs(wanted - _zoom) < 0.0001f) return;

        _zoom = wanted;

        // Keep the point under the cursor under the cursor. Zooming about the window's centre
        // instead means the thing you were looking at slides away as you zoom in on it.
        _pan = new PointF(e.X - anchor.X * _zoom, e.Y - anchor.Y * _zoom);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (_graph is null) return;

        if (e.Button == MouseButtons.Left)
        {
            var hit = NodeAt(ToWorld(e.Location));

            if (hit is not null)
            {
                _selected = hit;
                Invalidate();
                NodeSelected?.Invoke(hit);
                return;
            }
        }

        // Anywhere else, either button: drag the canvas. Middle-drag is the CAD convention and
        // left-drag on empty space is what everyone tries first, so both work.
        _dragging = true;
        _dragFrom = e.Location;
        _panFrom = _pan;
        Cursor = Cursors.SizeAll;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_dragging)
        {
            _pan = new PointF(_panFrom.X + (e.X - _dragFrom.X), _panFrom.Y + (e.Y - _dragFrom.Y));
            Invalidate();
            return;
        }

        if (_graph is null) return;

        var world = ToWorld(e.Location);
        var node = NodeAt(world);
        var edge = node is null ? EdgeAt(world) : null;

        if (node == _hovered && edge == _hoveredEdge) return;

        _hovered = node;
        _hoveredEdge = edge;
        Cursor = node is not null ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (_dragging)
        {
            _dragging = false;
            Cursor = Cursors.Default;
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (_graph is null) return;

        var hit = NodeAt(ToWorld(e.Location));
        if (hit is not null) NodeActivated?.Invoke(hit);
    }

    protected override bool IsInputKey(Keys key) =>
        key is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(key);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        switch (e.KeyCode)
        {
            case Keys.F: ZoomToFit(); Invalidate(); break;
            case Keys.Home when _selected is not null: CenterOn(_selected); Invalidate(); break;
            case Keys.Oemplus or Keys.Add: _zoom = Math.Min(4f, _zoom * 1.2f); Invalidate(); break;
            case Keys.OemMinus or Keys.Subtract: _zoom = Math.Max(0.08f, _zoom / 1.2f); Invalidate(); break;

            // Arrow keys walk the chain, which is how you read one without touching the mouse.
            case Keys.Right: Step(forward: true); break;
            case Keys.Left: Step(forward: false); break;
        }
    }

    private void Step(bool forward)
    {
        if (_selected is null) return;

        var edges = forward ? _selected.Outgoing : _selected.Incoming;
        if (edges.Count == 0) return;

        var next = forward ? edges[0].To : edges[0].From;
        _selected = next;
        CenterOn(next);
        Invalidate();
        NodeSelected?.Invoke(next);
    }

    private GraphNode? NodeAt(PointF world)
    {
        if (_graph is null) return null;

        // Reverse order so the topmost box wins, matching what is drawn.
        for (int i = _graph.Nodes.Count - 1; i >= 0; i--)
            if (_graph.Nodes[i].Bounds.Contains(world)) return _graph.Nodes[i];

        return null;
    }

    /// <summary>
    /// The edge under the cursor, found by sampling each curve rather than solving it.
    ///
    /// Sixteen samples per edge is plenty at any zoom a person reads at, and it works for the
    /// bezier and the routed back-edge loop alike without either needing its own maths.
    /// </summary>
    private GraphEdge? EdgeAt(PointF world)
    {
        if (_graph is null) return null;

        float tolerance = 6f / Math.Max(_zoom, 0.1f);

        foreach (var edge in _graph.Edges)
        {
            if (edge.Path.Length < 4) continue;

            for (int i = 0; i <= 16; i++)
            {
                var point = Bezier(edge.Path, i / 16f);
                float dx = point.X - world.X, dy = point.Y - world.Y;
                if (dx * dx + dy * dy <= tolerance * tolerance) return edge;
            }
        }

        return null;
    }

    private static PointF Bezier(PointF[] p, float t)
    {
        float u = 1 - t;
        float a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t;

        return new PointF(
            a * p[0].X + b * p[1].X + c * p[2].X + d * p[3].X,
            a * p[0].Y + b * p[1].Y + c * p[2].Y + d * p[3].Y);
    }

    // ---------------------------------------------------------------- paint

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.GraphBackground);

        if (_graph is null || _graph.Nodes.Count == 0)
        {
            DrawEmptyState(g);
            return;
        }

        SyncTransform();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        DrawGrid(g);

        var savedTransform = g.Transform;
        g.Transform = _view;

        // Edges first so boxes sit on top of them; the highlighted ones again afterwards so the
        // selection's arrows are never buried under an unrelated node.
        foreach (var edge in _graph.Edges) DrawEdge(g, edge, highlighted: false);

        if (_selected is not null)
        {
            foreach (var edge in _selected.Outgoing) DrawEdge(g, edge, highlighted: true);
            foreach (var edge in _selected.Incoming) DrawEdge(g, edge, highlighted: true);
        }

        if (_hoveredEdge is not null) DrawEdge(g, _hoveredEdge, highlighted: true);

        foreach (var node in _graph.Nodes) DrawNode(g, node);

        g.Transform = savedTransform;

        if (_hoveredEdge is not null) DrawEdgeTooltip(g, _hoveredEdge);
    }

    private void DrawEmptyState(Graphics g)
    {
        const string message = "Open a mod or game folder, then pick an event to see its chain.";
        var size = g.MeasureString(message, Theme.Ui);

        using var brush = new SolidBrush(Theme.TextDim);
        g.DrawString(message, Theme.Ui, brush,
            (ClientSize.Width - size.Width) / 2, (ClientSize.Height - size.Height) / 2);
    }

    /// <summary>
    /// A faint grid, drawn in screen space at a spacing that grows with zoom.
    ///
    /// It exists to make panning legible — without something fixed to the world, dragging an
    /// otherwise empty area feels like nothing is happening. The spacing steps by powers of two so
    /// the lines never crowd into a solid wash at low zoom.
    /// </summary>
    private void DrawGrid(Graphics g)
    {
        float spacing = 60f * _zoom;
        while (spacing < 26f) spacing *= 2;
        while (spacing > 160f) spacing /= 2;

        using var pen = new Pen(Theme.GraphGrid, 1f);

        float startX = _pan.X % spacing;
        for (float x = startX; x < ClientSize.Width; x += spacing)
            g.DrawLine(pen, x, 0, x, ClientSize.Height);

        float startY = _pan.Y % spacing;
        for (float y = startY; y < ClientSize.Height; y += spacing)
            g.DrawLine(pen, 0, y, ClientSize.Width, y);
    }

    private void DrawEdge(Graphics g, GraphEdge edge, bool highlighted)
    {
        if (edge.Path.Length < 4) return;

        var color = Theme.EdgeColor(edge.Link.Kind);
        float width = highlighted ? 2.6f : 1.5f;

        using var pen = new Pen(highlighted ? color : Color.FromArgb(150, color), width)
        {
            EndCap = LineCap.Custom,
            CustomEndCap = new AdjustableArrowCap(3.4f, 3.8f, isFilled: true),
        };

        // Dashed means "may not run" — under an if, a random_list, a while. The reader needs to be
        // able to tell a guaranteed step from a possible one at a glance.
        if (edge.Link.Conditional) pen.DashStyle = DashStyle.Dash;

        g.DrawBezier(pen, edge.Path[0], edge.Path[1], edge.Path[2], edge.Path[3]);

        if (highlighted && edge.Link.Delay is { } delay) DrawEdgeLabel(g, edge, delay);
    }

    private void DrawEdgeLabel(Graphics g, GraphEdge edge, string text)
    {
        var at = Bezier(edge.Path, 0.5f);
        var size = g.MeasureString(text, Theme.UiSmall);
        var box = new RectangleF(at.X - size.Width / 2 - 3, at.Y - size.Height / 2 - 1,
            size.Width + 6, size.Height + 2);

        using var back = new SolidBrush(Color.FromArgb(235, 255, 255, 255));
        using var border = new Pen(Theme.Border);
        using var ink = new SolidBrush(Theme.TextDim);

        g.FillRectangle(back, box);
        g.DrawRectangle(border, box.X, box.Y, box.Width, box.Height);
        g.DrawString(text, Theme.UiSmall, ink, box.X + 3, box.Y + 1);
    }

    private void DrawNode(Graphics g, GraphNode node)
    {
        var bounds = node.Bounds;
        bool isSelected = node == _selected;
        bool isHovered = node == _hovered;

        Color fill = node.IsExternal ? Theme.NodeExternal
            : node.Event?.Hidden == true ? Theme.NodeHidden
            : Theme.Surface;

        using var back = new SolidBrush(isHovered ? ControlPaint.Light(fill, 0.02f) : fill);
        using var edge = new Pen(isSelected ? Theme.Accent : Theme.Border, isSelected ? 2.2f : 1f);

        using var shape = RoundedRect(bounds, 6f);

        if (isSelected)
        {
            // A soft halo instead of a drop shadow: the boxes are close together and a shadow would
            // read as a second, offset box.
            using var halo = new Pen(Color.FromArgb(40, Theme.Accent), 6f);
            g.DrawPath(halo, shape);
        }

        g.FillPath(back, shape);
        g.DrawPath(edge, shape);

        // A hollow box is an id this folder does not declare, so it gets a dashed outline as well
        // as its own fill — colour alone is not enough to carry that meaning.
        if (node.IsExternal)
        {
            using var dashed = new Pen(Theme.Warning, 1.2f) { DashStyle = DashStyle.Dash };
            g.DrawPath(dashed, shape);
        }

        using var title = new SolidBrush(Theme.Text);
        using var subtitle = new SolidBrush(Theme.TextDim);
        using var format = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };

        var titleBox = new RectangleF(bounds.X + 9, bounds.Y + 7, bounds.Width - 18, 16);
        var subtitleBox = new RectangleF(bounds.X + 9, bounds.Y + 25, bounds.Width - 18, 15);

        g.DrawString(node.Id, Theme.UiBold, title, titleBox, format);
        g.DrawString(node.Subtitle, Theme.UiSmall, subtitle, subtitleBox, format);

        DrawBadges(g, node, bounds);
    }

    /// <summary>
    /// The little marks along the bottom of a box: how many options, whether it is hidden, whether
    /// it has a trigger.
    ///
    /// These are the three things you want to know about an event without opening it — an event
    /// with no options is a dead end, one with a trigger may never fire, one that is hidden is
    /// plumbing — and all three fit in the space a title does not use.
    /// </summary>
    private static void DrawBadges(Graphics g, GraphNode node, RectangleF bounds)
    {
        if (node.Event is null) return;

        float x = bounds.X + 9;
        float y = bounds.Bottom - 15;

        if (node.Event.Hidden) x = Badge(g, "hidden", x, y, Theme.TextDim);
        if (node.Event.HasTrigger) x = Badge(g, "trigger", x, y, Theme.Warning);

        int options = node.Event.Options.Count;
        if (options > 0) Badge(g, options == 1 ? "1 option" : $"{options} options", x, y, Theme.EdgeOption);
    }

    private static float Badge(Graphics g, string text, float x, float y, Color color)
    {
        var size = g.MeasureString(text, Theme.UiSmall);
        var box = new RectangleF(x, y, size.Width + 8, 13);

        using var back = new SolidBrush(Color.FromArgb(28, color));
        using var ink = new SolidBrush(color);
        using var shape = RoundedRect(box, 3f);

        g.FillPath(back, shape);
        g.DrawString(text, Theme.UiSmall, ink, box.X + 4, box.Y);

        return box.Right + 5;
    }

    private void DrawEdgeTooltip(Graphics g, GraphEdge edge)
    {
        string text = $"{edge.From.Id} → {edge.To.Id}   ({edge.Link.Describe()})";
        var size = g.MeasureString(text, Theme.Ui);

        var box = new RectangleF(10, ClientSize.Height - size.Height - 16, size.Width + 16, size.Height + 8);

        using var back = new SolidBrush(Color.FromArgb(242, 255, 255, 255));
        using var border = new Pen(Theme.Border);
        using var ink = new SolidBrush(Theme.Text);
        using var shape = RoundedRect(box, 4f);

        g.FillPath(back, shape);
        g.DrawPath(border, shape);
        g.DrawString(text, Theme.Ui, ink, box.X + 8, box.Y + 4);
    }

    private static GraphicsPath RoundedRect(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;

        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();

        return path;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _view.Dispose();
        base.Dispose(disposing);
    }
}
