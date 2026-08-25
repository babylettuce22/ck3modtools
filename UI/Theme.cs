using System.Drawing;
using System.Windows.Forms;

namespace Ck3ModTools.UI;

/// <summary>
/// One palette, and the handful of places WinForms has to be told about it by hand.
///
/// WinForms has no theming: a control either honours <c>BackColor</c> or paints itself from system
/// colours and ignores you. Everything in this app is a Panel, a Button, a TextBox or a ListView,
/// which take BackColor — so this file is mostly just the colours, plus the two factory methods that
/// keep buttons and headers from looking like Windows 95.
/// </summary>
internal static class Theme
{
    public static readonly Color Background = Color.FromArgb(245, 246, 248);
    public static readonly Color Surface = Color.FromArgb(255, 255, 255);
    public static readonly Color SurfaceHigh = Color.FromArgb(235, 238, 242);
    public static readonly Color Border = Color.FromArgb(205, 212, 222);
    public static readonly Color Text = Color.FromArgb(44, 48, 56);
    public static readonly Color TextDim = Color.FromArgb(115, 122, 132);
    public static readonly Color Accent = Color.FromArgb(30, 110, 210);
    public static readonly Color AccentText = Color.FromArgb(255, 255, 255);
    public static readonly Color Danger = Color.FromArgb(200, 65, 55);
    public static readonly Color Warning = Color.FromArgb(190, 130, 20);

    /// <summary>Canvas colours, kept together because the graph is the one place they all interact.</summary>
    public static readonly Color GraphBackground = Color.FromArgb(250, 250, 252);
    public static readonly Color GraphGrid = Color.FromArgb(233, 236, 241);

    /// <summary>A hidden event: no window, so it is drawn as machinery rather than as a scene.</summary>
    public static readonly Color NodeHidden = Color.FromArgb(238, 240, 245);

    /// <summary>An id fired but not declared in this folder — usually a vanilla event a mod calls.</summary>
    public static readonly Color NodeExternal = Color.FromArgb(252, 248, 236);

    public static readonly Color EdgeImmediate = Color.FromArgb(80, 130, 200);
    public static readonly Color EdgeOption = Color.FromArgb(70, 150, 110);
    public static readonly Color EdgeAfter = Color.FromArgb(160, 110, 190);
    public static readonly Color EdgeOther = Color.FromArgb(150, 155, 165);

    public static readonly Font Ui = new("Segoe UI", 9f);
    public static readonly Font UiBold = new("Segoe UI", 9f, FontStyle.Bold);
    public static readonly Font UiSmall = new("Segoe UI", 7.5f);

    /// <summary>Consolas rather than anything newer: it is on every Windows install, and a family that
    /// is not falls silently back to a proportional face, which is worse than plain.</summary>
    public static readonly Font Mono = new("Consolas", 9.5f);

    public static Button MakeButton(string text, int width, bool primary = false)
    {
        var button = new Button
        {
            Text = text,
            Width = width,
            Height = 26,
            FlatStyle = FlatStyle.Flat,
            Font = Ui,
            BackColor = primary ? Accent : Surface,
            ForeColor = primary ? AccentText : Text,
            UseVisualStyleBackColor = false,
            Margin = new Padding(3),
        };

        button.FlatAppearance.BorderColor = primary ? Accent : Border;
        button.FlatAppearance.MouseOverBackColor = primary ? ControlPaint.Light(Accent, 0.15f) : SurfaceHigh;
        button.FlatAppearance.MouseDownBackColor = primary ? ControlPaint.Dark(Accent, 0.08f) : Border;
        return button;
    }

    public static Label MakeHeader(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Top,
        Height = 24,
        Font = UiBold,
        ForeColor = TextDim,
        BackColor = Background,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(8, 0, 0, 0),
    };

    /// <summary>A one-pixel rule, since WinForms' own separator is a 3D groove from another decade.</summary>
    public static Panel MakeRule() => new() { Dock = DockStyle.Top, Height = 1, BackColor = Border };

    /// <summary>
    /// A docked splitter with its divider already placed.
    ///
    /// The explicit <c>Size</c> is load-bearing and is the reason this is a factory rather than an
    /// object initialiser at each call site. A freshly constructed <see cref="SplitContainer"/> is
    /// 150x100, and assigning a <c>SplitterDistance</c> larger than that throws
    /// <see cref="ArgumentOutOfRangeException"/> -- before the control is ever docked and resized to
    /// somewhere the distance would have been perfectly valid. Sizing it first makes the assignment
    /// legal; docking then takes over and the distance is kept.
    /// </summary>
    public static SplitContainer MakeSplit(Orientation orientation, int distance, int minimum = 120)
    {
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = orientation,
            BackColor = Border,
            Size = new Size(4000, 3000),
            Panel1MinSize = minimum,
            Panel2MinSize = minimum,
        };

        split.SplitterDistance = distance;
        return split;
    }

    public static Color EdgeColor(Events.EventLinkKind kind) => kind switch
    {
        Events.EventLinkKind.Immediate => EdgeImmediate,
        Events.EventLinkKind.Option => EdgeOption,
        Events.EventLinkKind.After => EdgeAfter,
        Events.EventLinkKind.OnTriggerFail => Danger,
        _ => EdgeOther,
    };
}
