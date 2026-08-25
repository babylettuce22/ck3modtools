using System.Drawing;
using System.Windows.Forms;
using Ck3ModTools.Clausewitz;
using Ck3ModTools.Events;
using Ck3ModTools.Game;
using Ck3ModTools.Vocabulary;

namespace Ck3ModTools.UI;

/// <summary>
/// The right-hand pane: what the selected event is, and how to change it.
///
/// Two editors over the same tree, which is the whole design. The fields at the top write single
/// values straight into the <see cref="PdxNode"/>; the text box at the bottom replaces the entire
/// event by re-parsing what you typed. Both end up as the same edit to the same document, so
/// there is no third representation to keep in sync and no way for the two to disagree — changing
/// a field refreshes the text, and applying the text refreshes the fields.
///
/// Nothing is written to disk until <see cref="SaveRequested"/> is handled. Editing an event file
/// in place is not an operation anyone wants to discover happening by itself.
/// </summary>
internal sealed class EventInspector : Panel
{
    private readonly Label _heading = new();
    private readonly Label _location = new();
    private readonly TableLayoutPanel _fields = new();

    private readonly ComboBox _type = new();
    private readonly ComboBox _theme = new();
    private readonly CheckBox _hidden = new();
    private readonly TextBox _title = new();
    private readonly TextBox _desc = new();
    private readonly Label _titleText = new();
    private readonly Label _descText = new();

    private readonly ListView _links = new();
    private readonly TextBox _source = new();
    private readonly Label _status = new();
    private readonly Button _apply;
    private readonly Button _revert;

    private Ck3Event? _event;
    private Localization? _localization;
    private VanillaVocabulary? _vocabulary;

    /// <summary>Guards the field setters while the pane is being repopulated from a new event.</summary>
    private bool _loading;

    public EventInspector()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.Background;
        Padding = new Padding(0);

        var split = Theme.MakeSplit(Orientation.Horizontal, distance: 340);

        BuildFields(split.Panel1);

