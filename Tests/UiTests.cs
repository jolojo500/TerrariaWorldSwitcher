using System.Net;
using System.Net.Sockets;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using UI;
using UI.Models;
using UI.Views;

[assembly: AvaloniaTestApplication(typeof(TerrariaWorldSwitcher.Tests.TestAppBuilder))]

namespace TerrariaWorldSwitcher.Tests;

public class TestAppBuilder
{
    //the real App with its real styles, drawn by Skia into memory instead of a window
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont();
}

//Drives the real windows. "me" is the machine the UI runs on, "friend" is the other player
//(played by the core directly). Transfers go over loopback only.
//Set TWS_SCREENSHOT_DIR to get a png of every screen.
public class UiTests : IDisposable
{
    private readonly TestMachine _me = new();
    private readonly TestMachine _friend = new();
    private readonly CancellationTokenSource _timeout = new(TimeSpan.FromSeconds(60));
    private readonly int _port = FreePort();

    public UiTests()
    {
        AppServices.Paths = _me.Paths;
        AppServices.BindAddress = IPAddress.Loopback;
        AppServices.UpdateSettings(s =>
        {
            s.DisplayName = "jolojo500";
            s.Port = _port;
        });
    }

    public void Dispose()
    {
        _me.Dispose();
        _friend.Dispose();
        _timeout.Dispose();
    }

    [AvaloniaFact]
    public void The_list_shows_the_worlds_of_the_selected_game()
    {
        _me.CreateWorld(GameEdition.TModLoader, "Calamity_Run", displayName: "Calamity Run", sizeBytes: 12_000_000);
        _me.CreateWorld(GameEdition.TModLoader, "Builders", displayName: "Builders Paradise", sizeBytes: 4_000_000);
        _me.CreateWorld(GameEdition.Vanilla, "Plain", displayName: "Plain Old World");

        var window = Show(new MainWindow());

        Assert.Equal(new[] { "Builders Paradise", "Calamity Run" }, Cards(window, "WorldsItemsControl").Select(c => c.Name));
        Assert.Equal("jolojo500", window.FindControl<TextBox>("NameInput")!.Text);
        Screenshot(window, "1-world-list-tmodloader");

        //switch to vanilla
        Click(window.FindControl<ToggleButton>("VanillaOption")!);

        Assert.Equal(new[] { "Plain Old World" }, Cards(window, "WorldsItemsControl").Select(c => c.Name));
        Assert.Equal(GameEdition.Vanilla, AppServices.LoadSettings().Edition); //remembered for next start
        Screenshot(window, "2-world-list-vanilla");
    }

    [AvaloniaFact]
    public void An_empty_folder_says_where_it_looked()
    {
        var window = Show(new MainWindow());
        var list = (WorldListView)window.FindControl<ContentControl>("PageContent")!.Content!;

        Assert.True(list.FindControl<Border>("EmptyPanel")!.IsVisible);
        Assert.Contains(_me.Paths.WorldsFor(GameEdition.TModLoader), list.FindControl<TextBlock>("EmptyText")!.Text);
        Screenshot(window, "3-world-list-empty");
    }

    [AvaloniaFact]
    public async Task Sending_a_world_from_the_app_hands_it_over()
    {
        var world = _me.CreateWorld(GameEdition.TModLoader, "Calamity_Run", displayName: "Calamity Run", sizeBytes: 6_000_000);
        var original = TestMachine.Snapshot(world);

        var window = Show(new MainWindow());
        window.NavigateToWorldDetails(world);

        var details = (WorldDetailsView)window.FindControl<ContentControl>("PageContent")!.Content!;
        Screenshot(window, "4-world-details");

        Click(details.FindControl<Button>("TransferButton")!);

        //the page shows the address to give to the friend, and the rest of the app is locked meanwhile
        await WaitUntil(() => details.FindControl<Border>("IpBox")!.IsVisible);
        Assert.True(details.FindControl<Button>("CancelButton")!.IsVisible);
        Assert.False(window.FindControl<Button>("ReceiveButton")!.IsEnabled);
        Screenshot(window, "5-waiting-for-friend");

        //the friend receives
        var received = await WorldReceiver.ReceiveAsync(
            _friend.Paths, $"127.0.0.1:{_port}", new ReceiveOptions { ReceiverName = "Bob" }, null, _timeout.Token);

        await details.Transfer!.WaitAsync(_timeout.Token);
        Dispatcher.UIThread.RunJobs();

        TestMachine.AssertSameContent(original, received.World);
        Assert.Contains("Bob is now hosting Calamity Run", details.FindControl<TextBlock>("StatusText")!.Text);
        Assert.True(window.FindControl<Button>("ReceiveButton")!.IsEnabled);
        Screenshot(window, "6-transfer-complete");

        //back on the list the world moved to "Handed over", and can be taken back
        Click(details.FindControl<Button>("TransferButton")!);

        Assert.Empty(Cards(window, "WorldsItemsControl"));
        var away = Assert.Single(Cards(window, "AwayItemsControl"));
        Assert.StartsWith("With Bob since", away.Status);
        Screenshot(window, "7-handed-over");

        var list = (WorldListView)window.FindControl<ContentControl>("PageContent")!.Content!;
        Click(list.GetVisualDescendantsOfType<Button>().Single(b => Equals(b.Content, "Restore my copy")));

        var restored = Assert.Single(Cards(window, "WorldsItemsControl"));
        Assert.Equal("Calamity Run", restored.Name);
        TestMachine.AssertSameContent(original, restored.World);
        Assert.Empty(Cards(window, "AwayItemsControl"));
        Assert.True(list.FindControl<TextBlock>("NoticeText")!.IsVisible);
    }

