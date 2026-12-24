using System.Net;
using System.Net.Sockets;
using System.Text;

namespace TerrariaWorldSwitcher.Tests;

//Two pretend machines exchanging worlds for real over TCP, on the loopback interface only
//(127.0.0.1 and a random free port, nothing is reachable from the network).
public class TransferTests : IDisposable
{
    private readonly TestMachine _alice = new();
    private readonly TestMachine _bob = new();
    private readonly CancellationTokenSource _timeout = new(TimeSpan.FromSeconds(60));

    public void Dispose()
    {
        _alice.Dispose();
        _bob.Dispose();
        _timeout.Dispose();
    }

    [Fact]
    public async Task A_tModLoader_world_moves_from_one_machine_to_the_other()
    {
        var world = _alice.CreateWorld(GameEdition.TModLoader, "Base_World", displayName: "Base World", sizeBytes: 3_000_000);
        var original = TestMachine.Snapshot(world);

        var (send, port) = await StartSending(_alice, world, "Alice");
        var received = await Receive(_bob, port, "Bob");
        var sent = await send;

        //Bob has the exact same files, in his tModLoader folder
        Assert.Equal("Alice", received.SenderName);
        Assert.True(received.HostConfirmed);
        Assert.Null(received.BackupOfReplaced);
        Assert.Equal("Base World", received.World.DisplayName);
        Assert.Equal(_bob.Paths.WorldsFor(GameEdition.TModLoader), received.World.Directory);
        TestMachine.AssertSameContent(original, received.World);

        //Alice can't play it anymore, but lost nothing: disabled copy + archive
        Assert.Equal("Bob", sent.ReceiverName);
        Assert.Empty(WorldScanner.GetWorlds(_alice.Paths, GameEdition.TModLoader));
        TestMachine.AssertSameContent(original, Assert.Single(WorldRestorer.ListDisabled(_alice.Paths, GameEdition.TModLoader)));
        Assert.True(File.Exists(sent.ArchivePath));
        Assert.Single(WorldArchiver.ListArchives(_alice.Paths, GameEdition.TModLoader));

        //both know the rotation, and Alice knows who has the world
        var aliceHistory = WorldHistoryStore.Load(_alice.Paths, GameEdition.TModLoader, "Base_World");
        var bobHistory = WorldHistoryStore.Load(_bob.Paths, GameEdition.TModLoader, "Base_World");
        Assert.Equal(new[] { "Alice", "Bob" }, aliceHistory.Hosts.Select(h => h.Name));
        Assert.Equal(new[] { "Alice", "Bob" }, bobHistory.Hosts.Select(h => h.Name));
        Assert.Equal("Bob", aliceHistory.HandedTo);
        Assert.Null(bobHistory.HandedTo);

        //and each remembers the other for next time
        Assert.Equal("Bob", Assert.Single(SettingsStore.Load(_alice.Paths).Friends).Name);
        var alice = Assert.Single(SettingsStore.Load(_bob.Paths).Friends);
        Assert.Equal("Alice", alice.Name);
        Assert.Equal($"127.0.0.1:{port}", alice.Address);

        //no leftovers
        Assert.Empty(Directory.GetFiles(_alice.Paths.Staging));
        Assert.Empty(Directory.GetFiles(_bob.Paths.Staging));
    }

    [Fact]
    public async Task A_vanilla_world_lands_in_the_vanilla_folder()
    {
        var world = _alice.CreateWorld(GameEdition.Vanilla, "Plain");
        var original = TestMachine.Snapshot(world);

        var (send, port) = await StartSending(_alice, world, "Alice");
        var received = await Receive(_bob, port, "Bob");
        await send;

        Assert.Equal(GameEdition.Vanilla, received.World.Edition);
        Assert.Equal(_bob.Paths.WorldsFor(GameEdition.Vanilla), received.World.Directory);
        Assert.Equal(2, received.World.Files.Count); //.wld and .wld.bak, no .twld
        TestMachine.AssertSameContent(original, received.World);
        Assert.Empty(WorldScanner.GetWorlds(_bob.Paths, GameEdition.TModLoader));
    }

