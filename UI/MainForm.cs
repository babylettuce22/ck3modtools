using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Ck3ModTools.Events;
using Ck3ModTools.Game;
using Ck3ModTools.Vocabulary;

namespace Ck3ModTools.UI;

/// <summary>
/// The window.
///
/// Three views over one loaded folder — the event list, the chain graph and the vocabulary — held
/// together by a single rule: <b>the parse tree is the truth.</b> The list, the graph and both
/// halves of the inspector all read from it, and every edit writes back into it, so there is no
/// second copy of an event to fall out of step and nothing needs a "refresh" the user has to
/// remember to press.
///
/// Loading and harvesting run off the UI thread because vanilla is a few thousand files; everything
/// else is fast enough to do inline, and code that hops threads for no reason is code that
/// eventually races.
/// </summary>
internal sealed class MainForm : Form
{
    // ---- state
    private GameRoot? _root;
    private GameRoot? _baseGame;
    private EventDatabase? _database;
    private Localization? _localization;
    private VanillaVocabulary? _vocabulary;

    /// <summary>Files with applied-but-unwritten edits. The only thing standing between the tree and disk.</summary>
    private readonly HashSet<string> _dirty = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The rows currently in the list, in display order — the virtual ListView's backing store.</summary>
    private List<Ck3Event> _shown = [];

    // ---- controls
    private readonly ListView _list = new();
    private readonly TextBox _search = new();
    private readonly ComboBox _namespaceFilter = new();
    private readonly ComboBox _graphScope = new();
    private readonly NumericUpDown _hops = new();
    private readonly EventGraphView _graph = new();
    private readonly EventInspector _inspector = new();
    private readonly VocabularyView _vocabularyView = new();
    private readonly ListView _issues = new();
    private readonly TabControl _tabs = new();
    private readonly Label _status = new();
    private readonly Label _rootLabel = new();
    private readonly ProgressBar _progress = new();

    public MainForm()
    {
        Text = "CK3 Mod Tools";
        MinimumSize = new Size(1100, 640);
        Size = new Size(1560, 900);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Background;
        Font = Theme.Ui;

        Controls.Add(BuildTabs());
        Controls.Add(BuildStatusBar());
        Controls.Add(BuildToolbar());

        SetBusy(false);
        UpdateTitle();
    }

    // ================================================================ chrome

    private Control BuildToolbar()
    {
        var bar = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = Theme.Background, Padding = new Padding(8, 6, 8, 6) };

        var open = Theme.MakeButton("Open folder…", 110, primary: true);
        open.Click += (_, _) => PromptOpen(asBaseGame: false);

        var openBase = Theme.MakeButton("Set base game…", 115);
        openBase.Click += (_, _) => PromptOpen(asBaseGame: true);

        var reload = Theme.MakeButton("Reload", 66);
        reload.Click += (_, _) => { if (_root is not null) LoadRoot(_root); };

        var harvest = Theme.MakeButton("Harvest vocabulary", 140);
        harvest.Click += (_, _) => HarvestVocabulary();

