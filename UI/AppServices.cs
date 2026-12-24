using System;
using System.Net;
using TerrariaWorldSwitcher;

namespace UI;

//What every page needs from the core: where the files are and who the user is.
public static class AppServices
{
    //settable so the UI tests can point the app at a temporary folder
    public static AppPaths Paths { get; set; } = AppPaths.Default;

    //Any = friends on the network can connect. The UI tests use Loopback.
    public static IPAddress BindAddress { get; set; } = IPAddress.Any;

    //Always read from disk: the core also writes to the file (it remembers friends after a transfer)
    public static UserSettings LoadSettings() => SettingsStore.Load(Paths);

    public static void UpdateSettings(Action<UserSettings> change)
    {
        var settings = SettingsStore.Load(Paths);
        change(settings);
        SettingsStore.Save(Paths, settings);
    }
}
