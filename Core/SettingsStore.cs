namespace TerrariaWorldSwitcher;

public static class SettingsStore
{
    public const int MaxFriends = 20;

    public static UserSettings Load(AppPaths paths)
    {
        var settings = JsonFiles.Read<UserSettings>(paths.SettingsFile) ?? new UserSettings();

        settings.Friends ??= new List<Friend>();

        //first start: the computer's user name is a decent guess, the user can change it in the app
        if (string.IsNullOrWhiteSpace(settings.DisplayName))
            settings.DisplayName = TransferProtocol.CleanName(Environment.UserName);

        if (settings.Port is < 1 or > 65535)
            settings.Port = TransferProtocol.DefaultPort;

        return settings;
    }

    public static void Save(AppPaths paths, UserSettings settings) =>
        JsonFiles.Write(paths.SettingsFile, settings);

    //Called after every successful transfer, on both sides
    public static void RememberFriend(AppPaths paths, string name, string address)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(address)) return;

        var settings = Load(paths);

        settings.Friends.RemoveAll(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
        settings.Friends.Insert(0, new Friend
        {
            Name = name,
            Address = address,
            LastUsed = DateTimeOffset.Now
        });

        if (settings.Friends.Count > MaxFriends)
            settings.Friends.RemoveRange(MaxFriends, settings.Friends.Count - MaxFriends);

        Save(paths, settings);
    }
}
