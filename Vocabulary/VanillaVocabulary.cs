using Ck3ModTools.Clausewitz;
using Ck3ModTools.Game;

namespace Ck3ModTools.Vocabulary;

/// <summary>One harvested identifier, with enough provenance to be worth trusting.</summary>
/// <param name="Name">The identifier as scripts write it.</param>
/// <param name="Uses">How many places it was seen, which is a rough proxy for how safe it is to use.</param>
/// <param name="FirstFile">A file it appears in, so the user can go read the real thing.</param>
public sealed record VocabTerm(string Name, int Uses, string FirstFile)
{
    public override string ToString() => Name;
}

/// <summary>A named group of harvested identifiers — "Modifiers", "Traits", and so on.</summary>
public sealed class VocabCategory(string name, string description)
{
    public string Name { get; } = name;

    /// <summary>What this category is and where it was read from, shown above the list.</summary>
    public string Description { get; } = description;

    public List<VocabTerm> Terms { get; } = [];
}

/// <summary>
/// The identifiers a root actually uses, read out of the installed game rather than hardcoded here.
///
/// The rule this exists to serve: <b>never invent an identifier that has to already exist.</b> An
/// event may invent its own id and its own loc keys, because the mod ships those. It may not invent
/// a modifier, a trait, a theme or a scripted effect, because those are declared by the base game
/// and by DLC the player may not own. Hardcoding a list of them works until the day it does not,
/// and then it is wrong silently.
///
/// So everything below is harvest-then-offer: read what vanilla writes in each slot, and let the
/// editor suggest from that. Two harvesting strategies, because CK3 declares identifiers two ways:
///
/// <list type="bullet">
/// <item><b>Declared</b> — a trait, a scripted effect and an event theme are each a top-level block
/// in a known folder, so the block's key is the identifier. Exact and complete.</item>
/// <item><b>Used</b> — a modifier such as <c>monthly_income</c> is engine-side and appears in no
/// declaration anywhere; the only evidence it exists is that vanilla writes it inside
/// <c>modifier = { }</c>. So those are collected by usage and ranked by count, which is why
/// <see cref="VocabTerm.Uses"/> is on the record.</item>
/// </list>
/// </summary>
public sealed class VanillaVocabulary
{
    private VanillaVocabulary(GameRoot root) => Root = root;

    public GameRoot Root { get; }

    public List<VocabCategory> Categories { get; } = [];

    /// <summary>Files read, for the status line — the harvest is the slowest thing this app does.</summary>
    public int FilesRead { get; private set; }

    /// <summary>Every term in every category, for the editor's "does this exist" check.</summary>
    private readonly Dictionary<string, HashSet<string>> _byCategory = new(StringComparer.OrdinalIgnoreCase);

    public bool Knows(string category, string? term) =>
        term is not null &&
        _byCategory.TryGetValue(category, out var set) &&
        set.Contains(term);

    public IReadOnlyCollection<string> Terms(string category) =>
        _byCategory.TryGetValue(category, out var set) ? set : [];

    // Category names, used as keys by the validator as well as as labels.
    public const string Modifiers = "Modifiers";
    public const string Traits = "Traits";
    public const string ScriptedEffects = "Scripted effects";
    public const string ScriptedTriggers = "Scripted triggers";
    public const string ScriptValues = "Script values";
    public const string EventThemes = "Event themes";
    public const string EventBackgrounds = "Event backgrounds";
    public const string OnActions = "On-actions";
    public const string EventTypes = "Event types";

