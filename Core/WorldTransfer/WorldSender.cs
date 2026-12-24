using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace TerrariaWorldSwitcher;

public sealed class SendOptions
{
    public string SenderName { get; set; } = "";
    public int Port { get; set; } = TransferProtocol.DefaultPort;

    //Any = reachable from the network. The tests use Loopback so nothing is exposed.
    public IPAddress BindAddress { get; set; } = IPAddress.Any;

    //called once the listener is up, with the port it really got (useful when Port is 0)
    public Action<int>? OnListening { get; set; }
}

public sealed record SendResult(string ReceiverName, string ReceiverAddress, string ArchivePath, string DisabledPath);

public static class WorldSender
{
    //Hands a world over: waits for the receiver, sends, and ONLY once the receiver confirmed it has
    //the world installed, archives and disables the local copy.
    //Any failure before that confirmation leaves the local world exactly as it was.
    public static async Task<SendResult> SendAsync(
        AppPaths paths,
        WorldInfo world,
        SendOptions options,
        IProgress<TransferUpdate>? progress = null,
        CancellationToken ct = default)
    {
        string senderName = TransferProtocol.CleanName(options.SenderName);

        AppStateTracker.SetState(AppState.Sending);
        progress?.Report(new TransferUpdate(TransferStage.Preparing));

        string zipPath = WorldZipper.ZipWorld(paths, world);

        try
        {
            var history = WorldHistoryStore.Load(paths, world.Edition, world.Name);

            var offer = new OfferMessage
            {
                SenderName = senderName,
                WorldName = world.Name,
                DisplayName = world.Title,
                Edition = world.Edition,
                Size = new FileInfo(zipPath).Length,
                Sha256 = await HashFileAsync(zipPath, ct),
                Hosts = WorldHistoryStore.ChainEndingWith(history, senderName)
            };

            var (receiverName, receiverAddress) = await WaitAndServeAsync(zipPath, offer, options, progress, ct);

            //confirmed by the receiver, from here on the world lives there
            progress?.Report(new TransferUpdate(TransferStage.Finalizing, offer.Size, offer.Size, receiverName));

            history.Hosts = offer.Hosts;
            history.Hosts.Add(new HostRecord { Name = receiverName, Since = DateTimeOffset.Now });
            history.HandedTo = receiverName;
            history.HandedAt = DateTimeOffset.Now;
            WorldHistoryStore.Save(paths, world.Edition, world.Name, history);

            SettingsStore.RememberFriend(paths, receiverName, receiverAddress);

            AppStateTracker.SetState(AppState.Archiving);
            string archivePath = WorldArchiver.Archive(paths, zipPath, world.Edition, world.Name);

            AppStateTracker.SetState(AppState.Disabling);
            string disabledPath;
            try
            {
                disabledPath = WorldDisabler.Disable(paths, world);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                //the transfer itself worked, so say exactly what is left to do instead of a raw file error
                throw new TransferException(
                    $"{receiverName} received the world, but your copy could not be disabled " +
                    $"(is the game still open?). It is still in your world list: {ex.Message}", ex);
            }

            AppStateTracker.SetState(AppState.Done);
            progress?.Report(new TransferUpdate(TransferStage.Done, offer.Size, offer.Size, receiverName));

            return new SendResult(receiverName, receiverAddress, archivePath, disabledPath);
        }
        catch
        {
            AppStateTracker.SetState(ct.IsCancellationRequested ? AppState.Idle : AppState.Error);
            throw;
        }
        finally
        {
            //already moved to the archive on success, still in staging otherwise
            WorldZipper.TryDelete(zipPath);
        }
    }

