using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using System.IO;
using System.Linq;
using TerrariaWorldSwitcher;

using UI.Models;

namespace UI.Views;

public partial class WorldListView : UserControl
{
    private readonly MainWindow _mainWindow;

    public WorldListView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;

        //adding click handler (once, LoadWorlds can run again after a restore)
        WorldsItemsControl.PointerPressed += OnWorldClicked;

        LoadWorlds();
    }

    private void LoadWorlds()
    {
        var paths = AppServices.Paths;
        var edition = _mainWindow.Edition;

        HeaderText.Text = $"🗺️ Your {edition.Label()} Worlds";

        //playable worlds
        var worlds = WorldScanner.GetWorlds(paths, edition);

        WorldsItemsControl.ItemsSource = worlds.Select(w => ToCard(w, ActiveStatus(w))).ToList();

        //worlds that were handed over and still have a local copy
        var away = WorldRestorer.ListDisabled(paths, edition);

        AwayItemsControl.ItemsSource = away.Select(w => ToCard(w, AwayStatus(w))).ToList();
        AwaySection.IsVisible = away.Count > 0;

        //nothing at all: say where we looked, the usual cause is being on the wrong game
        EmptyPanel.IsVisible = worlds.Count == 0;
        if (worlds.Count == 0)
        {
            var other = edition == GameEdition.Vanilla ? GameEdition.TModLoader : GameEdition.Vanilla;

            EmptyTitle.Text = $"No {edition.Label()} worlds here";
            EmptyText.Text = $"Looked in {paths.WorldsFor(edition)}\n" +
                             $"If your worlds are {other.Label()} worlds, switch at the top left. " +
                             "To get a world from a friend, use Receive World below.";
        }

        var running = GameProcess.FindRunning();
        GameRunningWarning.IsVisible = running.Count > 0;
        GameRunningText.Text = $"⚠️ {string.Join(", ", running)} seems to be open. Save and exit your world before " +
                               "transferring it, otherwise your friend gets an older version.";
    }

    private static WorldDisplayInfo ToCard(WorldInfo world, string status) => new()
    {
        World = world,
        Name = world.Title,
        FileName = world.Title == world.Name ? "" : world.Name,
        SizeFormatted = $"{Format.Size(world.TotalBytes)} ({world.Files.Count} files)",
        LastModified = $"Modified {Format.Ago(world.LastModified)}",
        Status = status
    };

    //who we got it from, when it came from someone
    private static string ActiveStatus(WorldInfo world)
    {
        var hosts = WorldHistoryStore.Load(AppServices.Paths, world.Edition, world.Name).Hosts;
        return hosts.Count >= 2 ? $"Received from {hosts[^2].Name}" : "";
    }

    private static string AwayStatus(WorldInfo world)
    {
        var history = WorldHistoryStore.Load(AppServices.Paths, world.Edition, world.Name);

        return history.HandedTo != null && history.HandedAt != null
            ? $"With {history.HandedTo} since {Format.Date(history.HandedAt.Value)}"
            : "Disabled on this computer";
    }

    private void OnWorldClicked(object? sender, PointerPressedEventArgs e)
    {
        //finding out which world was clicked
        if (e.Source is Control control && control.DataContext is WorldDisplayInfo card)
        {
            //go to detail page
            _mainWindow.NavigateToWorldDetails(card.World);
        }
    }

    private void OnRestoreClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: WorldDisplayInfo card }) return;

        try
        {
            var result = WorldRestorer.RestoreDisabledWorld(AppServices.Paths, card.World.Edition, card.World.Name);

            LoadWorlds();

            NoticeText.Text = result.BackupOfReplaced == null
                ? $"✅ {result.World.Title} is back in your world list."
                : $"✅ {result.World.Title} is back. The version that was in your list was saved first, you find it in the world's history.";
            NoticeText.IsVisible = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NoticeText.Text = $"❌ Could not restore: {ex.Message}";
            NoticeText.IsVisible = true;
        }
    }
}