    /// <summary>
    /// Reads the root's <c>common/</c> folders.
    ///
    /// <paramref name="progress"/> is called per folder rather than per file: the folders are the
    /// units a user recognises, and <c>common/</c> in vanilla is thousands of files that would
    /// otherwise scroll past too fast to read.
    /// </summary>
    public static VanillaVocabulary Harvest(GameRoot root, Action<string>? progress = null)
    {
        var vocabulary = new VanillaVocabulary(root);

        vocabulary.Declared(progress, Traits, "traits",
            "Every trait declared in common/traits. Usable in has_trait, add_trait and trait scopes.");

        vocabulary.Declared(progress, ScriptedEffects, "scripted_effects",
            "Effects declared in common/scripted_effects, callable by name from an event's immediate or option.");

        vocabulary.Declared(progress, ScriptedTriggers, "scripted_triggers",
            "Triggers declared in common/scripted_triggers, callable by name from an event's trigger block.");

        vocabulary.Declared(progress, ScriptValues, "script_values",
            "Named values from common/script_values, usable anywhere a number is.");

        vocabulary.Declared(progress, EventThemes, "event_themes",
            "Themes from common/event_themes. An event's theme picks its background, icon and sound.");

        vocabulary.Declared(progress, EventBackgrounds, "event_backgrounds",
            "Backgrounds from common/event_backgrounds, referenced by a theme or overridden per event.");

        vocabulary.Declared(progress, OnActions, "on_action",
            "Engine and script hooks from common/on_action. An event fires from one of these or from another event.");

        vocabulary.HarvestModifiers(progress);
        vocabulary.HarvestEventTypes(progress);

        progress?.Invoke("");
        return vocabulary;
    }

    /// <summary>
    /// Collects the top-level block keys of every file in a <c>common/</c> subfolder.
    ///
    /// That is the declaration form for most of CK3's content: one block per thing, keyed by its
    /// identifier. Keys beginning <c>@</c> are script variables rather than declarations, and
    /// anything without a block is a file-level setting, so both are skipped.
    /// </summary>
    private void Declared(Action<string>? progress, string category, string folder, string description)
    {
        progress?.Invoke($"common/{folder}");

        var counts = new Dictionary<string, (int Uses, string File)>(StringComparer.OrdinalIgnoreCase);

        foreach (string path in Root.CommonFiles(folder))
        {
            PdxDocument document;
            try { document = PdxDocument.Load(path); }
            catch (Exception ex) when (ex is FormatException or IOException) { continue; }

            FilesRead++;

            foreach (var node in document.Roots)
            {
                if (!node.HasBlock || node.Key is null) continue;

                string key = node.KeyText;
                if (key.Length == 0 || key.StartsWith('@')) continue;

                counts[key] = counts.TryGetValue(key, out var seen)
                    ? (seen.Uses + 1, seen.File)
                    : (1, path);
            }
        }

        Store(category, description, counts);
    }

    /// <summary>
    /// Collects modifier terms by looking at what vanilla writes inside modifier blocks.
    ///
    /// There is no file that lists them: <c>monthly_income</c>, <c>knight_effectiveness_mult</c> and
    /// the rest are engine-side, and the only way to know they exist without shipping a list that
    /// rots at the next patch is to read what the base game itself references. Scanning every
    /// <c>common/</c> file is slow enough to be worth mentioning — a few seconds on vanilla — which
    /// is why this reports progress.
    /// </summary>
    private void HarvestModifiers(Action<string>? progress)
    {
        progress?.Invoke("common/ (modifier terms)");

        // The block keys whose *contents* are modifier terms. A `modifier = { ... }` inside a
        // script value or a trigger is a weight, not a modifier set, so those are filtered below by
        // requiring a numeric right-hand side.
        var carriers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "modifier", "character_modifier", "county_modifier", "culture_modifier",
            "doctrine_character_modifier", "owner_modifier", "knight_modifier",
            "holding_modifier", "province_modifier", "councillor_modifier",
        };

        var counts = new Dictionary<string, (int Uses, string File)>(StringComparer.OrdinalIgnoreCase);

        if (!Directory.Exists(Root.CommonDir))
        {
            Store(Modifiers, ModifierDescription, counts);
            return;
        }