    //Listens until one receiver got the whole world and confirmed it. A failed attempt (wrong program
    //on the port, connection dropped halfway...) is reported and we go back to waiting, so the friend
    //can simply retry without the host having to start over.
    private static async Task<(string Name, string Address)> WaitAndServeAsync(
        string zipPath,
        OfferMessage offer,
        SendOptions options,
        IProgress<TransferUpdate>? progress,
        CancellationToken ct)
    {
        var listener = new TcpListener(options.BindAddress, options.Port);

        try
        {
            listener.Start();
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            throw new TransferException(
                $"Port {options.Port} is already in use. If Terraria is still hosting a game, close it first.", ex);
        }
        catch (SocketException ex)
        {
            throw new TransferException($"Can't listen on port {options.Port}: {ex.Message}", ex);
        }

        try
        {
            options.OnListening?.Invoke(((IPEndPoint)listener.LocalEndpoint).Port);

            while (true)
            {
                progress?.Report(new TransferUpdate(TransferStage.WaitingForPeer, 0, offer.Size));

                using var client = await listener.AcceptTcpClientAsync(ct);

                try
                {
                    return await ServeAsync(client, zipPath, offer, progress, ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested &&
                    ex is IOException or SocketException or TransferException or OperationCanceledException)
                {
                    string reason = ex is TransferException
                        ? ex.Message
                        : ex is OperationCanceledException
                            ? "The other side stopped answering."
                            : "The connection was lost.";

                    progress?.Report(new TransferUpdate(TransferStage.AttemptFailed, 0, offer.Size, Message: reason));
                }
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task<(string Name, string Address)> ServeAsync(
        TcpClient client,
        string zipPath,
        OfferMessage offer,
        IProgress<TransferUpdate>? progress,
        CancellationToken ct)
    {
        client.NoDelay = true;
        var stream = client.GetStream();

        var remote = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
        string remoteAddress = (remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote).ToString();

        //1. who is this? Anything that doesn't open with our magic is not a receiver (port scanner, browser...)
        HelloMessage hello;
        using (var timeout = TransferProtocol.WithTimeout(ct, TransferProtocol.HandshakeTimeout))
        {
            byte[] magic = new byte[TransferProtocol.Magic.Length];
            await stream.ReadExactlyAsync(magic, timeout.Token);

            if (!magic.AsSpan().SequenceEqual(TransferProtocol.Magic))
                throw new TransferException($"Ignored a connection from {remoteAddress} that is not World Switcher.");

            hello = await TransferProtocol.ReadFrameAsync<HelloMessage>(stream, timeout.Token);

            if (hello.Protocol != TransferProtocol.Version)
            {
                const string mismatch = "Both sides need the same version of World Switcher.";
                await TransferProtocol.WriteFrameAsync(stream, new OfferMessage { Ok = false, Error = mismatch }, timeout.Token);
                throw new TransferException(mismatch);
            }
        }

        string receiverName = TransferProtocol.CleanName(hello.Name);
        progress?.Report(new TransferUpdate(TransferStage.PeerConnected, 0, offer.Size, receiverName));

        //2. what is coming
        using (var timeout = TransferProtocol.WithTimeout(ct, TransferProtocol.HandshakeTimeout))
            await TransferProtocol.WriteFrameAsync(stream, offer, timeout.Token);

        //3. the world itself
        await using (var file = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                         TransferProtocol.BufferSize, useAsync: true))
        using (var idle = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            byte[] buffer = new byte[TransferProtocol.BufferSize];
            long sent = 0;
            var sinceReport = Stopwatch.StartNew();
            int bytesRead;

            while ((bytesRead = await file.ReadAsync(buffer, ct)) > 0)
            {
                idle.CancelAfter(TransferProtocol.IdleTimeout); //restarts the countdown on every chunk
                await stream.WriteAsync(buffer.AsMemory(0, bytesRead), idle.Token);

                sent += bytesRead;

                if (sent == offer.Size || sinceReport.ElapsedMilliseconds >= 50)
                {
                    progress?.Report(new TransferUpdate(TransferStage.Transferring, sent, offer.Size, receiverName));
                    sinceReport.Restart();
                }
            }

            await stream.FlushAsync(ct);
        }

        //4. wait until the receiver says the world is installed on its side
        progress?.Report(new TransferUpdate(TransferStage.Verifying, offer.Size, offer.Size, receiverName));

        ReceiptMessage receipt;
        using (var timeout = TransferProtocol.WithTimeout(ct, TransferProtocol.ReceiptTimeout))
            receipt = await TransferProtocol.ReadFrameAsync<ReceiptMessage>(stream, timeout.Token);

        if (!receipt.Ok)
        {
            string detail = string.IsNullOrWhiteSpace(receipt.Error) ? "unknown error" : receipt.Error;
            throw new TransferException($"{receiverName} could not install the world: {detail}");
        }

        return (receiverName, remoteAddress);
    }

    public static async Task<string> HashFileAsync(string path, CancellationToken ct)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            TransferProtocol.BufferSize, useAsync: true);

        byte[] hash = await SHA256.HashDataAsync(file, ct);
        return Convert.ToHexString(hash);
    }
}
