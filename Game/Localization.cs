using System.Text;

namespace Ck3ModTools.Game;

/// <summary>
/// The localisation keys a root defines, so the event list can show what a title actually says
/// rather than <c>my_ns.0001.t</c>.
///
/// CK3 loc is YAML-shaped but is not YAML — the value is a quoted string on the same line as the
/// key, with a version number between them, and the file is read line by line by the game too. So
/// this reads it line by line rather than pulling in a YAML parser that would then have to be
/// argued out of its opinions about tabs and colons.
///
/// A mod is layered over the base game here: <see cref="Overlay"/> takes a second root's keys as a
/// fallback, which is what lets a mod show vanilla text for the keys it does not itself redefine.
/// </summary>
public sealed class Localization
{
    private readonly Dictionary<string, string> _entries = new(StringComparer.OrdinalIgnoreCase);
    private Localization? _fallback;

    /// <summary>How many keys were read, for the status line.</summary>
    public int Count => _entries.Count;

    /// <summary>Every key this layer defines, the fallback excluded.</summary>
    public IEnumerable<string> Keys => _entries.Keys;

    /// <summary>The text for a key, or null when neither this layer nor its fallback has it.</summary>
    public string? Get(string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        if (_entries.TryGetValue(key, out string? value)) return value;
        return _fallback?.Get(key);
    }

    public bool Has(string? key) => Get(key) is not null;

    /// <summary>Points this layer at another to consult for keys it does not define itself.</summary>
    public void Overlay(Localization? fallback) => _fallback = fallback;

    /// <summary>
    /// Reads every <c>.yml</c> under a root's <c>localization/</c> for one language.
    ///
    /// Languages other than the requested one are skipped by folder, not by the <c>l_english:</c>
    /// header, because a handful of mods put English text in a file whose header says otherwise and
    /// the folder is what the game actually goes by.
    /// </summary>
    public static Localization Load(GameRoot root, string language = "english")
    {
        var loc = new Localization();
        string dir = root.LocalizationDir;
        if (!Directory.Exists(dir)) return loc;

        foreach (string path in Directory.EnumerateFiles(dir, "*.yml", SearchOption.AllDirectories))
        {
            // Two layouts are both normal. The documented one puts files in a language folder --
            // localization/english/, and localization/replace/english/ for an override. The other
            // is a mod that drops `foo_l_english.yml` straight into localization/ and relies on the
            // suffix; the game loads those too, so refusing them would hide half a mod's text.
            string relative = path[dir.Length..].Replace('\\', '/');
            bool inLanguageFolder = relative.Contains('/' + language + '/', StringComparison.OrdinalIgnoreCase);
            bool namedForLanguage = Path.GetFileNameWithoutExtension(path)
                .EndsWith("_l_" + language, StringComparison.OrdinalIgnoreCase);

            if (!inLanguageFolder && !namedForLanguage) continue;

            try { loc.ReadFile(path); }
            catch (IOException) { /* A file we cannot open costs us its keys and nothing else. */ }
        }

        return loc;
    }

    private void ReadFile(string path)
    {
        foreach (string raw in File.ReadLines(path, Encoding.UTF8))
        {
            var line = raw.AsSpan().Trim();
            if (line.IsEmpty || line[0] == '#') continue;

            int colon = line.IndexOf(':');
            if (colon <= 0) continue;

            var key = line[..colon].Trim();
            if (key.IsEmpty || key.StartsWith("l_")) continue;

            // `key:0 "text"` — the number is a version the game ignores and mods often omit.
            var rest = line[(colon + 1)..];
            int quote = rest.IndexOf('"');
            if (quote < 0) continue;

            var body = rest[(quote + 1)..];
            int end = LastUnescapedQuote(body);
            string value = (end < 0 ? body : body[..end]).ToString();

            // Last writer wins, matching how the game resolves two files defining the same key: it
            // has no defined order either, and neither answer is more right than the other.
            _entries[key.ToString()] = value.Replace("\\\"", "\"").Replace("\\n", "\n");
        }
    }

    private static int LastUnescapedQuote(ReadOnlySpan<char> text)
    {
        for (int i = text.Length - 1; i >= 0; i--)
            if (text[i] == '"' && (i == 0 || text[i - 1] != '\\')) return i;
        return -1;
    }

    /// <summary>
    /// Loc text with the game's own markup stripped, for showing in a list cell.
    ///
    /// Only the two constructs that make a one-line preview unreadable are removed: <c>[...]</c>
    /// data functions and <c>#tag ... #!</c> formatting. Icons and scope references are left as
    /// written, because replacing them with nothing would silently change what the modder sees the
    /// line say.
    /// </summary>
    public static string Preview(string text)
    {
        var sb = new StringBuilder(text.Length);
        int depth = 0;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];

            if (c == '[') { depth++; continue; }
            if (c == ']') { if (depth > 0) depth--; continue; }
            if (depth > 0) continue;

            if (c == '#')
            {
                // `#!` closes a formatting run; `#bold ` opens one. Both are noise in a preview.
                if (i + 1 < text.Length && text[i + 1] == '!') { i++; continue; }

                int space = text.IndexOf(' ', i);
                if (space > i && space - i <= 20) { i = space; continue; }
            }

            sb.Append(c == '\n' ? ' ' : c);
        }

        return sb.ToString().Trim();
    }
}