    [Fact]
    public async Task The_rotation_continues_when_the_world_comes_back()
    {
        var world = _alice.CreateWorld(GameEdition.TModLoader, "Base");

        //Alice -> Bob
        var (send1, port1) = await StartSending(_alice, world, "Alice");
        var atBob = await Receive(_bob, port1, "Bob");
        await send1;

        //Bob plays: the world changes
        File.AppendAllText(Path.Combine(atBob.World.Directory, "Base.wld"), "Bob built a castle");
        var played = TestMachine.Snapshot(atBob.World);

        //Bob -> Alice
        var (send2, port2) = await StartSending(_bob, WorldScanner.Find(_bob.Paths, GameEdition.TModLoader, "Base")!, "Bob");
        var atAlice = await Receive(_alice, port2, "Alice");
        await send2;

        //Alice has Bob's version, playable, and is no longer marked as having handed it away
        TestMachine.AssertSameContent(played, atAlice.World);

        var history = WorldHistoryStore.Load(_alice.Paths, GameEdition.TModLoader, "Base");
        Assert.Equal(new[] { "Alice", "Bob", "Alice" }, history.Hosts.Select(h => h.Name));
        Assert.Null(history.HandedTo);

        //her outdated copy from before is gone from the disabled list (its zip is still in the archive)
        Assert.Empty(WorldRestorer.ListDisabled(_alice.Paths, GameEdition.TModLoader));
        Assert.Single(WorldArchiver.ListArchives(_alice.Paths, GameEdition.TModLoader));

        Assert.Equal("Alice", WorldHistoryStore.Load(_bob.Paths, GameEdition.TModLoader, "Base").HandedTo);
    }

    [Fact]
    public async Task A_world_already_on_the_receiver_is_archived_not_overwritten()
    {
        var incoming = _alice.CreateWorld(GameEdition.Vanilla, "Base", seed: 1);
        var incomingContent = TestMachine.Snapshot(incoming);

        var existing = _bob.CreateWorld(GameEdition.Vanilla, "Base", seed: 2);
        var existingContent = TestMachine.Snapshot(existing);

        var (send, port) = await StartSending(_alice, incoming, "Alice");
        var received = await Receive(_bob, port, "Bob");
        await send;

        TestMachine.AssertSameContent(incomingContent, received.World);

        Assert.NotNull(received.BackupOfReplaced);
        var restored = WorldRestorer.RestoreFromArchive(_bob.Paths, received.BackupOfReplaced!, GameEdition.Vanilla);
        TestMachine.AssertSameContent(existingContent, restored.World);
    }

    [Fact]
    public async Task The_sender_keeps_its_world_when_the_receiver_drops_out_and_a_retry_works()
    {
        var world = _alice.CreateWorld(GameEdition.TModLoader, "Base", sizeBytes: 4_000_000);
        var original = TestMachine.Snapshot(world);

        var updates = new List<TransferUpdate>();
        var (send, port) = await StartSending(_alice, world, "Alice", updates);

        //a receiver that says hello, reads a bit of the world and disappears
        using (var flaky = new TcpClient())
        {
            await flaky.ConnectAsync(IPAddress.Loopback, port, _timeout.Token);
            var stream = flaky.GetStream();

            await stream.WriteAsync(TransferProtocol.Magic.ToArray(), _timeout.Token);
            await TransferProtocol.WriteFrameAsync(stream, new HelloMessage { Protocol = TransferProtocol.Version, Name = "Flaky" }, _timeout.Token);
            await TransferProtocol.ReadFrameAsync<OfferMessage>(stream, _timeout.Token);
            await stream.ReadExactlyAsync(new byte[100_000], _timeout.Token);

            flaky.Client.LingerState = new LingerOption(true, 0); //hard reset, like a crash or a pulled cable
        }

        await WaitUntil(() => { lock (updates) return updates.Any(u => u.Stage == TransferStage.AttemptFailed); });

        //nothing happened to the world
        Assert.False(send.IsCompleted);
        TestMachine.AssertSameContent(original, Assert.Single(WorldScanner.GetWorlds(_alice.Paths, GameEdition.TModLoader)));

        //and the friend can simply try again
        var received = await Receive(_bob, port, "Bob");
        var sent = await send;

        Assert.Equal("Bob", sent.ReceiverName);
        TestMachine.AssertSameContent(original, received.World);
    }

