using System.IO.Ports;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace ElementIV.Serial;

/// <summary>
/// The real serial ports, through .NET's SerialPort. The one part of the amp code that the tests
/// cannot reach: everything above it is tested against a simulated amp in its place.
/// </summary>
public sealed class SystemSerialDriver : ISerialDriver
{
    public IReadOnlyList<PortInfo> List()
    {
        string[] present;
        try { present = SerialPort.GetPortNames(); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or SecurityException) { present = []; }
        // Which USB device each port belongs to; not looked up while there is no port at all.
        var known = present.Length > 0 && OperatingSystem.IsWindows() ? WindowsUsbPorts() : [];
        return [.. present.Distinct(StringComparer.OrdinalIgnoreCase).Select(name => known.GetValueOrDefault(name) ?? new PortInfo(name))];
    }

    /// <summary>
    /// Opens the port the way JDS Labs' own app has it opened by the browser: 8 data bits, no
    /// parity, one stop bit, no flow control, DTR and RTS raised. SerialPort sets every one of the
    /// port's settings itself, so nothing another program left behind is carried over.
    /// </summary>
    public Task<ISerialLine> Open(string path, int baudRate) => Task.Run<ISerialLine>(() =>
    {
        var port = new SerialPort(path, baudRate, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None, DtrEnable = true, RtsEnable = true, DiscardNull = false,
            ReadTimeout = SerialPort.InfiniteTimeout, WriteTimeout = 1500,
        };
        try
        {
            port.Open();
        }
        catch
        {
            port.Dispose();
            throw; // ElementDevice tells "in use" from "not there" by what the system says
        }
        return new Line(port);
    });

    private sealed class Line : ISerialLine
    {
        private readonly SerialPort _port;
        private int _gone;

        public Line(SerialPort port)
        {
            _port = port;
            _ = Task.Run(Read);
        }

        public bool IsOpen => _gone == 0 && _port.IsOpen;

        public event Action<byte[]>? Received;

        public event Action? Closed;

        public async Task<bool> Write(byte[] data)
        {
            if (!IsOpen) return false;
            try
            {
                await _port.BaseStream.WriteAsync(data); // done when the system has taken the bytes; nothing here waits for the amp to read them
                return true;
            }
            catch (Exception problem) when (IsPortTrouble(problem)) { return false; }
        }

        public Task Close() => Task.Run(() =>
        {
            try { _port.Close(); }
            catch (Exception problem) when (IsPortTrouble(problem)) { }
            Gone();
        });

        /// <summary>Reads until the port is closed or goes away, which is how either is noticed.</summary>
        private async Task Read()
        {
            var buffer = new byte[4096];
            try
            {
                while (true)
                {
                    var count = await _port.BaseStream.ReadAsync(buffer);
                    if (count <= 0) break;
                    Received?.Invoke(buffer[..count]);
                }
            }
            catch (Exception problem) when (IsPortTrouble(problem)) { }
            Gone();
        }

        private void Gone()
        {
            if (Interlocked.Exchange(ref _gone, 1) != 0) return;
            try { _port.Dispose(); }
            catch (Exception problem) when (IsPortTrouble(problem)) { }
            Closed?.Invoke();
        }

        private static bool IsPortTrouble(Exception problem) =>
            problem is IOException or ObjectDisposedException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException or TimeoutException;
    }

    /// <summary>
    /// What Windows knows about the USB devices behind its COM ports, so that the amp can be told
    /// from other ports by its maker's ID. Read from where Device Manager keeps it. Devices that
    /// were connected once are listed there too; <see cref="List"/> only takes the ports that are
    /// there now, and of two entries for one port the one whose device is running counts.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static Dictionary<string, PortInfo> WindowsUsbPorts()
    {
        var found = new Dictionary<string, (PortInfo Info, bool Running)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var usb = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
            foreach (var deviceName in usb?.GetSubKeyNames() ?? [])
            {
                if (IdAfter(deviceName, "VID_") is not { } vendor) continue; // "VID_152A&PID_8A01&MI_02"
                using var device = usb!.OpenSubKey(deviceName);
                foreach (var instanceName in device?.GetSubKeyNames() ?? [])
                {
                    using var instance = device!.OpenSubKey(instanceName);
                    using var parameters = instance?.OpenSubKey("Device Parameters");
                    if (parameters?.GetValue("PortName") is not string port) continue;
                    using var control = instance!.OpenSubKey("Control"); // there while the device is running
                    var running = control is not null;
                    if (found.TryGetValue(port, out var earlier) && earlier.Running && !running) continue;
                    var info = new PortInfo(port, Plain(instance.GetValue("FriendlyName")), Plain(instance.GetValue("Mfg")), vendor, IdAfter(deviceName, "PID_"), $@"USB\{deviceName}\{instanceName}");
                    found[port] = (info, running);
                }
            }
        }
        catch (Exception problem) when (problem is SecurityException or IOException or UnauthorizedAccessException) { }
        return found.ToDictionary(pair => pair.Key, pair => pair.Value.Info, StringComparer.OrdinalIgnoreCase);

        // The four hex digits after "VID_" or "PID_".
        static string? IdAfter(string name, string marker)
        {
            var at = name.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            return at >= 0 && name.Length >= at + marker.Length + 4 ? name.Substring(at + marker.Length, 4) : null;
        }

        // Names can be stored as "@oem12.inf,%name%;USB Serial Device": what is shown is the part after the last semicolon.
        static string? Plain(object? value) => value is string text ? text[(text.LastIndexOf(';') + 1)..] : null;
    }
}
