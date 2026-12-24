namespace TerrariaWorldSwitcher;

//receiver -> sender, first thing after connecting
public sealed class HelloMessage
{
    public int Protocol { get; set; }
    public string Name { get; set; } = "";
}

//sender -> receiver, describes what is about to be sent (or why nothing will be)
public sealed class OfferMessage
{
    public bool Ok { get; set; } = true;
    public string? Error { get; set; }

    public string SenderName { get; set; } = "";
    public string WorldName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public GameEdition Edition { get; set; }

    public long Size { get; set; }
    public string Sha256 { get; set; } = "";

    //the rotation log, ending with the sender
    public List<HostRecord> Hosts { get; set; } = new();
}

//receiver -> sender, once the world is verified and installed (or failed to)
public sealed class ReceiptMessage
{
    public bool Ok { get; set; }
    public string? Error { get; set; }
}

public enum TransferStage
{
    Preparing,
    WaitingForPeer,
    Connecting,
    PeerConnected,
    Transferring,
    Verifying,
    Installing,
    Finalizing,
    Done,
    //the sender only: an attempt failed, it is listening again
    AttemptFailed
}

//What the UI gets to show while a transfer runs
public sealed record TransferUpdate(
    TransferStage Stage,
    long Bytes = 0,
    long Total = 0,
    string? Peer = null,
    string? Message = null)
{
    public int Percent => Total <= 0 ? 0 : (int)Math.Clamp(Bytes * 100 / Total, 0, 100);
}