        // Two of CK3's schemas put modifier terms at the top of the block rather than inside a
        // nested `modifier = { }`: a trait writes `martial = 2` directly, and a static modifier
        // definition writes its whole effect that way. Those files are read with the skip-list
        // below instead of the carrier rule.
        var topLevelFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "traits", "modifiers" };

        foreach (string path in Directory.EnumerateFiles(Root.CommonDir, "*.txt", SearchOption.AllDirectories))
        {
            PdxDocument document;
            try { document = PdxDocument.Load(path); }
            catch (Exception ex) when (ex is FormatException or IOException) { continue; }

            FilesRead++;

            bool topLevel = topLevelFolders.Contains(
                System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path)) ?? "");

            foreach (var root in document.Roots)
            {
                if (topLevel && root.HasBlock) Collect(root, NotAModifier);

                foreach (var node in root.Descendants())
                    if (node.HasBlock && carriers.Contains(node.KeyText)) Collect(node, WeightKeys);
            }

            void Collect(PdxNode block, HashSet<string> skip)
            {
                foreach (var term in block.Children)
                {
                    if (term.IsBare || term.HasBlock) continue;

                    // A modifier line is always `name = <number>`. Requiring that is what keeps
                    // `modifier = { factor = 2 always = yes }` weight blocks out of the list.
                    if (!IsNumeric(term.ValueText)) continue;

                    string key = term.KeyText;
                    if (key.Length == 0 || key.StartsWith('@') || skip.Contains(key)) continue;

                    counts[key] = counts.TryGetValue(key, out var seen)
                        ? (seen.Uses + 1, seen.File)
                        : (1, path);
                }
            }
        }

        Store(Modifiers, ModifierDescription, counts);
    }

    /// <summary>Keys inside a weight block that are the weight itself rather than a modifier.</summary>
    private static readonly HashSet<string> WeightKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "factor", "add", "value", "desc", "trigger",
    };

    /// <summary>
    /// Numeric fields of the trait and static-modifier schemas that are not modifiers.
    ///
    /// A hand-written list, which is exactly what the rest of this file exists to avoid — so it is
    /// worth saying why this one is acceptable. It never gates whether an identifier <em>exists</em>;
    /// it only decides whether a term appears in a browse list. Being wrong here costs a spurious
    /// row that a modder will recognise as not-a-modifier, or a missing row for a term that is
    /// picked up anyway from the thousands of ordinary <c>modifier = { }</c> blocks elsewhere. That
    /// is a very different failure from inventing an identifier a save game then references.
    /// </summary>
    private static readonly HashSet<string> NotAModifier = new(StringComparer.OrdinalIgnoreCase)
    {
        // Trait schema.
        "index", "birth", "random_creation", "inherit_chance", "desirability", "level",
        "both_parent_has_trait_inherit_chance", "minimum_age", "maximum_age", "ruler_designer_cost",
        "same_opinion", "same_opinion_if_same_faith", "opposite_opinion", "same_faith_opinion",

        // Static modifier schema.
        "icon", "stacking", "scale",
    };

    private const string ModifierDescription =
        "Modifier terms harvested from every modifier block under common/, plus the bodies of traits and " +
        "static modifiers, which write theirs at the top level. These are engine-side and " +
        "declared nowhere, so the count is how many times the base game uses each — a high count means " +
        "it is well established, a count of one is worth checking against the file it came from.";

    /// <summary>The <c>type = </c> values events in this root actually use, which is the honest list.</summary>
    private void HarvestEventTypes(Action<string>? progress)
    {
        progress?.Invoke("events/");

        var counts = new Dictionary<string, (int Uses, string File)>(StringComparer.OrdinalIgnoreCase);

        foreach (string path in Root.EventFiles())
        {
            PdxDocument document;
            try { document = PdxDocument.Load(path); }
            catch (Exception ex) when (ex is FormatException or IOException) { continue; }

            FilesRead++;

            foreach (var root in document.Roots)
            {
                if (!root.HasBlock) continue;

                string? type = root.Scalar("type");
                if (string.IsNullOrEmpty(type)) continue;

                counts[type] = counts.TryGetValue(type, out var seen)
                    ? (seen.Uses + 1, seen.File)
                    : (1, path);
            }
        }

        Store(EventTypes, "Every value of `type =` used by events in this folder.", counts);
    }

    private void Store(string name, string description, Dictionary<string, (int Uses, string File)> counts)
    {
        var category = new VocabCategory(name, description);

        foreach (var (term, (uses, file)) in counts.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            category.Terms.Add(new VocabTerm(term, uses, file));

        Categories.Add(category);
        _byCategory[name] = new HashSet<string>(counts.Keys, StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsNumeric(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;

        // Script values are legal on the right of a modifier too, and they are identifiers. Those
        // are the false negatives here: the modifier name is still collected from the thousand
        // other places it appears with a literal.
        return double.TryParse(text, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out _);
    }
}
