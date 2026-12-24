using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TerrariaWorldSwitcher;
using UI.Models;

namespace UI.Views;

public partial class ReceiveWorldDialog : Window
{
    //not null while a transfer is running
    private CancellationTokenSource? _cancel;

    //set once a world arrived, the main window uses it to show the right list
    public WorldInfo? ReceivedWorld { get; private set; }

    //the transfer ends up here when it is done or failed, the test waits on it
    public Task? Transfer { get; private set; }

    public ReceiveWorldDialog()
    {
        InitializeComponent();

        var friends = AppServices.LoadSettings().Friends
            .Select(f => new FriendDisplayInfo { Name = f.Name, Address = f.Address })
            .ToList();

        FriendsItemsControl.ItemsSource = friends;
        FriendsPanel.IsVisible = friends.Count > 0;
        if (friends.Count > 0) AddressLabel.Text = "Or enter a host address";

        //closing the window in the middle of a download stops it cleanly
        Closing += (_, _) => _cancel?.Cancel();
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        if (_cancel != null)
            _cancel.Cancel(); //the transfer notices, cleans up and gives the dialog back
        else
            Close();
    }

    private void OnFriendClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: FriendDisplayInfo friend }) return;

        IpInput.Text = friend.Address;
        Connect();
    }

    private void OnAddressKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Connect();
    }

    private void OnConnectClicked(object? sender, RoutedEventArgs e)
    {
        //after a successful transfer the same button closes the dialog
        if (ReceivedWorld != null)
        {
            Close();
            return;
        }

        Connect();
    }

    private void Connect()
    {
        if (_cancel != null || ReceivedWorld != null) return;

        var address = IpInput.Text?.Trim();

        if (string.IsNullOrEmpty(address))
        {
            StatusText.Text = "❌ Please enter the host's address";
            return;
        }

        Transfer = RunTransferAsync(address);
    }

    private async Task RunTransferAsync(string address)
    {
        var settings = AppServices.LoadSettings();
        var cancel = _cancel = new CancellationTokenSource();

        SetReceiving(true);
        StatusText.Text = $"Connecting to {address}...";
        ReceiveProgress.Value = 0;
        ProgressText.Text = "";
        ProgressPanel.IsVisible = true;

        var options = new ReceiveOptions
        {
            ReceiverName = settings.DisplayName,
            DefaultPort = settings.Port
        };

        //Progress<T> brings the updates back on the ui thread
        var progress = new Progress<TransferUpdate>(OnProgress);

        try
        {
            //Task.Run because extracting a big world takes a moment and must not freeze the window
            var result = await Task.Run(() =>
                WorldReceiver.ReceiveAsync(AppServices.Paths, address, options, progress, cancel.Token));

            //success
            ReceivedWorld = result.World;
            ReceiveProgress.Value = 100;
            StatusText.Text = $"✅ {result.World.Title} received from {result.SenderName}!";

            string details = $"You are now the host. It is in your {result.World.Edition.Label()} worlds, ready to play.";

            if (result.BackupOfReplaced != null)
                details += " You already had a world with that name: it was saved first, you find it in the world's history.";

            if (!result.HostConfirmed)
                details += $" ⚠️ {result.SenderName} did not get the confirmation, so their copy is still enabled. " +
                           "Tell them, or simply receive again.";

            ProgressText.Text = details;
            ConnectButton.Content = "✅ Done";
            CancelButton.IsVisible = false;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Cancelled. Nothing was changed.";
            ProgressPanel.IsVisible = false;
        }
        catch (Exception ex) when (ex is TransferException or IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"❌ {ex.Message}";
            ProgressPanel.IsVisible = false;
        }
        finally
        {
            _cancel = null;
            cancel.Dispose();
            SetReceiving(false);
        }
    }

    private void OnProgress(TransferUpdate update)
    {
        //a late update must not overwrite the final message
        if (_cancel == null) return;

        switch (update.Stage)
        {
            case TransferStage.PeerConnected:
                StatusText.Text = $"Connected to {update.Peer}. Receiving world...";
                break;

            case TransferStage.Transferring:
                ReceiveProgress.Value = update.Percent;
                ProgressText.Text = $"{update.Percent}% ({Format.Size(update.Bytes)} / {Format.Size(update.Total)})";
                break;

            case TransferStage.Verifying:
                StatusText.Text = "Checking the world arrived intact...";
                break;

            case TransferStage.Installing:
                StatusText.Text = "Installing world...";
                break;
        }
    }

    private void SetReceiving(bool receiving)
    {
        ConnectButton.IsEnabled = !receiving;
        IpInput.IsEnabled = !receiving && ReceivedWorld == null;
        FriendsPanel.IsEnabled = !receiving && ReceivedWorld == null;
    }
}