    [AvaloniaFact]
    public async Task Cancelling_a_send_leaves_the_world_alone()
    {
        var world = _me.CreateWorld(GameEdition.Vanilla, "Plain");
        AppServices.UpdateSettings(s => s.Edition = GameEdition.Vanilla);

        var window = Show(new MainWindow());
        window.NavigateToWorldDetails(world);
        var details = (WorldDetailsView)window.FindControl<ContentControl>("PageContent")!.Content!;

        Click(details.FindControl<Button>("TransferButton")!);
        await WaitUntil(() => details.FindControl<Border>("IpBox")!.IsVisible);

        Click(details.FindControl<Button>("CancelButton")!);
        await details.Transfer!.WaitAsync(_timeout.Token);

        Assert.Contains("cancelled", details.FindControl<TextBlock>("StatusText")!.Text);
        Assert.True(details.FindControl<Button>("TransferButton")!.IsVisible); //can start again
        Assert.False(details.FindControl<Button>("CancelButton")!.IsVisible);
        Assert.Single(WorldScanner.GetWorlds(_me.Paths, GameEdition.Vanilla));
        Assert.Empty(WorldRestorer.ListDisabled(_me.Paths, GameEdition.Vanilla));
    }

    [AvaloniaFact]
    public async Task Receiving_a_world_in_the_dialog_installs_it()
    {
        //a friend we already played with is hosting a vanilla world
        var theirs = _friend.CreateWorld(GameEdition.Vanilla, "Shared", displayName: "Shared Adventure", sizeBytes: 5_000_000);
        var original = TestMachine.Snapshot(theirs);
        SettingsStore.RememberFriend(_me.Paths, "Alice", $"127.0.0.1:{_port}");

        var listening = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var send = Task.Run(() => WorldSender.SendAsync(
            _friend.Paths,
            theirs,
            new SendOptions { SenderName = "Alice", Port = _port, BindAddress = IPAddress.Loopback, OnListening = listening.SetResult },
            null,
            _timeout.Token));
        await listening.Task.WaitAsync(_timeout.Token);

        var dialog = Show(new ReceiveWorldDialog());
        var friend = Assert.Single((IEnumerable<FriendDisplayInfo>)dialog.FindControl<ItemsControl>("FriendsItemsControl")!.ItemsSource!);
        Assert.Equal("Alice", friend.Name);
        Screenshot(dialog, "8-receive-dialog");

        //type the address and connect
        dialog.FindControl<TextBox>("IpInput")!.Text = friend.Address;
        Click(dialog.FindControl<Button>("ConnectButton")!);

        await dialog.Transfer!.WaitAsync(_timeout.Token);
        await send;
        Dispatcher.UIThread.RunJobs();

        Assert.Contains("Shared Adventure received from Alice", dialog.FindControl<TextBlock>("StatusText")!.Text);
        Assert.NotNull(dialog.ReceivedWorld);
        Assert.Equal(GameEdition.Vanilla, dialog.ReceivedWorld!.Edition);
        TestMachine.AssertSameContent(original, Assert.Single(WorldScanner.GetWorlds(_me.Paths, GameEdition.Vanilla)));
        Screenshot(dialog, "9-receive-complete");
    }

    [AvaloniaFact]
    public async Task A_host_that_is_not_there_shows_a_readable_error()
    {
        var dialog = Show(new ReceiveWorldDialog());

        dialog.FindControl<TextBox>("IpInput")!.Text = $"127.0.0.1:{_port}"; //nobody listens there
        Click(dialog.FindControl<Button>("ConnectButton")!);
        await dialog.Transfer!.WaitAsync(_timeout.Token);

        Assert.Contains("Couldn't reach", dialog.FindControl<TextBlock>("StatusText")!.Text);
        Assert.True(dialog.FindControl<Button>("ConnectButton")!.IsEnabled); //can try again
        Assert.Null(dialog.ReceivedWorld);
        Screenshot(dialog, "10-receive-error");
    }

