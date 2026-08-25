namespace Ck3ModTools.Tests;

/// <summary>
/// The whole test harness.
///
/// A console runner rather than a test framework, deliberately. These checks read a fixture mod off
/// disk and assert on what comes back, so they need no fixtures-in-attributes, no discovery and no
/// parallelism; what they do need is to run with one command on a machine that may have nothing
/// installed but the SDK. Adding xunit would buy a nicer runner and cost a package restore.
/// </summary>
internal static class Check
{
    private static int _failures;
    private static int _total;

    public static int Failures => _failures;
    public static int Total => _total;

    public static void Section(string name)
    {
        Console.WriteLine();
        Console.WriteLine($"── {name} " + new string('─', Math.Max(0, 60 - name.Length)));
    }

    /// <summary>
    /// One assertion. <paramref name="detail"/> is printed either way — on a pass it documents what
    /// the value actually was, which is what makes a passing run worth reading.
    /// </summary>
    public static void That(string what, bool ok, string? detail = null)
    {
        _total++;
        if (!ok) _failures++;

        string mark = ok ? "  ok  " : " FAIL ";
        Console.WriteLine($"{mark} {what}{(detail is null ? "" : $"   → {detail}")}");
    }

    public static void Equal<T>(string what, T expected, T actual) =>
        That(what, EqualityComparer<T>.Default.Equals(expected, actual),
            EqualityComparer<T>.Default.Equals(expected, actual) ? $"{actual}" : $"expected {expected}, got {actual}");

    public static void Throws<T>(string what, Action action) where T : Exception
    {
        try
        {
            action();
            That(what, false, "did not throw");
        }
        catch (T)
        {
            That(what, true);
        }
        catch (Exception ex)
        {
            That(what, false, $"threw {ex.GetType().Name} instead of {typeof(T).Name}");
        }
    }
}