    [Fact]
    public async Task Connections_that_are_not_World_Switcher_are_ignored()
    {
        var world = _alice.CreateWorld(GameEdition.Vanilla, "Base");
        var updates = new List<TransferUpdate>();
        var (send, port) = await StartSending(_alice, world, "Alice", updates);

        //a browser, a port scanner, a Terraria client...
        using (var stranger = new TcpClient())
        {
            await stranger.ConnectAsync(IPAddress.Loopback, port, _timeout.Token);
            await stranger.GetStream().WriteAsync(Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\n\r\n"), _timeout.Token);

            //it gets nothing back: the connection is just closed
            int read = await ReadIgnoringReset(stranger.GetStream());
            Assert.Equal(0, read);
        }

        await WaitUntil(() => { lock (updates) return updates.Any(u => u.Stage == TransferStage.AttemptFailed); });
        Assert.Single(WorldScanner.GetWorlds(_alice.Paths, GameEdition.Vanilla));

        //a receiver with another protocol version is told why
        using (var outdated = new TcpClient())
        {
            await outdated.ConnectAsync(IPAddress.Loopback, port, _timeout.Token);
            var stream = outdated.GetStream();

            await stream.WriteAsync(TransferProtocol.Magic.ToArray(), _timeout.Token);
            await TransferProtocol.WriteFrameAsync(stream, new HelloMessage { Protocol = 999, Name = "Old" }, _timeout.Token);

            var offer = await TransferProtocol.ReadFrameAsync<OfferMessage>(stream, _timeout.Token);
            Assert.False(offer.Ok);
            Assert.Contains("same version", offer.Error);
        }

        //the real friend still gets the world
        var received = await Receive(_bob, port, "Bob");
        await send;

        Assert.Equal("Base", received.World.Name);
    }

    [Fact]
    public async Task Cancelling_while_waiting_changes_nothing_and_frees_the_port()
    {
        var world = _alice.CreateWorld(GameEdition.TModLoader, "Base");
        var original = TestMachine.Snapshot(world);

        using var cancel = new CancellationTokenSource();
        var (send, port) = await StartSending(_alice, world, "Alice", cancel: cancel.Token);

        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => send);

        TestMachine.AssertSameContent(original, Assert.Single(WorldScanner.GetWorlds(_alice.Paths, GameEdition.TModLoader)));
        Assert.Empty(WorldRestorer.ListDisabled(_alice.Paths, GameEdition.TModLoader));
        Assert.Empty(WorldArchiver.ListArchives(_alice.Paths, GameEdition.TModLoader));
        Assert.Empty(Directory.GetFiles(_alice.Paths.Staging));

        //the same port can be used again right away
        var again = new SendOptions { SenderName = "Alice", Port = port, BindAddress = IPAddress.Loopback };
        var listening = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        again.OnListening = listening.SetResult;

        var secondSend = WorldSender.SendAsync(_alice.Paths, world, again, null, _timeout.Token);
        Assert.Equal(port, await listening.Task.WaitAsync(_timeout.Token));

        await Receive(_bob, port, "Bob");
        await secondSend;
    }

    [Fact]
    public async Task A_port_that_is_taken_gives_a_readable_error()
    {
        var world = _alice.CreateWorld(GameEdition.Vanilla, "Base");

        var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Start();

        try
        {
            int port = ((IPEndPoint)blocker.LocalEndpoint).Port;
            var options = new SendOptions { SenderName = "Alice", Port = port, BindAddress = IPAddress.Loopback };

            var error = await Assert.ThrowsAsync<TransferException>(() =>
                WorldSender.SendAsync(_alice.Paths, world, options, null, _timeout.Token));

            Assert.Contains("already in use", error.Message);
            Assert.Single(WorldScanner.GetWorlds(_alice.Paths, GameEdition.Vanilla));
        }
        finally
        {
            blocker.Stop();
        }
    }

    [Fact]
    public async Task Nobody_listening_gives_a_readable_error()
    {
        //grab a free port and close it again, so nothing answers there
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var error = await Assert.ThrowsAsync<TransferException>(() => Receive(_bob, port, "Bob"));

        Assert.Contains("Couldn't reach", error.Message);
        Assert.Empty(WorldScanner.GetWorlds(_bob.Paths, GameEdition.TModLoader));
    }

    [Fact]
    public async Task A_download_that_stops_halfway_installs_nothing()
    {
        var existing = _bob.CreateWorld(GameEdition.Vanilla, "Base");
        var existingContent = TestMachine.Snapshot(existing);

        //a host that announces 1 MB, sends a quarter of it and dies
        using var host = new FakeHost(async stream =>
        {
            await TransferProtocol.WriteFrameAsync(stream, Offer(size: 1_000_000, sha256: new string('0', 64)), _timeout.Token);
            await stream.WriteAsync(new byte[250_000], _timeout.Token);
        });

        var error = await Assert.ThrowsAsync<TransferException>(() => Receive(_bob, host.Port, "Bob"));

        Assert.Contains("Nothing was changed", error.Message);
        TestMachine.AssertSameContent(existingContent, Assert.Single(WorldScanner.GetWorlds(_bob.Paths, GameEdition.Vanilla)));
        Assert.Empty(Directory.GetFiles(_bob.Paths.Staging));
    }