    [AvaloniaFact]
    public async Task The_history_page_shows_the_rotation_and_restores_a_saved_version()
    {
        //Alice -> me -> Bob -> me, so there is a rotation and a saved version to look at
        var world = _friend.CreateWorld(GameEdition.TModLoader, "Base", displayName: "Base World", sizeBytes: 2_000_000);
        var mine = await Transfer(_friend, "Alice", world, _me, "jolojo500");

        var versionBeforeBob = TestMachine.Snapshot(mine);

        using var bob = new TestMachine();
        var atBob = await Transfer(_me, "jolojo500", mine, bob, "Bob");
        File.AppendAllText(Path.Combine(atBob.Directory, "Base.wld"), "Bob dug a hole");
        mine = await Transfer(bob, "Bob", WorldScanner.Find(bob.Paths, GameEdition.TModLoader, "Base")!, _me, "jolojo500");

        var window = Show(new MainWindow());
        window.NavigateToWorldHistory(mine);
        var history = (WorldHistoryView)window.FindControl<ContentControl>("PageContent")!.Content!;

        var hosts = ((IEnumerable<HostDisplayInfo>)history.FindControl<ItemsControl>("HostsItemsControl")!.ItemsSource!).ToList();
        Assert.Equal(new[] { "Alice", "jolojo500", "Bob", "jolojo500" }, hosts.Select(h => h.Name));
        Assert.True(hosts[^1].IsCurrent);

        var archives = ((IEnumerable<ArchiveDisplayInfo>)history.FindControl<ItemsControl>("ArchivesItemsControl")!.ItemsSource!).ToList();
        Assert.Single(archives); //the version I had before giving it to Bob
        Screenshot(window, "11-history");

        //bring that version back with the Restore button of its row
        var restore = history.GetVisualDescendantsOfType<Button>().Single(b => b.DataContext is ArchiveDisplayInfo);
        Click(restore);

        TestMachine.AssertSameContent(versionBeforeBob, WorldScanner.Find(_me.Paths, GameEdition.TModLoader, "Base")!);

        //and Bob's version was saved before being replaced
        archives = ((IEnumerable<ArchiveDisplayInfo>)history.FindControl<ItemsControl>("ArchivesItemsControl")!.ItemsSource!).ToList();
        Assert.Equal(2, archives.Count);
        Screenshot(window, "12-history-restored");
    }

    // ---------------------------------------------------------------- helpers

    private async Task<WorldInfo> Transfer(TestMachine from, string fromName, WorldInfo world, TestMachine to, string toName)
    {
        int port = FreePort();
        var listening = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        var send = Task.Run(() => WorldSender.SendAsync(
            from.Paths,
            world,
            new SendOptions { SenderName = fromName, Port = port, BindAddress = IPAddress.Loopback, OnListening = listening.SetResult },
            null,
            _timeout.Token));
        await listening.Task.WaitAsync(_timeout.Token);

        var received = await WorldReceiver.ReceiveAsync(
            to.Paths, $"127.0.0.1:{port}", new ReceiveOptions { ReceiverName = toName }, null, _timeout.Token);
        await send;

        return received.World;
    }

    private static T Show<T>(T window) where T : Window
    {
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static List<WorldDisplayInfo> Cards(MainWindow window, string itemsControlName)
    {
        var list = (WorldListView)window.FindControl<ContentControl>("PageContent")!.Content!;
        return ((IEnumerable<WorldDisplayInfo>)list.FindControl<ItemsControl>(itemsControlName)!.ItemsSource!).ToList();
    }

    private async Task WaitUntil(Func<bool> condition)
    {
        while (!condition())
            await Task.Delay(20, _timeout.Token);
    }

    //Always lays out and renders the window (so the rows of the lists exist and drawing is exercised),
    //and keeps the png only when TWS_SCREENSHOT_DIR is set. The tests must behave the same either way.
    private static void Screenshot(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();

        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);

        string? dir = Environment.GetEnvironmentVariable("TWS_SCREENSHOT_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return;

        Directory.CreateDirectory(dir);
        frame!.Save(Path.Combine(dir, name + ".png"));
    }

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }
}

internal static class VisualExtensions
{
    public static IEnumerable<T> GetVisualDescendantsOfType<T>(this Visual visual) where T : Visual =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(visual).OfType<T>();
}
