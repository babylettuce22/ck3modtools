using System.Drawing;
using System.Windows.Forms;
using Ck3ModTools.Vocabulary;

namespace Ck3ModTools.UI;

/// <summary>
/// A browser over what a game folder actually declares: traits, modifiers, scripted effects, event
/// themes, on-actions.
///
/// The point is not reference documentation — the wiki does that better. It is to answer "does this
/// identifier exist in the install I am modding" without alt-tabbing, and to answer it from the
/// files rather than from a list someone typed out two patches ago. So every row carries a use
/// count and the file it was found in, and double-clicking one opens that file.
/// </summary>
internal sealed class VocabularyView : Panel
{
    private readonly ListBox _categories = new();
    private readonly ListView _terms = new();
    private readonly TextBox _filter = new();
    private readonly Label _description = new();
    private readonly Label _count = new();

    private VanillaVocabulary? _vocabulary;
    private VocabCategory? _current;

    public VocabularyView()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.Background;

        _categories.Dock = DockStyle.Left;
        _categories.Width = 170;
        _categories.BorderStyle = BorderStyle.None;
        _categories.BackColor = Theme.SurfaceHigh;
        _categories.ForeColor = Theme.Text;
        _categories.Font = Theme.Ui;
        _categories.IntegralHeight = false;
        _categories.SelectedIndexChanged += (_, _) => ShowCategory();

        _filter.Dock = DockStyle.Top;
        _filter.Font = Theme.Ui;
        _filter.BorderStyle = BorderStyle.FixedSingle;
        _filter.PlaceholderText = "Filter…";
        _filter.Margin = new Padding(0);
        _filter.TextChanged += (_, _) => FillTerms();

        _description.Dock = DockStyle.Top;
        _description.Font = Theme.UiSmall;
        _description.ForeColor = Theme.TextDim;
        _description.Height = 46;
        _description.Padding = new Padding(6, 4, 6, 4);

        _terms.Dock = DockStyle.Fill;
        _terms.View = View.Details;
        _terms.FullRowSelect = true;
        _terms.BorderStyle = BorderStyle.None;
        _terms.BackColor = Theme.Surface;
        _terms.ForeColor = Theme.Text;
        _terms.Font = Theme.Ui;

        // Virtual mode: the modifier category alone is a few thousand rows on vanilla, and filling
        // a ListView with those on every keystroke of the filter is a visibly slow window.
        _terms.VirtualMode = true;
        _terms.RetrieveVirtualItem += (_, e) => e.Item = MakeItem(e.ItemIndex);
        _terms.Columns.Add("Identifier", 300);
        _terms.Columns.Add("Uses", 60, HorizontalAlignment.Right);
        _terms.Columns.Add("Found in", 420);
        _terms.DoubleClick += (_, _) => OpenSelected();

        _count.Dock = DockStyle.Bottom;
        _count.Height = 22;
        _count.Font = Theme.UiSmall;
        _count.ForeColor = Theme.TextDim;
        _count.Padding = new Padding(6, 4, 0, 0);

        var right = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };
        right.Controls.Add(_terms);
        right.Controls.Add(_count);
        right.Controls.Add(_filter);
        right.Controls.Add(_description);

        Controls.Add(right);
        Controls.Add(_categories);
    }

    /// <summary>The filtered rows, recomputed only when the filter or the category changes.</summary>
    private List<VocabTerm> _shown = [];

    public void Show(VanillaVocabulary? vocabulary)
    {
        _vocabulary = vocabulary;
        _categories.Items.Clear();

        if (vocabulary is null)
        {
            _shown = [];
            _terms.VirtualListSize = 0;
            _description.Text = "Open a folder and choose Harvest vocabulary to read what it declares.";
            _count.Text = "";
            return;
        }

        foreach (var category in vocabulary.Categories)
            _categories.Items.Add($"{category.Name}  ({category.Terms.Count})");

        if (_categories.Items.Count > 0) _categories.SelectedIndex = 0;
    }

    private void ShowCategory()
    {
        int index = _categories.SelectedIndex;
        _current = _vocabulary is not null && index >= 0 && index < _vocabulary.Categories.Count
            ? _vocabulary.Categories[index]
            : null;

        _description.Text = _current?.Description ?? "";
        FillTerms();
    }

    private void FillTerms()
    {
        string filter = _filter.Text.Trim();

        _shown = _current is null
            ? []
            : filter.Length == 0
                ? _current.Terms
                : _current.Terms
                    .Where(t => t.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    .ToList();

        _terms.VirtualListSize = _shown.Count;
        _terms.Invalidate();

        _count.Text = _current is null
            ? ""
            : filter.Length == 0
                ? $"{_shown.Count:N0} identifiers"
                : $"{_shown.Count:N0} of {_current.Terms.Count:N0} match “{filter}”";
    }

    private ListViewItem MakeItem(int index)
    {
        if (index < 0 || index >= _shown.Count) return new ListViewItem("");

        var term = _shown[index];
        var item = new ListViewItem(term.Name) { Tag = term };

        item.SubItems.Add(term.Uses.ToString("N0"));
        item.SubItems.Add(_vocabulary?.Root.Relative(term.FirstFile) ?? term.FirstFile);

        // A term seen exactly once is the one most likely to be a typo in the base game, a
        // DLC-gated identifier, or this tool mis-reading a block. Worth a second look either way.
        if (term.Uses == 1) item.ForeColor = Theme.TextDim;

        return item;
    }

    private void OpenSelected()
    {
        if (_terms.SelectedIndices.Count == 0) return;

        int index = _terms.SelectedIndices[0];
        if (index < 0 || index >= _shown.Count) return;

        MainForm.OpenInEditor(_shown[index].FirstFile);
    }
}
