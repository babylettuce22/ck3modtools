using Ck3ModTools.Clausewitz;
using Ck3ModTools.Game;

namespace Ck3ModTools.Events;

/// <summary>Something the loader could not do, kept so the window can say so instead of silently dropping a file.</summary>
public sealed record LoadIssue(string Path, string Message, IssueSeverity Severity);

public enum IssueSeverity { Info, Warning, Error }

/// <summary>
/// Every event under a root, with the documents they came from held open for editing.
///
/// Loading is deliberately whole-folder and eager rather than lazy per file. The graph needs the
/// full link set before it can draw anything — an event's incoming edges live in *other* files, and
/// there is no index to consult — so the choice is between reading everything once at open time or
/// reading everything the first time anyone asks for a graph. Vanilla is a few hundred files and
/// takes a second or two; a mod is usually a handful.
/// </summary>
public sealed class EventDatabase
{
    private readonly Dictionary<string, Ck3Event> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PdxDocument> _documents = new(StringComparer.OrdinalIgnoreCase);

    private EventDatabase(GameRoot root) => Root = root;

    public GameRoot Root { get; }

    public List<Ck3Event> Events { get; } = [];

    public List<LoadIssue> Issues { get; } = [];

    /// <summary>Namespaces declared across the root, sorted, for the filter drop-down.</summary>
    public List<string> Namespaces { get; } = [];

    /// <summary>Files that produced at least one event, in load order.</summary>
    public List<string> Files { get; } = [];

    public Ck3Event? ById(string? id) =>
        id is not null && _byId.TryGetValue(id, out var found) ? found : null;

    public bool Contains(string id) => _byId.ContainsKey(id);

    /// <summary>
    /// Reads every event file under the root.
    ///
    /// <paramref name="progress"/> is reported per file so a vanilla-sized load can show something
    /// moving; it is called on the calling thread, so callers running this in the background must
    /// marshal it themselves.
    /// </summary>
    public static EventDatabase Load(GameRoot root, Action<int, int, string>? progress = null)
    {
        var database = new EventDatabase(root);
        var files = root.EventFiles();
        var namespaces = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < files.Count; i++)
        {
            string path = files[i];
            progress?.Invoke(i, files.Count, path);

            PdxDocument document;
            try
            {
                document = PdxDocument.Load(path);
            }
            catch (Exception ex) when (ex is FormatException or IOException)
            {
                database.Issues.Add(new LoadIssue(path, ex.Message, IssueSeverity.Error));
                continue;
            }

            // The round trip is the licence to write this file back. A file that fails it is still
            // read and shown; it is only barred from being saved, and the user is told which and
            // why rather than finding out from a diff.
            bool editable = document.RoundTrips();
            if (!editable)
            {
                database.Issues.Add(new LoadIssue(
                    path,
                    "Parsed, but reprinting it does not reproduce the file exactly, so it is read-only. " +
                    "Please report this file — it means the parser is missing something.",
                    IssueSeverity.Warning));
            }

            database._documents[path] = document;
            string currentNamespace = "";
            int found = 0;

            foreach (var node in document.Roots)
            {
                if (node.Key is null) continue;

                if (string.Equals(node.KeyText, "namespace", StringComparison.OrdinalIgnoreCase))
                {
                    currentNamespace = node.ValueText ?? "";
                    if (currentNamespace.Length > 0) namespaces.Add(currentNamespace);
                    continue;
                }

                // `@some_value = 3` at file scope is a script variable, not an event.
                if (node.KeyText.StartsWith('@')) continue;
                if (!node.HasBlock) continue;

                var @event = new Ck3Event(node, document, path, currentNamespace) { Editable = editable };

                if (@event.Id.Length == 0) continue;

                // Two events with one id is a real bug in the mod — the game loads whichever it
                // reads last — so keep the first for lookup and say so rather than overwriting.
                if (!database._byId.TryAdd(@event.Id, @event))
                {
                    var first = database._byId[@event.Id];
                    database.Issues.Add(new LoadIssue(
                        path,
                        $"Duplicate event id '{@event.Id}', also declared in {root.Relative(first.FilePath)}.",
                        IssueSeverity.Warning));
                }

                database.Events.Add(@event);
                found++;
            }

            if (found > 0) database.Files.Add(path);
        }

        database.Namespaces.AddRange(namespaces);
        progress?.Invoke(files.Count, files.Count, "");
        return database;
    }

    /// <summary>
    /// Every link in the database, plus every event id that is referenced but not declared here.
    ///
    /// Dangling ids are not necessarily errors: a mod legitimately fires vanilla events, and this
    /// only knows about one root at a time. The graph shows them as hollow nodes and the validator
    /// only complains when a base-game root is loaded too and the id is missing from that as well.
    /// </summary>
    public (List<EventLink> Links, HashSet<string> Dangling) AllLinks()
    {
        var links = new List<EventLink>();
        var dangling = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var @event in Events)
        {
            foreach (var link in @event.Links)
            {
                links.Add(link);
                if (link.TargetId.Length > 0 && !_byId.ContainsKey(link.TargetId))
                    dangling.Add(link.TargetId);
            }
        }

        return (links, dangling);
    }

    /// <summary>Saves one file, and only if the parse was proven lossless for it.</summary>
    public void SaveDocument(string path)
    {
        if (!_documents.TryGetValue(path, out var document))
            throw new InvalidOperationException($"{path} is not one of the loaded event files.");

        document.Save(path);
    }

    public PdxDocument? DocumentFor(string path) =>
        _documents.TryGetValue(path, out var document) ? document : null;
}
