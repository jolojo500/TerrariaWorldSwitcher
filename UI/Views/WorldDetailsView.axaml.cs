using Avalonia.Controls;
using Avalonia.Interactivity;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TerrariaWorldSwitcher;
using UI.Models;

namespace UI.Views;

public partial class WorldDetailsView : UserControl
{
    private readonly MainWindow _mainWindow;
    private readonly WorldInfo _world;

    //not null while a transfer is running
    private CancellationTokenSource? _cancel;
    private bool _transferred;

    public WorldDetailsView(MainWindow mainWindow, WorldInfo world)
    {
        InitializeComponent();
        _mainWindow = mainWindow;
        _world = world;

        WorldNameText.Text = $"🗺️ {world.Title}";
        WorldInfoText.Text = $"{world.Edition.Label()}  ·  {Format.Size(world.TotalBytes)}  ·  {world.Files.Count} files  ·  " +
                             $"modified {Format.Ago(world.LastModified)}";

        StatusText.Text = "Ready to transfer. Your friend becomes the host, and your copy is archived and " +
                          "disabled once they confirm they have the world.";

        ShowGameWarning();
    }

    //the transfer ends up here when it is done or failed, the test waits on it
    public Task? Transfer { get; private set; }

    private void OnBackClicked(object? sender, RoutedEventArgs e)
    {
        _mainWindow.NavigateToWorldList();
    }

    private void OnHistoryClicked(object? sender, RoutedEventArgs e)
    {
        _mainWindow.NavigateToWorldHistory(_world);
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        _cancel?.Cancel();
    }

    private void OnTransferHostClicked(object? sender, RoutedEventArgs e)
    {
        //after a successful transfer the same button brings back to the list
        if (_transferred)
        {
            _mainWindow.NavigateToWorldList();
            return;
        }

        if (_cancel != null) return;

        Transfer = RunTransferAsync();
    }

    private async Task RunTransferAsync()
    {
        var settings = AppServices.LoadSettings();
        var cancel = _cancel = new CancellationTokenSource();

        SetTransferring(true);
        ShowGameWarning();
        StatusText.Text = "Preparing world...";
        TransferProgress.Value = 0;
        ProgressText.Text = "";

        var options = new SendOptions
        {
            SenderName = settings.DisplayName,
            Port = settings.Port,
            BindAddress = AppServices.BindAddress
        };

        //Progress<T> brings the updates back on the ui thread (we must be on the ui thread to mess with ui)
        var progress = new Progress<TransferUpdate>(OnProgress);

        try
        {
            //Task.Run because zipping a big world takes a moment and must not freeze the window
            var result = await Task.Run(() =>
                WorldSender.SendAsync(AppServices.Paths, _world, options, progress, cancel.Token));

            //success
            _transferred = true;
            IpBox.IsVisible = false;
            TransferProgress.Value = 100;
            StatusText.Text = $"✅ {result.ReceiverName} is now hosting {_world.Title}!";
            ProgressText.Text = "Your copy was archived and disabled. It comes back when the world is sent back to you.";
            TransferButton.Content = "✅ Back to my worlds";
            HistoryButton.IsVisible = false;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Transfer cancelled. Your world was not touched.";
            IpBox.IsVisible = false;
            ProgressPanel.IsVisible = false;
        }
        catch (Exception ex) when (ex is TransferException or IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"❌ {ex.Message}";
            IpBox.IsVisible = false;
            ProgressPanel.IsVisible = false;
        }
        finally
        {
            _cancel = null;
            cancel.Dispose();
            SetTransferring(false);
        }
    }

    private void OnProgress(TransferUpdate update)
    {
        //a late update must not overwrite the final message
        if (_cancel == null) return;

        switch (update.Stage)
        {
            case TransferStage.WaitingForPeer:
                ShowAddresses();
                StatusText.Text = "Waiting for your friend to connect...";
                TransferProgress.Value = 0;
                break;

            case TransferStage.PeerConnected:
                StatusText.Text = $"{update.Peer} connected. Sending world...";
                ProgressText.Text = "";
                break;

            case TransferStage.Transferring:
                TransferProgress.Value = update.Percent;
                ProgressText.Text = $"{update.Percent}% ({Format.Size(update.Bytes)} / {Format.Size(update.Total)})";
                break;

            case TransferStage.Verifying:
                StatusText.Text = $"Waiting for {update.Peer} to confirm the world arrived...";
                break;

            case TransferStage.Finalizing:
                StatusText.Text = "Archiving and disabling your copy...";
                break;

            case TransferStage.AttemptFailed:
                //we are listening again, the friend can retry
                ProgressText.Text = $"Last attempt failed: {update.Message} Your world was not touched, they can try again.";
                break;
        }
    }

    private void ShowAddresses()
    {
        int port = AppServices.LoadSettings().Port;

        var addresses = NetworkInfo.GetLocalAddresses()
            .Select(a => new AddressDisplayInfo
            {
                Address = TransferProtocol.FormatAddress(a.Address, port),
                Adapter = a.Adapter
            })
            .ToList();

        AddressList.ItemsSource = addresses;
        NoAddressText.IsVisible = addresses.Count == 0;
        NetworkHintText.Text =
            "These work on the same network (home Wi-Fi, LAN) or over a shared VPN like Tailscale, ZeroTier or Radmin. " +
            $"Over the internet your friend needs your public IP, and your router must forward TCP port {port} to this computer.";

        IpBox.IsVisible = true;
        ProgressPanel.IsVisible = true;
    }

    private async void OnCopyAddressClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: AddressDisplayInfo address } button) return;

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return;

        await clipboard.SetTextAsync(address.Address);
        button.Content = "Copied";
    }

    private void SetTransferring(bool transferring)
    {
        //the two buttons share the same spot
        TransferButton.IsVisible = !transferring;
        CancelButton.IsVisible = transferring;
        BackButton.IsEnabled = !transferring;
        HistoryButton.IsEnabled = !transferring;
        _mainWindow.SetBusy(transferring);
    }

    private void ShowGameWarning()
    {
        var running = GameProcess.FindRunning();

        GameRunningWarning.IsVisible = running.Count > 0;
        GameRunningText.Text = $"⚠️ {string.Join(", ", running)} seems to be open. Save and exit the world first, " +
                               "otherwise your friend gets an older version.";
    }
}
