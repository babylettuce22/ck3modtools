using Ck3ModTools.Game;
using Ck3ModTools.Vocabulary;

namespace Ck3ModTools.Tests;

internal static class VocabularyChecks
{
    public static void Run(GameRoot root)
    {
        Check.Section("Vocabulary harvest");

        var vocabulary = VanillaVocabulary.Harvest(root);

        Check.That("harvests declared traits",
            vocabulary.Knows(VanillaVocabulary.Traits, "brave") &&
            vocabulary.Knows(VanillaVocabulary.Traits, "paranoid"));

        Check.That("harvests event themes", vocabulary.Knows(VanillaVocabulary.EventThemes, "intrigue"));
        Check.That("harvests on-actions", vocabulary.Knows(VanillaVocabulary.OnActions, "on_birthday"));
        Check.That("harvests scripted effects", vocabulary.Knows(VanillaVocabulary.ScriptedEffects, "my_effect"));

        Check.That("skips @script variables, which are not declarations",
            !vocabulary.Knows(VanillaVocabulary.ScriptedEffects, "@base"));

        Check.That("harvests the event types actually used",
            vocabulary.Knows(VanillaVocabulary.EventTypes, "character_event") &&
            vocabulary.Knows(VanillaVocabulary.EventTypes, "letter_event"));

        Check.Section("Modifier terms");

        // Modifiers are engine-side and declared nowhere, so they are collected from what the files
        // use -- both from `modifier = { }` blocks and from the trait and static-modifier bodies
        // that write their terms at the top level.
        Check.That("finds terms inside a modifier block",
            vocabulary.Knows(VanillaVocabulary.Modifiers, "monthly_income") &&
            vocabulary.Knows(VanillaVocabulary.Modifiers, "stress_gain_mult"));

        Check.That("finds terms written directly in a trait body",
            vocabulary.Knows(VanillaVocabulary.Modifiers, "monthly_prestige") &&
            vocabulary.Knows(VanillaVocabulary.Modifiers, "prowess"),
            string.Join(",", vocabulary.Terms(VanillaVocabulary.Modifiers)));

        Check.That("does not mistake a weight's `factor` for a modifier",
            !vocabulary.Knows(VanillaVocabulary.Modifiers, "factor"));

        Check.That("does not mistake trait `index` for a modifier",
            !vocabulary.Knows(VanillaVocabulary.Modifiers, "index"));

        Check.That("does not mistake static-modifier `icon` for a modifier",
            !vocabulary.Knows(VanillaVocabulary.Modifiers, "icon"));

        var modifiers = vocabulary.Categories.First(c => c.Name == VanillaVocabulary.Modifiers);

        Check.Equal("counts a term seen in two places",
            2, modifiers.Terms.First(t => t.Name == "monthly_income").Uses);

        Check.That("records where each term was found",
            modifiers.Terms.All(t => File.Exists(t.FirstFile)));

        Check.That("sorts terms so the list is stable",
            modifiers.Terms.Select(t => t.Name)
                .SequenceEqual(modifiers.Terms.Select(t => t.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)));

        Check.Section("Vocabulary lookups");

        Check.That("an unknown term is unknown", !vocabulary.Knows(VanillaVocabulary.Traits, "not_a_trait"));
        Check.That("an unknown category is empty, not an error", vocabulary.Terms("Nonsense").Count == 0);
        Check.That("a null term is not a crash", !vocabulary.Knows(VanillaVocabulary.Traits, null));
        Check.That("read at least one file", vocabulary.FilesRead > 0, vocabulary.FilesRead.ToString());
    }
}
