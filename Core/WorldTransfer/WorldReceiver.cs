using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace TerrariaWorldSwitcher;

public sealed class ReceiveOptions
{
    public string ReceiverName { get; set; } = "";

    //used when the address has no ":port"
    public int DefaultPort { get; set; } = TransferProtocol.DefaultPort;
}

//HostConfirmed false = the world is installed here but the host never got our confirmation,
//so it still has its copy enabled.
public sealed record ReceiveResult(WorldInfo World, string SenderName, string? BackupOfReplaced, bool HostConfirmed);

public static class WorldReceiver
{
    //Connects to a host, downloads the world, checks it, installs it into the right Worlds folder
    //(vanilla or tModLoader, as said by the host) and tells the host it can let go of its copy.
    public static async Task<ReceiveResult> ReceiveAsync(
        AppPaths paths,
        string address,
        ReceiveOptions options,
        IProgress<TransferUpdate>? progress = null,
        CancellationToken ct = default)
    {
        var (host, port) = TransferProtocol.ParseAddress(address, options.DefaultPort);
        string receiverName = TransferProtocol.CleanName(options.ReceiverName);

        AppStateTracker.SetState(AppState.Receiving);

        Directory.CreateDirectory(paths.Staging);
        string receivedZipPath = Path.Combine(
            paths.Staging,
            $"received_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}.zip"
        );

        try
        {
            progress?.Report(new TransferUpdate(TransferStage.Connecting, Peer: host));

            using var client = new TcpClient { NoDelay = true };
            await ConnectAsync(client, host, port, ct);

            var stream = client.GetStream();

            try
            {
                //1. say who we are, 2. learn what is coming
                OfferMessage offer;
                using (var timeout = TransferProtocol.WithTimeout(ct, TransferProtocol.HandshakeTimeout))
                {
                    await stream.WriteAsync(TransferProtocol.Magic.ToArray(), timeout.Token);
                    await TransferProtocol.WriteFrameAsync(
                        stream,
                        new HelloMessage { Protocol = TransferProtocol.Version, Name = receiverName },
                        timeout.Token);

                    offer = await TransferProtocol.ReadFrameAsync<OfferMessage>(stream, timeout.Token);
                }

                if (!offer.Ok)
                    throw new TransferException(offer.Error ?? "The host refused the transfer.");
                if (offer.Size <= 0 || offer.Size > WorldInstaller.MaxTotalBytes)
                    throw new TransferException("The host announced a world with an impossible size.");

                string senderName = TransferProtocol.CleanName(offer.SenderName);
                progress?.Report(new TransferUpdate(TransferStage.PeerConnected, 0, offer.Size, senderName));

                //3. the world itself
                string actualHash = await DownloadAsync(stream, receivedZipPath, offer.Size, senderName, progress, ct);

                progress?.Report(new TransferUpdate(TransferStage.Verifying, offer.Size, offer.Size, senderName));

                if (!string.Equals(actualHash, offer.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    const string corrupted = "The world arrived damaged (checksum mismatch). Nothing was changed, try again.";
                    await TrySendReceiptAsync(stream, new ReceiptMessage { Ok = false, Error = corrupted }, ct);
                    throw new TransferException(corrupted);
                }

                //4. install, and only then tell the host
                progress?.Report(new TransferUpdate(TransferStage.Installing, offer.Size, offer.Size, senderName));

                InstallResult installed;
                try
                {
                    installed = WorldInstaller.Install(paths, receivedZipPath, offer.Edition);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    await TrySendReceiptAsync(stream, new ReceiptMessage { Ok = false, Error = ex.Message }, ct);
                    throw new TransferException($"The world could not be installed: {ex.Message}", ex);
                }

                //if this world was ours before and is coming back, the copy we kept meanwhile is outdated
                WorldDisabler.RemoveDisabledCopy(paths, offer.Edition, installed.World.Name);

                //we hold the world now: extend the rotation log with ourselves
                var history = new WorldHistory { Hosts = WorldHistoryStore.Sanitize(offer.Hosts) };
                history.Hosts.Add(new HostRecord { Name = receiverName, Since = DateTimeOffset.Now });
                WorldHistoryStore.Save(paths, offer.Edition, installed.World.Name, history);

                SettingsStore.RememberFriend(paths, senderName, TransferProtocol.FormatAddress(host, port));

                bool hostConfirmed = await TrySendReceiptAsync(stream, new ReceiptMessage { Ok = true }, ct);

                AppStateTracker.SetState(AppState.Done);
                progress?.Report(new TransferUpdate(TransferStage.Done, offer.Size, offer.Size, senderName));

                return new ReceiveResult(installed.World, senderName, installed.BackupOfReplaced, hostConfirmed);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TransferException("The host stopped answering.");
            }
            catch (IOException ex)
            {
                throw new TransferException("The connection to the host was lost before the world arrived. Nothing was changed.", ex);
            }
        }
        catch
        {
            AppStateTracker.SetState(ct.IsCancellationRequested ? AppState.Idle : AppState.Error);
            throw;
        }
        finally
        {
            WorldZipper.TryDelete(receivedZipPath);
        }
    }

    private static async Task ConnectAsync(TcpClient client, string host, int port, CancellationToken ct)
    {
        string hint = $"Couldn't reach {host} on port {port}. Check the address, that the host is waiting " +
                      "on the transfer screen, and that their firewall or router lets the port through.";

        try
        {
            using var timeout = TransferProtocol.WithTimeout(ct, TransferProtocol.ConnectTimeout);
            await client.ConnectAsync(host, port, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TransferException(hint);
        }
        catch (SocketException ex)
        {
            throw new TransferException(hint, ex);
        }
    }

    //Writes the stream to disk and returns its SHA-256. Ending early is an error:
    //the old loop just stopped and treated half a zip as a success.
    private static async Task<string> DownloadAsync(
        NetworkStream stream,
        string zipPath,
        long totalBytes,
        string senderName,
        IProgress<TransferUpdate>? progress,
        CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);

        await using var file = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            TransferProtocol.BufferSize, useAsync: true);

        byte[] buffer = new byte[TransferProtocol.BufferSize];
        long received = 0;
        var sinceReport = Stopwatch.StartNew();

        while (received < totalBytes)
        {
            int wanted = (int)Math.Min(buffer.Length, totalBytes - received);

            idle.CancelAfter(TransferProtocol.IdleTimeout); //restarts the countdown on every chunk
            int bytesRead = await stream.ReadAsync(buffer.AsMemory(0, wanted), idle.Token);

            if (bytesRead == 0)
                throw new EndOfStreamException("The host closed the connection in the middle of the transfer.");

            hash.AppendData(buffer, 0, bytesRead);
            await file.WriteAsync(buffer.AsMemory(0, bytesRead), ct);

            received += bytesRead;

            if (received == totalBytes || sinceReport.ElapsedMilliseconds >= 50)
            {
                progress?.Report(new TransferUpdate(TransferStage.Transferring, received, totalBytes, senderName));
                sinceReport.Restart();
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    //false when the host can't be told anymore. Never throws: at this point our side is already decided.
    private static async Task<bool> TrySendReceiptAsync(NetworkStream stream, ReceiptMessage receipt, CancellationToken ct)
    {
        try
        {
            using var timeout = TransferProtocol.WithTimeout(ct, TransferProtocol.HandshakeTimeout);
            await TransferProtocol.WriteFrameAsync(stream, receipt, timeout.Token);
            return true;
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            return false;
        }
    }
}
