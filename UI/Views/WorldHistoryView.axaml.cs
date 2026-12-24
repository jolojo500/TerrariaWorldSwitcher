using Avalonia.Controls;
using Avalonia.Interactivity;
using System;
using System.IO;
using System.Linq;
using TerrariaWorldSwitcher;
using UI.Models;

namespace UI.Views;

public partial class WorldHistoryView : UserControl
{
    private readonly MainWindow _mainWindow;
    private WorldInfo _world;

    public WorldHistoryView(MainWindow mainWindow, WorldInfo world)
    {
        InitializeComponent();
        _mainWindow = mainWindow;
        _world = world;

        TitleText.Text = $"📜 {world.Title}";
        Load();
    }

    private void Load()
    {
        var paths = AppServices.Paths;

        //who hosted, oldest first, the last one is whoever has the world now
        var hosts = WorldHistoryStore.Load(paths, _world.Edition, _world.Name).Hosts;

        HostsItemsControl.ItemsSource = hosts
            .Select((host, index) => new HostDisplayInfo
            {
                Name = host.Name,
                Since = Format.Date(host.Since),
                IsCurrent = index == hosts.Count - 1
            })
            .ToList();
        NoHostsText.IsVisible = hosts.Count == 0;

        //the zips kept in old_worlds for this world, newest first
        var archives = WorldArchiver.ListArchives(paths, _world.Edition, _world.Name);

        ArchivesItemsControl.ItemsSource = archives
            .Select(archive => new ArchiveDisplayInfo
            {
                Archive = archive,
                Label = archive.Created.ToString("yyyy-MM-dd HH:mm:ss"),
                Size = Format.Size(archive.SizeBytes)
            })
            .ToList();

        ArchiveHintText.Text = archives.Count == 0
            ? "Nothing saved yet. A version is saved every time you hand the world over, and before anything replaces it."
            : $"Restoring one replaces the world in your list. The current one is saved here first, so you can always go back. " +
              $"The last {WorldArchiver.MaxArchivesPerWorld} versions are kept.";
    }

    private void OnBackClicked(object? sender, RoutedEventArgs e)
    {
        _mainWindow.NavigateToWorldDetails(_world);
    }

    private void OnRestoreArchiveClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: ArchiveDisplayInfo item }) return;

        try
        {
            var result = WorldRestorer.RestoreFromArchive(AppServices.Paths, item.Archive.ZipPath, _world.Edition);

            _world = result.World;
            Load();

            NoticeText.Text = $"✅ Restored the version from {item.Label}. The version it replaced was saved in the list.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            NoticeText.Text = $"❌ Could not restore: {ex.Message}";
        }

        NoticeText.IsVisible = true;
    }
}
