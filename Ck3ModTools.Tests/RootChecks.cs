using Ck3ModTools.Game;

namespace Ck3ModTools.Tests;

internal static class RootChecks
{
    public static void Run(GameRoot root)
    {
        Check.Section("Folder discovery");

        Check.Equal("reads the name out of descriptor.mod", "Fixture Test Mod", root.Name);
        Check.Equal("classifies it as a mod", RootKind.Mod, root.Kind);
        Check.That("finds the events folder", root.HasEvents);
        Check.Equal("finds one event file", 1, root.EventFiles().Count);
        Check.Equal("finds the traits folder", 1, root.CommonFiles("traits").Count);
        Check.Equal("a folder that is not there is empty, not an error", 0, root.CommonFiles("nonexistent").Count);

        // A user who points the app at their Steam folder rather than at game/ should not be told
        // there is nothing there.
        string parent = Directory.GetParent(root.Path)!.FullName;
        Check.That("a path with no CK3 content resolves to nothing", GameRoot.Resolve(parent) is null);
        Check.That("a path that does not exist resolves to nothing",
            GameRoot.Resolve(Path.Combine(root.Path, "no", "such", "place")) is null);

        Check.Equal("makes paths relative for display",
            Path.Combine("events", "test_events.txt"),
            root.Relative(Path.Combine(root.Path, "events", "test_events.txt")));
    }
}
