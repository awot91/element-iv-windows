namespace ElementIV.Serial;

/// <summary>A serial port as the operating system lists it.</summary>
public sealed record PortInfo(string Path, string? FriendlyName = null, string? Manufacturer = null, string? VendorId = null, string? ProductId = null, string? PnpId = null)
{
    /// <summary>USB vendor IDs the Element IV shows up under (JDS Labs, XMOS).</summary>
    private static readonly string[] VendorIds = ["152a", "20b1"];

    /// <summary>How likely this is the Element IV: 0 = not at all.</summary>
    public int Score
    {
        get
        {
            var vendor = (VendorId ?? "").ToLowerInvariant();
            var text = string.Join(' ', new[] { FriendlyName, Manufacturer, PnpId, Path }.Where(part => !string.IsNullOrEmpty(part))).ToLowerInvariant();
            if (VendorIds.Contains(vendor) || VendorIds.Any(id => text.Contains("vid_" + id))) return 3;
            return text.Contains("jds") || text.Contains("element") ? 2 : 0;
        }
    }

    public string Describe() => (FriendlyName ?? Manufacturer ?? PnpId) is { Length: > 0 } name ? $"{Path} ({name})" : Path;
}

/// <summary>
/// The operating system's part of talking to the amp, and the only part the tests replace: there
/// it is a simulated Element IV that frames, buffers and answers like the firmware.
/// </summary>
public interface ISerialDriver
{
    IReadOnlyList<PortInfo> List();

    /// <summary>Opens a port with DTR and RTS raised. Throws <see cref="DeviceException"/> when it cannot.</summary>
    Task<ISerialLine> Open(string path, int baudRate);
}

/// <summary>An open port. Its events may be raised on any thread.</summary>
public interface ISerialLine
{
    bool IsOpen { get; }

    event Action<byte[]>? Received;

    /// <summary>The port is no longer open: closed by us, unplugged, or lost over sleep.</summary>
    event Action? Closed;

    /// <summary>Resolves with whether the driver took the bytes.</summary>
    Task<bool> Write(byte[] data);

    Task Close();
}

/// <summary>Why something to do with the amp did not work.</summary>
public enum Fault
{
    /// <summary>No port that looks like the Element IV: off, unplugged, or without its serial port.</summary>
    NotFound,
    /// <summary>The chosen port is not there.</summary>
    PortNotFound,
    /// <summary>Another program has the port.</summary>
    PortBusy,
    OpenFailed,
    /// <summary>The command was sent and no answer came in time.</summary>
    Timeout,
    /// <summary>The port closed while a command was waiting for its answer.</summary>
    Closed,
    WriteFailed,
    /// <summary>The answer could not be read.</summary>
    BadReply,
    /// <summary>The amp answered an earlier command instead of this one.</summary>
    OutOfStep,
    /// <summary>The amp answered "Status": false.</summary>
    Rejected,
    /// <summary>What was asked for makes no sense, or cannot be done safely.</summary>
    Refused,
}

public sealed class DeviceException(string message, Fault fault) : Exception(message)
{
    public Fault Fault { get; } = fault;

    /// <summary>How many replies the amp had sent, in all, when the command this is about went out.</summary>
    public long RepliesBefore { get; set; }

    public string? CommId { get; set; }

    /// <summary>"Cannot talk to the amp", as opposed to "the amp said no".</summary>
    public bool IsLink => Fault is Fault.NotFound or Fault.PortNotFound or Fault.PortBusy or Fault.OpenFailed or Fault.Timeout or Fault.Closed or Fault.WriteFailed;

    /// <summary>The amp is not on the bus at all, which the list of ports shows without opening anything.</summary>
    public bool IsGone => Fault is Fault.NotFound or Fault.PortNotFound;

    /// <summary>A command was sent and its answer never came or was unusable: it may or may not have run.</summary>
    public bool IsUnanswered => Fault is Fault.Timeout or Fault.Closed or Fault.WriteFailed or Fault.BadReply or Fault.OutOfStep;
}
