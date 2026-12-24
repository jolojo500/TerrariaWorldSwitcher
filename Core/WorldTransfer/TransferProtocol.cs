using System.Buffers.Binary;
using System.Text.Json;

namespace TerrariaWorldSwitcher;

//What the two sides say to each other, in order:
//
//   receiver -> sender   "TWS1" + Hello   (who I am)
//   sender -> receiver   Offer            (which world, how big, its checksum, its rotation log)
//   sender -> receiver   the zip, raw
//   receiver -> sender   Receipt          (checksum matched AND the world is installed)
//
//The sender only gives up its copy after the Receipt. Before, it disabled its world as soon as
//the last byte left, without knowing if the other side got anything usable.
//
//Hello, Offer and Receipt are json "frames": 4 bytes of length (little endian) then UTF-8 json.
public static class TransferProtocol
{
    //Same port as a Terraria server on purpose: a group that already opened 7777 to play can reuse it.
    //The game must be closed during a transfer anyway.
    public const int DefaultPort = 7777;

    public const int Version = 1;
    public const int BufferSize = 81920;
    public const int MaxFrameBytes = 1024 * 1024;
    public const int MaxNameLength = 32;

    public static ReadOnlySpan<byte> Magic => "TWS1"u8;

    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(15);
    //no data at all for this long means the connection is dead
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(30);
    //the receiver verifies, backs up and extracts before answering
    public static readonly TimeSpan ReceiptTimeout = TimeSpan.FromMinutes(3);

    public static async Task WriteFrameAsync<T>(Stream stream, T message, CancellationToken ct)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(message, JsonFiles.Options);

        byte[] length = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, json.Length);

        await stream.WriteAsync(length, ct);
        await stream.WriteAsync(json, ct);
        await stream.FlushAsync(ct);
    }

    public static async Task<T> ReadFrameAsync<T>(Stream stream, CancellationToken ct) where T : class
    {
        //ReadExactly loops until everything is there (the old Read could return less than asked)
        byte[] lengthBytes = new byte[4];
        await stream.ReadExactlyAsync(lengthBytes, ct);

        int length = BinaryPrimitives.ReadInt32LittleEndian(lengthBytes);
        if (length <= 0 || length > MaxFrameBytes)
            throw new TransferException("The other side sent something that is not a World Switcher message.");

        byte[] json = new byte[length];
        await stream.ReadExactlyAsync(json, ct);

        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonFiles.Options)
                ?? throw new TransferException("The other side sent an empty message.");
        }
        catch (JsonException)
        {
            throw new TransferException("The other side sent a message we can't read. Are both on the same version?");
        }
    }

    //Accepts "192.168.1.20", "192.168.1.20:7777", "my-pc", "[::1]:7777" and a bare IPv6 address
    public static (string Host, int Port) ParseAddress(string? text, int defaultPort)
    {
        string value = (text ?? "").Trim();
        if (value.Length == 0)
            throw new TransferException("Enter the host's address.");

        string host = value;
        string? portText = null;

        if (value.StartsWith('['))
        {
            int close = value.IndexOf(']');
            if (close < 0) throw new TransferException($"'{value}' is not a valid address.");

            host = value[1..close];
            string rest = value[(close + 1)..];
            if (rest.StartsWith(':')) portText = rest[1..];
            else if (rest.Length > 0) throw new TransferException($"'{value}' is not a valid address.");
        }
        else if (value.Count(c => c == ':') == 1)
        {
            int colon = value.IndexOf(':');
            host = value[..colon];
            portText = value[(colon + 1)..];
        }

        int port = defaultPort;
        if (portText != null && (!int.TryParse(portText, out port) || port is < 1 or > 65535))
            throw new TransferException($"'{portText}' is not a valid port.");

        if (host.Length == 0 || host.Any(char.IsWhiteSpace))
            throw new TransferException($"'{value}' is not a valid address.");

        return (host, port);
    }

    public static string FormatAddress(string host, int port)
    {
        if (port == DefaultPort) return host;
        return host.Contains(':') ? $"[{host}]:{port}" : $"{host}:{port}";
    }

    //Names come from the other machine and end up in file content and on screen: keep them short and printable
    public static string CleanName(string? name)
    {
        string cleaned = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();

        if (cleaned.Length > MaxNameLength)
            cleaned = cleaned[..MaxNameLength].Trim();

        return cleaned.Length == 0 ? "Someone" : cleaned;
    }

    //A token that is cancelled when the user cancels OR when the timeout runs out
    public static CancellationTokenSource WithTimeout(CancellationToken ct, TimeSpan timeout)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        return cts;
    }
}

//An error with a message that is meant to be shown to the user as is
public class TransferException : Exception
{
    public TransferException(string message) : base(message) { }
    public TransferException(string message, Exception inner) : base(message, inner) { }
}