        // ---- raw source, bottom half
        var sourcePanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };

        _source.Multiline = true;
        _source.Dock = DockStyle.Fill;
        _source.ScrollBars = ScrollBars.Both;
        _source.WordWrap = false;
        _source.Font = Theme.Mono;
        _source.BackColor = Theme.Surface;
        _source.ForeColor = Theme.Text;
        _source.BorderStyle = BorderStyle.None;
        _source.AcceptsTab = true;
        _source.TextChanged += (_, _) => { if (!_loading) MarkSourceEdited(); };

        var sourceBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 34,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = Theme.Background,
            Padding = new Padding(6, 4, 6, 4),
        };

        _apply = Theme.MakeButton("Apply to event", 110, primary: true);
        _apply.Click += (_, _) => ApplySource();
        _apply.Enabled = false;

        _revert = Theme.MakeButton("Revert", 70);
        _revert.Click += (_, _) => Reload();
        _revert.Enabled = false;

        var save = Theme.MakeButton("Save file", 80);
        save.Click += (_, _) => SaveRequested?.Invoke();

        _status.AutoSize = true;
        _status.Font = Theme.Ui;
        _status.ForeColor = Theme.TextDim;
        _status.Margin = new Padding(8, 8, 0, 0);

        sourceBar.Controls.AddRange([_apply, _revert, save, _status]);

        sourcePanel.Controls.Add(_source);
        sourcePanel.Controls.Add(sourceBar);
        sourcePanel.Controls.Add(Theme.MakeRule());
        sourcePanel.Controls.Add(Theme.MakeHeader("  Event source  —  edit freely; Apply re-parses it into the file"));

        split.Panel2.Controls.Add(sourcePanel);

        Controls.Add(split);
    }

    /// <summary>Raised when the tree changed, so the window can mark the file dirty and redraw the graph.</summary>
    public event Action? Edited;

    /// <summary>Raised by the Save button. The window owns the actual write.</summary>
    public event Action? SaveRequested;

    /// <summary>Raised when a link in the list is double-clicked — "show me that event".</summary>
    public event Action<string>? Navigate;

    private void BuildFields(Control host)
    {
        host.BackColor = Theme.Background;

        _heading.Text = "No event selected";
        _heading.Dock = DockStyle.Top;
        _heading.Height = 26;
        _heading.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
        _heading.ForeColor = Theme.Text;
        _heading.Padding = new Padding(8, 2, 0, 0);

        _location.Dock = DockStyle.Top;
        _location.Height = 18;
        _location.Font = Theme.UiSmall;
        _location.ForeColor = Theme.TextDim;
        _location.Padding = new Padding(9, 0, 0, 0);

        _fields.Dock = DockStyle.Top;
        _fields.ColumnCount = 2;
        _fields.AutoSize = true;
        _fields.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _fields.Padding = new Padding(8, 6, 8, 6);
        _fields.BackColor = Theme.Background;
        _fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 74));
        _fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // A drop-down that also takes free text: the harvested list is what vanilla uses, not a
        // closed set, and a mod may legitimately declare its own theme or event type.
        Prepare(_type);
        Prepare(_theme);

        _type.SelectedIndexChanged += (_, _) => FieldChanged(() => { if (_event is not null) _event.Type = Trimmed(_type.Text); });
        _type.Leave += (_, _) => FieldChanged(() => { if (_event is not null) _event.Type = Trimmed(_type.Text); });
        _theme.SelectedIndexChanged += (_, _) => FieldChanged(() => { if (_event is not null) _event.Theme = Trimmed(_theme.Text); });
        _theme.Leave += (_, _) => FieldChanged(() => { if (_event is not null) _event.Theme = Trimmed(_theme.Text); });

        _hidden.Text = "hidden (fires with no window)";
        _hidden.Font = Theme.Ui;
        _hidden.ForeColor = Theme.Text;
        _hidden.AutoSize = true;
        _hidden.Margin = new Padding(0, 4, 0, 4);
        _hidden.CheckedChanged += (_, _) => FieldChanged(() => { if (_event is not null) _event.Hidden = _hidden.Checked; });

        PrepareReadOnly(_title);
        PrepareReadOnly(_desc);
        PrepareLocLabel(_titleText);
        PrepareLocLabel(_descText);

        AddRow("Type", _type);
        AddRow("Theme", _theme);
        AddRow("", _hidden);
        AddRow("Title", _title);
        AddRow("", _titleText);
        AddRow("Desc", _desc);
        AddRow("", _descText);

        // ---- links
        _links.Dock = DockStyle.Fill;
        _links.View = View.Details;
        _links.FullRowSelect = true;
        _links.HideSelection = false;
        _links.BorderStyle = BorderStyle.None;
        _links.BackColor = Theme.Surface;
        _links.ForeColor = Theme.Text;
        _links.Font = Theme.Ui;
        _links.Columns.Add("Fires", 150);
        _links.Columns.Add("From", 190);
        _links.Columns.Add("When", 120);
        _links.DoubleClick += (_, _) =>
        {
            if (_links.SelectedItems.Count > 0 && _links.SelectedItems[0].Tag is string id)
                Navigate?.Invoke(id);
        };

        var linkHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background, Padding = new Padding(8, 0, 8, 8) };
        linkHost.Controls.Add(_links);

        host.Controls.Add(linkHost);
        host.Controls.Add(Theme.MakeHeader("  Events this one fires  —  double-click to follow"));
        host.Controls.Add(_fields);
        host.Controls.Add(_location);
        host.Controls.Add(_heading);
    }

    private static void Prepare(ComboBox box)
    {
        box.DropDownStyle = ComboBoxStyle.DropDown;
        box.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
        box.AutoCompleteSource = AutoCompleteSource.ListItems;
        box.Font = Theme.Ui;
        box.FlatStyle = FlatStyle.Flat;
        box.BackColor = Theme.Surface;
        box.Dock = DockStyle.Fill;
        box.Margin = new Padding(0, 2, 0, 2);
    }

    private static void PrepareReadOnly(TextBox box)
    {
        box.Font = Theme.Mono;
        box.BackColor = Theme.SurfaceHigh;
        box.ForeColor = Theme.Text;
        box.BorderStyle = BorderStyle.FixedSingle;
        box.ReadOnly = true;
        box.Dock = DockStyle.Fill;
        box.Margin = new Padding(0, 2, 0, 0);
    }

    private static void PrepareLocLabel(Label label)
    {
        label.Font = Theme.UiSmall;
        label.ForeColor = Theme.TextDim;
        label.AutoEllipsis = true;
        label.Dock = DockStyle.Fill;
        label.Height = 15;
        label.Margin = new Padding(2, 0, 0, 4);
    }

    private void AddRow(string caption, Control control)
    {
        var label = new Label
        {
            Text = caption,
            Font = Theme.Ui,
            ForeColor = Theme.TextDim,
            TextAlign = ContentAlignment.MiddleLeft,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 5, 4, 0),
        };

        int row = _fields.RowCount++;
        _fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _fields.Controls.Add(label, 0, row);
        _fields.Controls.Add(control, 1, row);
    }

    // ---------------------------------------------------------------- population

    public void SetContext(Localization? localization, VanillaVocabulary? vocabulary)
    {
        _localization = localization;
        _vocabulary = vocabulary;

        Fill(_type, vocabulary?.Terms(VanillaVocabulary.EventTypes));
        Fill(_theme, vocabulary?.Terms(VanillaVocabulary.EventThemes));
    }

    private static void Fill(ComboBox box, IReadOnlyCollection<string>? terms)
    {
        string saved = box.Text;
        box.Items.Clear();

        if (terms is not null)
            foreach (string term in terms.OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
                box.Items.Add(term);

        box.Text = saved;
    }

    public void Show(Ck3Event? @event)
    {
        _event = @event;
        Reload();
    }

    /// <summary>Repopulates every control from the tree — the one path back from model to view.</summary>
    public void Reload()
    {
        _loading = true;
        try
        {
            if (_event is null)
            {
                _heading.Text = "No event selected";
                _location.Text = "";
                _type.Text = _theme.Text = _title.Text = _desc.Text = "";
                _titleText.Text = _descText.Text = "";
                _hidden.Checked = false;
                _links.Items.Clear();
                _source.Text = "";
                _status.Text = "";
                _apply.Enabled = _revert.Enabled = false;
                return;
            }

            _heading.Text = _event.Id;
            _location.Text = $"{Path.GetFileName(_event.FilePath)}  ·  line {_event.Line}" +
                             (_event.Namespace.Length > 0 ? $"  ·  namespace {_event.Namespace}" : "") +
                             (_event.Editable ? "" : "  ·  READ-ONLY (parser round-trip failed)");

            _type.Text = _event.Type ?? "";
            _theme.Text = _event.Theme ?? "";
            _hidden.Checked = _event.Hidden;

            SetLoc(_title, _titleText, _event.TitleKey);
            SetLoc(_desc, _descText, _event.DescKey);

            FillLinks();

            _source.Text = _event.Node.ToBodySource().Replace("\n", "\r\n");
            _status.Text = _event.Editable ? "" : "This file is read-only.";
            _apply.Enabled = false;
            _revert.Enabled = false;
        }
        finally
        {
            _loading = false;
        }
    }

    private void SetLoc(TextBox keyBox, Label textLabel, string? key)
    {
        keyBox.Text = key ?? "";

        if (string.IsNullOrEmpty(key))
        {
            textLabel.Text = "";
            textLabel.ForeColor = Theme.TextDim;
            return;
        }

        string? text = _localization?.Get(key);

        if (text is null)
        {
            // The single most common thing wrong with a half-written event: the key is referenced
            // but never defined, and in game the title bar shows the raw key.
            textLabel.Text = "no localisation found for this key";
            textLabel.ForeColor = Theme.Danger;
            return;
        }

        textLabel.Text = Localization.Preview(text);
        textLabel.ForeColor = Theme.TextDim;
    }

    private void FillLinks()
    {
        _links.BeginUpdate();
        _links.Items.Clear();

        if (_event is not null)
        {
            foreach (var link in _event.Links)
            {
                string target = link.TargetId.Length > 0 ? link.TargetId : $"on_action: {link.OnAction}";
                var item = new ListViewItem(target) { Tag = link.TargetId };

                item.SubItems.Add(link.Origin);
                item.SubItems.Add(link.Delay ?? (link.Conditional ? "if condition holds" : "immediately"));
                item.ForeColor = Theme.EdgeColor(link.Kind);

                _links.Items.Add(item);
            }

            if (_links.Items.Count == 0)
                _links.Items.Add(new ListViewItem("(fires nothing)") { ForeColor = Theme.TextDim });
        }

        _links.EndUpdate();
    }

    // ---------------------------------------------------------------- editing

    private static string? Trimmed(string text) => text.Trim() is { Length: > 0 } value ? value : null;

    /// <summary>
    /// Runs a field setter and puts the pane back in sync afterwards.
    ///
    /// The refresh is what keeps the two editors honest: change the theme in the drop-down and the
    /// source box below immediately shows the line that was rewritten, so there is never a moment
    /// where the text on screen is not what the file would be saved as.
    /// </summary>
    private void FieldChanged(Action edit)
    {
        if (_loading || _event is null) return;
        if (!Guarded()) return;

        edit();
        Reload();
        Edited?.Invoke();
    }

    private bool Guarded()
    {
        if (_event?.Editable != false) return true;

        _status.Text = "Read-only: this file did not survive the parser round-trip.";
        _status.ForeColor = Theme.Danger;
        Reload();
        return false;
    }

    private void MarkSourceEdited()
    {
        _apply.Enabled = _event?.Editable == true;
        _revert.Enabled = true;
        _status.Text = "Edited — not applied yet.";
        _status.ForeColor = Theme.Warning;
    }

    /// <summary>
    /// Re-parses the text box and swaps the result into the document in place of the old event.
    ///
    /// Parse first, splice second: a syntax error leaves the document exactly as it was and reports
    /// the line, rather than half-applying and leaving the file in a state neither the user nor the
    /// tool can describe. The old node's leading trivia is carried over so the blank lines and
    /// comments above the event survive an edit that never touched them.
    /// </summary>
    private void ApplySource()
    {
        if (_event is null || !Guarded()) return;

        string text = _source.Text.Replace("\r\n", "\n");

        PdxDocument parsed;
        try
        {
            parsed = PdxParser.Parse(text, "edited event");
        }
        catch (FormatException ex)
        {
            _status.Text = ex.Message;
            _status.ForeColor = Theme.Danger;
            return;
        }

        if (parsed.Roots.Count != 1 || !parsed.Roots[0].HasBlock)
        {
            _status.Text = "Expected exactly one `id = { ... }` block.";
            _status.ForeColor = Theme.Danger;
            return;
        }

        // Text after the closing brace has nowhere to go: this box holds one event, and the file
        // around it is not the user's to edit from here. Whitespace is fine and is discarded.
        if (parsed.Epilogue.Trim().Length > 0)
        {
            _status.Text = "There is text after the closing brace. This box holds one event only.";
            _status.ForeColor = Theme.Danger;
            return;
        }

        var replacement = parsed.Roots[0];

        // Renaming an event here would break every trigger_event pointing at it and there is no
        // rename-with-references yet, so the id is fixed and the change is reported rather than
        // silently dropped.
        if (!string.Equals(replacement.KeyText, _event.Id, StringComparison.OrdinalIgnoreCase))
        {
            _status.Text = $"The id must stay {_event.Id} — renaming would orphan every link to it.";
            _status.ForeColor = Theme.Danger;
            return;
        }

        if (!_event.Document.ReplaceRoot(_event.Node, replacement))
        {
            _status.Text = "Could not find this event in its file any more — reload the folder.";
            _status.ForeColor = Theme.Danger;
            return;
        }

        _event.Node = replacement;

        Reload();
        _status.Text = "Applied. Save the file to write it to disk.";
        _status.ForeColor = Theme.EdgeOption;
        Edited?.Invoke();
    }
}
