using System.Diagnostics;

namespace TerrariaWorldSwitcher;

public static class GameProcess
{
    private static readonly string[] KnownNames =
    {
        "Terraria", "TerrariaServer", "tModLoader", "tModLoaderServer"
    };

    //Best effort: is the game open right now? If it is, the world on disk may be older than
    //what the player sees, so the UI warns before sending. tModLoader runs as "dotnet",
    //so we also look at window titles (which only works on Windows).
    public static List<string> FindRunning()
    {
        var found = new List<string>();

        try
        {
            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    try
                    {
                        string name = process.ProcessName;

                        if (KnownNames.Any(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)))
                        {
                            found.Add(name);
                            continue;
                        }

                        if (!string.Equals(name, "dotnet", StringComparison.OrdinalIgnoreCase)) continue;

                        string title = process.MainWindowTitle;
                        if (title.StartsWith("tModLoader", StringComparison.OrdinalIgnoreCase) ||
                            title.StartsWith("Terraria", StringComparison.OrdinalIgnoreCase))
                        {
                            found.Add("tModLoader");
                        }
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                    {
                        //process ended meanwhile or we are not allowed to look at it
                    }
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            //can't list processes on this system
        }

        return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