    [Fact]
    public async Task A_download_with_the_wrong_checksum_installs_nothing_and_tells_the_host()
    {
        var existing = _bob.CreateWorld(GameEdition.Vanilla, "Base");
        var existingContent = TestMachine.Snapshot(existing);

        var receipt = new TaskCompletionSource<ReceiptMessage>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var host = new FakeHost(async stream =>
        {
            byte[] payload = new byte[50_000]; //what arrives is not what was announced
            await TransferProtocol.WriteFrameAsync(stream, Offer(size: payload.Length, sha256: new string('A', 64)), _timeout.Token);
            await stream.WriteAsync(payload, _timeout.Token);

            receipt.SetResult(await TransferProtocol.ReadFrameAsync<ReceiptMessage>(stream, _timeout.Token));
        });

        var error = await Assert.ThrowsAsync<TransferException>(() => Receive(_bob, host.Port, "Bob"));

        Assert.Contains("checksum", error.Message);
        Assert.False((await receipt.Task.WaitAsync(_timeout.Token)).Ok);
        TestMachine.AssertSameContent(existingContent, Assert.Single(WorldScanner.GetWorlds(_bob.Paths, GameEdition.Vanilla)));
    }

    // ---------------------------------------------------------------- helpers

    //Starts a sender on a random loopback port and returns once it is listening
    private async Task<(Task<SendResult> Send, int Port)> StartSending(
        TestMachine machine,
        WorldInfo world,
        string name,
        List<TransferUpdate>? updates = null,
        CancellationToken? cancel = null)
    {
        var listening = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        var options = new SendOptions
        {
            SenderName = name,
            Port = 0,
            BindAddress = IPAddress.Loopback,
            OnListening = listening.SetResult
        };

        var progress = updates == null ? null : new ListProgress(updates);
        var send = Task.Run(() => WorldSender.SendAsync(machine.Paths, world, options, progress, cancel ?? _timeout.Token));

        //if the sender dies before listening, surface its error instead of hanging
        var first = await Task.WhenAny(send, listening.Task.WaitAsync(_timeout.Token));
        if (first == send) await send;

        return (send, await listening.Task);
    }

    private Task<ReceiveResult> Receive(TestMachine machine, int port, string name) =>
        WorldReceiver.ReceiveAsync(
            machine.Paths,
            $"127.0.0.1:{port}",
            new ReceiveOptions { ReceiverName = name },
            null,
            _timeout.Token);

    private static OfferMessage Offer(long size, string sha256) => new()
    {
        SenderName = "Fake",
        WorldName = "Base",
        DisplayName = "Base",
        Edition = GameEdition.Vanilla,
        Size = size,
        Sha256 = sha256
    };

    private async Task WaitUntil(Func<bool> condition)
    {
        while (!condition())
            await Task.Delay(20, _timeout.Token);
    }

    private async Task<int> ReadIgnoringReset(NetworkStream stream)
    {
        try
        {
            return await stream.ReadAsync(new byte[16], _timeout.Token);
        }
        catch (IOException)
        {
            return 0; //closed with a reset instead of a clean close: same thing for us
        }
    }

    //Progress<T> would post to the thread pool and arrive late, this one records immediately
    private sealed class ListProgress(List<TransferUpdate> updates) : IProgress<TransferUpdate>
    {
        public void Report(TransferUpdate value)
        {
            lock (updates) updates.Add(value);
        }
    }

    //A host that does the handshake and then whatever the test wants, to fake a misbehaving sender
    private sealed class FakeHost : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public int Port { get; }

        public FakeHost(Func<NetworkStream, Task> afterHello)
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;

            _ = Task.Run(async () =>
            {
                try
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();

                    await stream.ReadExactlyAsync(new byte[TransferProtocol.Magic.Length]);
                    await TransferProtocol.ReadFrameAsync<HelloMessage>(stream, CancellationToken.None);

                    await afterHello(stream);
                }
                catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
                {
                    //the test is over
                }
            });
        }

        public void Dispose() => _listener.Stop();
    }
}