        var saveAll = Theme.MakeButton("Save all", 70);
        saveAll.Click += (_, _) => SaveAll();

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Background,
        };

        _rootLabel.Text = "No folder open";
        _rootLabel.Font = Theme.Ui;
        _rootLabel.ForeColor = Theme.TextDim;
        _rootLabel.AutoSize = true;
        _rootLabel.Margin = new Padding(14, 9, 0, 0);

        flow.Controls.AddRange([open, openBase, reload, harvest, saveAll, _rootLabel]);
        bar.Controls.Add(flow);
        bar.Controls.Add(Theme.MakeRule());

        return bar;
    }

    private Control BuildStatusBar()
    {
        var bar = new Panel { Dock = DockStyle.Bottom, Height = 24, BackColor = Theme.SurfaceHigh };

        _status.Dock = DockStyle.Fill;
        _status.Font = Theme.UiSmall;
        _status.ForeColor = Theme.TextDim;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.Padding = new Padding(8, 0, 0, 0);

        _progress.Dock = DockStyle.Right;
        _progress.Width = 190;
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Visible = false;

        bar.Controls.Add(_status);
        bar.Controls.Add(_progress);

        return bar;
    }

    private Control BuildTabs()
    {
        _tabs.Dock = DockStyle.Fill;
        _tabs.Font = Theme.Ui;

        var eventsPage = new TabPage("Events") { BackColor = Theme.Background };
        eventsPage.Controls.Add(BuildEventsPage());

        var vocabularyPage = new TabPage("Vocabulary") { BackColor = Theme.Background };
        vocabularyPage.Controls.Add(_vocabularyView);

        var issuesPage = new TabPage("Issues") { BackColor = Theme.Background };
        issuesPage.Controls.Add(BuildIssuesPage());

        _tabs.TabPages.AddRange([eventsPage, vocabularyPage, issuesPage]);
        return _tabs;
    }

    /// <summary>
    /// List on the left, graph in the middle, inspector on the right.
    ///
    /// Nested splitters rather than a fixed grid, because which of the three you want big depends
    /// entirely on what you are doing: reading a chain wants the graph, writing one wants the
    /// inspector, and finding one wants the list.
    /// </summary>
    private Control BuildEventsPage()
    {
        var outer = Theme.MakeSplit(Orientation.Vertical, distance: 330, minimum: 220);

        outer.Panel1.Controls.Add(BuildList());

        var inner = Theme.MakeSplit(Orientation.Vertical, distance: 640, minimum: 280);

        inner.Panel1.Controls.Add(BuildGraphPane());
        inner.Panel2.Controls.Add(_inspector);

        _inspector.Edited += OnEventEdited;
        _inspector.SaveRequested += SaveCurrentFile;
        _inspector.Navigate += SelectById;

        outer.Panel2.Controls.Add(inner);
        return outer;
    }

    private Control BuildList()
    {
        var host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };

        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.HideSelection = false;
        _list.BorderStyle = BorderStyle.None;
        _list.BackColor = Theme.Surface;
        _list.ForeColor = Theme.Text;
        _list.Font = Theme.Ui;

        // Virtual, because a vanilla load is around ten thousand events and a populated ListView of
        // that size takes seconds to build and a visible moment to filter.
        _list.VirtualMode = true;
        _list.RetrieveVirtualItem += (_, e) => e.Item = MakeRow(e.ItemIndex);
        _list.SelectedIndexChanged += (_, _) => OnListSelectionChanged();

        _list.Columns.Add("Event", 148);
        _list.Columns.Add("Title", 190);
        _list.Columns.Add("Fires", 44, HorizontalAlignment.Right);
        _list.Columns.Add("File", 210);

        _search.Dock = DockStyle.Top;
        _search.Font = Theme.Ui;
        _search.BorderStyle = BorderStyle.FixedSingle;
        _search.PlaceholderText = "Search id, title text or file…";
        _search.TextChanged += (_, _) => RefreshList();

        _namespaceFilter.Dock = DockStyle.Top;
        _namespaceFilter.DropDownStyle = ComboBoxStyle.DropDownList;
        _namespaceFilter.Font = Theme.Ui;
        _namespaceFilter.FlatStyle = FlatStyle.Flat;
        _namespaceFilter.SelectedIndexChanged += (_, _) => RefreshList();

        host.Controls.Add(_list);
        host.Controls.Add(_search);
        host.Controls.Add(_namespaceFilter);
        host.Controls.Add(Theme.MakeHeader("  Events"));

        return host;
    }

    private Control BuildGraphPane()
    {
        var host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };

        _graph.Dock = DockStyle.Fill;
        _graph.NodeSelected += node => SelectById(node.Id, fromGraph: true);
        _graph.NodeActivated += node =>
        {
            if (node.Event is not null) _tabs.SelectedIndex = 0;
            SelectById(node.Id);
        };

        var controls = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 32,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Background,
            Padding = new Padding(6, 3, 0, 0),
        };

        _graphScope.DropDownStyle = ComboBoxStyle.DropDownList;
        _graphScope.Font = Theme.Ui;
        _graphScope.FlatStyle = FlatStyle.Flat;
        _graphScope.Width = 168;
        _graphScope.Items.AddRange(["Chain around selection", "Whole file", "Whole namespace"]);
        _graphScope.SelectedIndex = 0;
        _graphScope.SelectedIndexChanged += (_, _) => { _hops.Enabled = _graphScope.SelectedIndex == 0; RebuildGraph(); };

        _hops.Minimum = 1;
        _hops.Maximum = 6;
        _hops.Value = 2;
        _hops.Width = 44;
        _hops.Font = Theme.Ui;
        _hops.Margin = new Padding(6, 3, 0, 0);
        _hops.ValueChanged += (_, _) => RebuildGraph();

        var hopsLabel = new Label
        {
            Text = "hops",
            AutoSize = true,
            Font = Theme.Ui,
            ForeColor = Theme.TextDim,
            Margin = new Padding(3, 7, 8, 0),
        };

        var fit = Theme.MakeButton("Fit", 46);
        fit.Margin = new Padding(6, 1, 0, 0);
        fit.Click += (_, _) => { _graph.ZoomToFit(); _graph.Invalidate(); };

        var legend = new Label
        {
            AutoSize = true,
            Font = Theme.UiSmall,
            ForeColor = Theme.TextDim,
            Margin = new Padding(14, 8, 0, 0),
            Text = "immediate · option · after     dashed = conditional     scroll to zoom, drag to pan",
        };

        controls.Controls.AddRange([_graphScope, _hops, hopsLabel, fit, legend]);

        host.Controls.Add(_graph);
        host.Controls.Add(controls);
        host.Controls.Add(Theme.MakeHeader("  Event chain"));

        return host;
    }

    private Control BuildIssuesPage()
    {
        _issues.Dock = DockStyle.Fill;
        _issues.View = View.Details;
        _issues.FullRowSelect = true;
        _issues.BorderStyle = BorderStyle.None;
        _issues.BackColor = Theme.Surface;
        _issues.Font = Theme.Ui;
        _issues.Columns.Add("Severity", 80);
        _issues.Columns.Add("Where", 340);
        _issues.Columns.Add("What", 900);
        _issues.DoubleClick += (_, _) =>
        {
            if (_issues.SelectedItems.Count > 0 && _issues.SelectedItems[0].Tag is string path)
                OpenInEditor(path);
        };

        return _issues;
    }

    // ================================================================ loading

    private void PromptOpen(bool asBaseGame)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = asBaseGame
                ? "Pick your Crusader Kings III install (the folder containing 'game', or 'game' itself)."
                : "Pick a mod folder, or your Crusader Kings III install.",
            UseDescriptionForTitle = true,
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var root = GameRoot.Resolve(dialog.SelectedPath);

        if (root is null)
        {
            MessageBox.Show(this,
                "That folder does not look like CK3 content — no 'common' or 'events' folder inside it, " +
                "and no 'game' folder containing one.",
                "Nothing to load", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (asBaseGame)
        {
            _baseGame = root;
            RelayerLocalization();
            SetStatus($"Base game set to {root.Path}. Mod localisation now falls back to it.");
            UpdateTitle();
            RefreshList();
            return;
        }

        if (!ConfirmDiscardingEdits()) return;
        LoadRoot(root);
    }

    private void LoadRoot(GameRoot root)
    {
        SetBusy(true, "Reading events…");
        _root = root;

        var files = root.EventFiles();
        _progress.Maximum = Math.Max(1, files.Count);

        Task.Run(() =>
        {
            var loaded = EventDatabase.Load(root, (done, total, path) =>
            {
                // Marshalled per file. The load is IO-bound, so the cost of the post is noise next
                // to the read it is reporting.
                BeginInvoke(() =>
                {
                    _progress.Maximum = Math.Max(1, total);
                    _progress.Value = Math.Min(done, _progress.Maximum);
                    if (path.Length > 0) SetStatus($"Reading {root.Relative(path)}…");
                });
            });

            var localization = Localization.Load(root);
            return (loaded, localization);
        }).ContinueWith(task =>
        {
            if (task.IsFaulted)
            {
                SetBusy(false);
                MessageBox.Show(this, task.Exception?.GetBaseException().Message ?? "Unknown error",
                    "Could not read that folder", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            (_database, _localization) = task.Result;
            _dirty.Clear();
            _vocabulary = null;
            _vocabularyView.Show(null);

            RelayerLocalization();
            FillNamespaceFilter();
            FillIssues();
            RefreshList();

            _inspector.SetContext(_localization, _vocabulary);
            _inspector.Show(null);
            _graph.Show(null);

            SetBusy(false);
            UpdateTitle();

            int events = _database!.Events.Count;
            var (links, dangling) = _database.AllLinks();

            SetStatus($"{events:N0} events in {_database.Files.Count:N0} files · " +
                      $"{links.Count:N0} links · {dangling.Count:N0} ids fired but not declared here · " +
                      $"{_localization?.Count ?? 0:N0} localisation keys" +
                      (_database.Issues.Count > 0 ? $" · {_database.Issues.Count} issues" : ""));

            if (events > 0) SelectRow(0);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>
    /// Points the mod's localisation at the base game's for keys it does not define.
    ///
    /// Without this every vanilla-defined title in a mod's event list reads "no localisation
    /// found", which trains the user to ignore the one warning that is worth reading.
    /// </summary>
    private void RelayerLocalization()
    {
        if (_localization is null) return;

        if (_baseGame is null || _root is null || _baseGame.Path == _root.Path)
        {
            _localization.Overlay(null);
            return;
        }

        _localization.Overlay(Localization.Load(_baseGame));
    }

    private void HarvestVocabulary()
    {
        // Vanilla is where the identifiers are. A mod folder declares a handful and inherits
        // thousands, so harvesting the mod alone produces an almost empty list that looks like a
        // bug — prefer the base game when one has been set.
        var source = _baseGame ?? _root;

        if (source is null)
        {
            MessageBox.Show(this, "Open a folder first.", "Nothing to harvest",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        SetBusy(true, $"Harvesting {source.Name}…");
        _progress.Style = ProgressBarStyle.Marquee;

        Task.Run(() => VanillaVocabulary.Harvest(source, folder =>
        {
            if (folder.Length > 0) BeginInvoke(() => SetStatus($"Harvesting {folder}…"));
        })).ContinueWith(task =>
        {
            _progress.Style = ProgressBarStyle.Continuous;
            SetBusy(false);

            if (task.IsFaulted)
            {
                MessageBox.Show(this, task.Exception?.GetBaseException().Message ?? "Unknown error",
                    "Could not harvest", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            _vocabulary = task.Result;
            _vocabularyView.Show(_vocabulary);
            _inspector.SetContext(_localization, _vocabulary);

            int terms = _vocabulary.Categories.Sum(c => c.Terms.Count);
            SetStatus($"Harvested {terms:N0} identifiers from {_vocabulary.FilesRead:N0} files in {source.Name}.");
            _tabs.SelectedIndex = 1;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    // ================================================================ list

    private void FillNamespaceFilter()
    {
        _namespaceFilter.Items.Clear();
        _namespaceFilter.Items.Add("All namespaces");

        if (_database is not null)
            foreach (string @namespace in _database.Namespaces)
                _namespaceFilter.Items.Add(@namespace);

        _namespaceFilter.SelectedIndex = 0;
    }

    private void RefreshList()
    {
        if (_database is null)
        {
            _shown = [];
            _list.VirtualListSize = 0;
            return;
        }

        string search = _search.Text.Trim();
        string? @namespace = _namespaceFilter.SelectedIndex > 0 ? (string)_namespaceFilter.SelectedItem! : null;
        var previous = CurrentEvent()?.Id;

        _shown = _database.Events.Where(Matches).ToList();

        _list.VirtualListSize = _shown.Count;
        _list.Invalidate();

        // Keep the selection through a filter change when the event survived it. Losing your place
        // every time you type a character in the search box makes the box unusable.
        int index = previous is null ? -1 : _shown.FindIndex(e => e.Id == previous);
        if (index >= 0) SelectRow(index);
        else if (_shown.Count > 0 && _list.SelectedIndices.Count == 0) SelectRow(0);

        bool Matches(Ck3Event @event)
        {
            if (@namespace is not null && !string.Equals(@event.Namespace, @namespace, StringComparison.OrdinalIgnoreCase))
                return false;

            if (search.Length == 0) return true;

            if (@event.Id.Contains(search, StringComparison.OrdinalIgnoreCase)) return true;
            if (Path.GetFileName(@event.FilePath).Contains(search, StringComparison.OrdinalIgnoreCase)) return true;

            // Searching the rendered title as well as the key is what makes "find the inheritance
            // event" work when you do not know what its id is, which is most of the time.
            string? title = _localization?.Get(@event.TitleKey);
            return title is not null && title.Contains(search, StringComparison.OrdinalIgnoreCase);
        }
    }

    private ListViewItem MakeRow(int index)
    {
        if (index < 0 || index >= _shown.Count) return new ListViewItem("");

        var @event = _shown[index];
        var item = new ListViewItem(@event.Id) { Tag = @event };

        string? title = _localization?.Get(@event.TitleKey);

        item.SubItems.Add(title is not null ? Localization.Preview(title)
            : @event.Hidden ? "(hidden event)"
            : @event.TitleKey ?? "");

        item.SubItems.Add(@event.Links.Count.ToString());
        item.SubItems.Add(_root?.Relative(@event.FilePath) ?? @event.FilePath);

        if (@event.Hidden) item.ForeColor = Theme.TextDim;
        if (_dirty.Contains(@event.FilePath)) item.ForeColor = Theme.Warning;
        if (!@event.Editable) item.ForeColor = Theme.Danger;

        return item;
    }

    private void SelectRow(int index)
    {
        if (index < 0 || index >= _shown.Count) return;

        _list.SelectedIndices.Clear();
        _list.SelectedIndices.Add(index);
        _list.EnsureVisible(index);
    }

    private Ck3Event? CurrentEvent()
    {
        if (_list.SelectedIndices.Count == 0) return null;

        int index = _list.SelectedIndices[0];
        return index >= 0 && index < _shown.Count ? _shown[index] : null;
    }

    /// <summary>Guards against the graph and the list bouncing a selection back and forth forever.</summary>
    private bool _syncing;

    private void OnListSelectionChanged()
    {
        if (_syncing) return;

        var @event = CurrentEvent();
        _inspector.Show(@event);

        if (@event is null) { _graph.Show(null); return; }

        RebuildGraph();
    }

    private void SelectById(string id) => SelectById(id, fromGraph: false);

    private void SelectById(string id, bool fromGraph)
    {
        if (_database is null || id.Length == 0) return;

        int index = _shown.FindIndex(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));

        if (index < 0)
        {
            // Filtered out, or not declared in this folder at all. Clearing the filters to reveal it
            // is what the user meant by clicking it.
            if (_database.ById(id) is null)
            {
                SetStatus($"{id} is fired here but not declared in this folder.");
                return;
            }

            _search.Text = "";
            _namespaceFilter.SelectedIndex = 0;
            RefreshList();
            index = _shown.FindIndex(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return;
        }

        _syncing = true;
        try
        {
            SelectRow(index);
            _inspector.Show(_shown[index]);
        }
        finally
        {
            _syncing = false;
        }

        // Clicking a node already on screen should not re-lay-out the graph under the cursor; it
        // should just move the highlight.
        if (fromGraph) _graph.Select(id);
        else RebuildGraph();
    }

    // ================================================================ graph

    private void RebuildGraph()
    {
        var @event = CurrentEvent();

        if (_database is null || @event is null)
        {
            _graph.Show(null);
            return;
        }

        IEnumerable<Ck3Event> seeds;
        int hops;

        switch (_graphScope.SelectedIndex)
        {
            case 1:
                seeds = _database.Events.Where(e => e.FilePath == @event.FilePath);
                hops = 0;
                break;

            case 2:
                seeds = _database.Events.Where(e =>
                    string.Equals(e.Namespace, @event.Namespace, StringComparison.OrdinalIgnoreCase));
                hops = 0;
                break;

            default:
                seeds = [@event];
                hops = (int)_hops.Value;
                break;
        }

        var graph = EventGraph.Build(_database, seeds, hops);
        _graph.Show(graph, @event.Id);

        if (graph.Truncated)
            SetStatus($"Graph capped at {graph.Nodes.Count} events — narrow the scope or reduce the hop count to see a full chain.");
    }

    // ================================================================ editing

    private void OnEventEdited()
    {
        var @event = CurrentEvent();
        if (@event is null) return;

        _dirty.Add(@event.FilePath);

        // The edit may have added or removed a trigger_event, so the picture is stale until it is
        // rebuilt. Cheap enough at these sizes to just do rather than to try to detect.
        RebuildGraph();
        _list.Invalidate();
        UpdateTitle();
    }

    private void SaveCurrentFile()
    {
        var @event = CurrentEvent();
        if (@event is null || _database is null) return;

        if (!@event.Editable)
        {
            MessageBox.Show(this,
                "This file did not survive the parser round-trip, so saving it could rewrite lines you " +
                "did not touch. It is open read-only. Please report the file — it means the parser is " +
                "missing part of the syntax.",
                "Read-only", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Save(@event.FilePath);
    }

    private void SaveAll()
    {
        if (_dirty.Count == 0) { SetStatus("Nothing to save."); return; }

        foreach (string path in _dirty.ToList()) Save(path);
    }

    private void Save(string path)
    {
        if (_database is null) return;

        try
        {
            _database.SaveDocument(path);
            _dirty.Remove(path);

            SetStatus($"Saved {_root?.Relative(path) ?? path}.");
            _list.Invalidate();
            UpdateTitle();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "Could not save", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private bool ConfirmDiscardingEdits()
    {
        if (_dirty.Count == 0) return true;

        var answer = MessageBox.Show(this,
            $"{_dirty.Count} file(s) have edits that have not been written to disk. Discard them?",
            "Unsaved edits", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

        return answer == DialogResult.Yes;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!ConfirmDiscardingEdits()) e.Cancel = true;
        base.OnFormClosing(e);
    }

    // ================================================================ issues

    private void FillIssues()
    {
        _issues.BeginUpdate();
        _issues.Items.Clear();

        if (_database is not null)
        {
            foreach (var issue in _database.Issues)
            {
                var item = new ListViewItem(issue.Severity.ToString()) { Tag = issue.Path };
                item.SubItems.Add(_root?.Relative(issue.Path) ?? issue.Path);
                item.SubItems.Add(issue.Message);

                item.ForeColor = issue.Severity switch
                {
                    IssueSeverity.Error => Theme.Danger,
                    IssueSeverity.Warning => Theme.Warning,
                    _ => Theme.Text,
                };

                _issues.Items.Add(item);
            }

            // Dangling targets are listed as information rather than as errors: a mod firing a
            // vanilla event is correct and common, and this only ever knows about one folder.
            var (_, dangling) = _database.AllLinks();

            foreach (string id in dangling.OrderBy(id => id, StringComparer.OrdinalIgnoreCase))
            {
                var item = new ListViewItem("Info") { ForeColor = Theme.TextDim };
                item.SubItems.Add(id);
                item.SubItems.Add("Fired by an event here but not declared here — a base-game event, or a typo.");
                _issues.Items.Add(item);
            }
        }

        if (_issues.Items.Count == 0)
            _issues.Items.Add(new ListViewItem("Info") { ForeColor = Theme.TextDim })
                .SubItems.AddRange(["", "Nothing to report — every event file parsed cleanly."]);

        _issues.EndUpdate();

        _tabs.TabPages[2].Text = _issues.Items.Count > 0 ? $"Issues ({_issues.Items.Count})" : "Issues";
    }

    // ================================================================ chrome helpers

    private void SetStatus(string text) => _status.Text = text;

    private void SetBusy(bool busy, string? message = null)
    {
        _progress.Visible = busy;
        _progress.Value = 0;
        Cursor = busy ? Cursors.AppStarting : Cursors.Default;

        if (message is not null) SetStatus(message);
    }

    private void UpdateTitle()
    {
        string root = _root is null ? "no folder" : $"{_root.Name} — {_root.Path}";
        string dirty = _dirty.Count > 0 ? $"  •  {_dirty.Count} unsaved" : "";

        Text = $"CK3 Mod Tools — {root}{dirty}";
        _rootLabel.Text = _baseGame is null || _baseGame.Path == _root?.Path
            ? _root is null ? "No folder open" : $"{_root.Name}  ({_root.Kind})"
            : $"{_root?.Name}  ·  base game: {_baseGame.Name}";
    }

    /// <summary>Hands a file to whatever the user has registered for .txt, which is their text editor.</summary>
    public static void OpenInEditor(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // No handler registered, or the file moved. Not worth a dialog — the user can see the
            // path in the row they just double-clicked.
        }
    }
}
