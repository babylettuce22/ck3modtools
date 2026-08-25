namespace Ck3ModTools.Game;

/// <summary>
/// A folder that holds CK3 script — a mod, or the base game's own <c>game</c> directory.
///
/// The two have the same shape below the top: <c>common/</c>, <c>events/</c>, <c>localization/</c>,
/// <c>gfx/</c>. That is what makes one type enough for both, and it is also the whole reason this
/// app can point at vanilla to learn what exists and at a mod to change it.
///
/// The only thing that needs sorting out is where the top actually is, because users hand tools
/// three different paths for the same install: the Steam folder (which contains <c>game/</c>), the
/// <c>game/</c> folder itself, and a mod folder (which contains a <c>.mod</c> descriptor). All
/// three resolve here rather than at every call site.
/// </summary>
public sealed class GameRoot
{
    private GameRoot(string path, RootKind kind, string? descriptorName)
    {
        Path = path;
        Kind = kind;
        Name = descriptorName ?? new DirectoryInfo(path).Name;
    }

    /// <summary>The resolved directory that directly contains <c>common/</c> and <c>events/</c>.</summary>
    public string Path { get; }

    public RootKind Kind { get; }

    /// <summary>The mod's declared name where there is one, else the folder name.</summary>
    public string Name { get; }

    public string EventsDir => System.IO.Path.Combine(Path, "events");
    public string CommonDir => System.IO.Path.Combine(Path, "common");
    public string LocalizationDir => System.IO.Path.Combine(Path, "localization");

    public bool HasEvents => Directory.Exists(EventsDir);

    /// <summary>
    /// Works out which of the three shapes <paramref name="path"/> is and resolves to the real root.
    /// Returns null when the folder holds no CK3 script at all, which is worth saying plainly rather
    /// than opening an empty window.
    /// </summary>
    public static GameRoot? Resolve(string path)
    {
        if (!Directory.Exists(path)) return null;

        // The Steam install folder, one level above the content.
        string nested = System.IO.Path.Combine(path, "game");
        if (!LooksLikeRoot(path) && LooksLikeRoot(nested)) path = nested;

        if (!LooksLikeRoot(path)) return null;

        // A mod names itself in its descriptor; a folder called "mymod_dev" is rarely what the
        // author calls it in the launcher, so prefer what they wrote.
        string? descriptor = FindDescriptor(path);
        string? declaredName = descriptor is null ? null : ReadDescriptorName(descriptor);

        var kind = descriptor is not null ? RootKind.Mod
            : File.Exists(System.IO.Path.Combine(path, "map_data", "definition.csv")) ? RootKind.BaseGame
            : RootKind.Unknown;

        return new GameRoot(path, kind, declaredName);
    }

    private static bool LooksLikeRoot(string path) =>
        Directory.Exists(System.IO.Path.Combine(path, "events")) ||
        Directory.Exists(System.IO.Path.Combine(path, "common"));

    /// <summary>
    /// The mod descriptor, which sits either beside the content or one level up.
    ///
    /// Both layouts are normal: the Paradox launcher writes <c>descriptor.mod</c> inside the mod
    /// folder, while a Steam Workshop checkout keeps the <c>.mod</c> file next to the folder it
    /// points at.
    /// </summary>
    private static string? FindDescriptor(string path)
    {
        string inside = System.IO.Path.Combine(path, "descriptor.mod");
        if (File.Exists(inside)) return inside;

        var parent = Directory.GetParent(path);
        if (parent is null) return null;

        string sibling = System.IO.Path.Combine(parent.FullName, new DirectoryInfo(path).Name + ".mod");
        return File.Exists(sibling) ? sibling : null;
    }

    private static string? ReadDescriptorName(string descriptorPath)
    {
        try
        {
            var document = Clausewitz.PdxDocument.Load(descriptorPath);
            foreach (var root in document.Roots)
                if (string.Equals(root.KeyText, "name", StringComparison.OrdinalIgnoreCase))
                    return root.ValueText;
        }
        catch (Exception)
        {
            // A descriptor we cannot read is not a reason to refuse the folder — it only costs us
            // the pretty name, and the folder name is right there.
        }

        return null;
    }

    /// <summary>Every <c>.txt</c> under <c>events/</c>, sorted so the list is stable between runs.</summary>
    public IReadOnlyList<string> EventFiles()
    {
        if (!HasEvents) return [];

        var files = Directory.GetFiles(EventsDir, "*.txt", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        return files;
    }

    /// <summary>Every <c>.txt</c> under a named <c>common/</c> subfolder, or nothing if it is absent.</summary>
    public IReadOnlyList<string> CommonFiles(string subfolder)
    {
        string dir = System.IO.Path.Combine(CommonDir, subfolder);
        if (!Directory.Exists(dir)) return [];

        var files = Directory.GetFiles(dir, "*.txt", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        return files;
    }

    /// <summary>A path relative to the root, for display in lists where the full path is noise.</summary>
    public string Relative(string fullPath) =>
        fullPath.StartsWith(Path, StringComparison.OrdinalIgnoreCase)
            ? fullPath[Path.Length..].TrimStart('\\', '/')
            : fullPath;

    public override string ToString() => $"{Name} ({Kind})";
}

public enum RootKind
{
    /// <summary>Has a <c>.mod</c> descriptor.</summary>
    Mod,

    /// <summary>Has the base game's map data, so it is an install rather than a mod.</summary>
    BaseGame,

    /// <summary>CK3-shaped, but says nothing about which it is. Treated as a mod.</summary>
    Unknown,
}
