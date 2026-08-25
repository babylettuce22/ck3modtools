using System.Windows.Forms;
using Ck3ModTools.UI;

namespace Ck3ModTools;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Spelled out rather than left to ApplicationConfiguration.Initialize(), which the SDK
        // generates from csproj properties. These three lines are exactly what it generates, and
        // having them here means the setting is visible where it is read and the project compiles
        // under a plain SDK too.
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // Per-monitor DPI: the graph is custom-painted, so a window dragged to a second screen with
        // a different scale would otherwise come out blurry rather than redrawn.
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        Application.Run(new MainForm());
    }
}
