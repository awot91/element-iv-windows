using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ElementIV.Serial;

namespace ElementIV.Tests.Sim;

/// <summary>
/// A simulated Element IV on a simulated USB bus, standing in for the operating system's serial
/// driver. The settings tree has the shape of a real "Describe" (firmware 2.4.0); the framing is
/// the firmware's own: collect bytes, read one command per NUL, end every reply with a NUL.
/// A port of the Stream Deck plugin's test rig, so both are tested against the same amp.
/// </summary>
internal sealed class SimElement : ISerialDriver
{
    public const string Headphone = "Headphone", Rca = "RCA";

    public Dictionary<string, double> Volume { get; } = new() { [Headphone] = -40, [Rca] = -30 };
    public JsonObject Settings { get; set; } = Fresh();
    public List<Profile> Profiles { get; } =
    [
        new(0, "DCA E3 Harman", Headphone, true), new(1, "Aune AR9000", Headphone, false),
        new(2, "MR5 room", Rca, true), new(3, "Flat", Rca, false),
    ];
    public string Firmware { get; set; } = "2.4.0";
    /// <summary>Profile ID → what activating it also sets in its output's DSP settings.</summary>
    public Dictionary<int, JsonObject> ProfileBrings { get; } = [];

    // Faults and firmware variants the tests switch on and off.
    public bool Plugged { get; private set; } = true;
    /// <summary>Another program has the port.</summary>
    public bool Busy { get; set; }
    /// <summary>On the bus, but answers nothing and carries nothing out.</summary>
    public bool Silent { get; set; }
    /// <summary>One buffered command per NUL, and the rest stays.</summary>
    public bool KeepRemainder { get; set; } = true;
    /// <summary>Carry out, but lose this many replies.</summary>
    public int DropReplies { get; set; }
    /// <summary>Cut this many replies short (they still end with a NUL).</summary>
    public int TruncateReplies { get; set; }
    /// <summary>Firmware that resets the neighbours of a setting that is written alone.</summary>
    public bool ResetsSiblings { get; set; }
    /// <summary>Firmware that refuses "Audition".</summary>
    public bool RefusesAudition { get; set; }
    /// <summary>The amp takes volume commands and does nothing with them.</summary>
    public bool VolumeStuck { get; set; }
    public TimeSpan ReplyDelay { get; set; } = TimeSpan.FromMilliseconds(2);
    public TimeSpan DescribeDelay { get; set; } = TimeSpan.FromMilliseconds(6);
    /// <summary>The firmware's receive buffer. It survives closing the port.</summary>
    public string Rx { get; set; } = "";

    /// <summary>Every command carried out, with the levels it led to.</summary>
    public List<Entry> Log { get; } = [];
    /// <summary>The loudest each output has been.</summary>
    public Dictionary<string, double> Peak { get; } = new() { [Headphone] = double.NegativeInfinity, [Rca] = double.NegativeInfinity };
    public int Opens { get; private set; }

    /// <summary>Every try to open the port, also those that fail because the amp is unplugged or busy.</summary>
    public int OpenAttempts { get; private set; }

    private readonly object _gate = new();
    private Line? _open;
    private long _busyUntil;

    public sealed record Profile(int Id, string Name, string Type, bool Active);

    public sealed record Entry(JsonObject Command, double Headphone, double Rca, string Output)
    {
        public string Action => (string?)Command["Action"] ?? "";
    }

    public bool IsOpen => _open is not null;

    public string Output => (string)Settings["General"]!["Output Mode"]!;

    /// <summary>
    /// An output's offset. Read as a number however it got there: one that a test put in is held
    /// as the kind of number the test wrote, one that the amp code sent as the text it arrived in.
    /// </summary>
    public double Offset(string output)
    {
        lock (_gate) return double.Parse(Settings["DSP"]![output]!["Output Offset"]!["Offset"]!.ToJsonString(), CultureInfo.InvariantCulture);
    }

    public bool Muted(string output) => Offset(output) <= -127;

    public int CountOf(string action) { lock (_gate) return Log.Count(entry => entry.Action == action); }

    public List<Entry> Since(int count) { lock (_gate) return Log.Skip(count).ToList(); }

    // ---- The user's hand on the amp itself
    public void TurnKnobTo(double level, string? output = null) => Volume[output ?? Output] = level;

    public void PressKnob() => Settings["General"]!["Output Mode"] = Output == Rca ? Headphone : Rca;

    /// <summary>Pull the cable, or switch the amp off.</summary>
    public void Unplug()
    {
        Plugged = false;
        Rx = "";
        Interlocked.Exchange(ref _open, null)?.Gone();
    }

    public void Plug() => Plugged = true;

    // ---- The driver
    public IReadOnlyList<PortInfo> List()
    {
        var ports = new List<PortInfo> { new("COM3", "Intel(R) Active Management Technology - SOL (COM3)", "Intel", "8086", "7ae3") };
        if (Plugged) ports.Add(new PortInfo("COM7", "USB Serial Device (COM7)", "Microsoft", "152A", "8A01", @"USB\VID_152A&PID_8A01&MI_02\7&1F0A&0&0002"));
        return ports;
    }

    public Task<ISerialLine> Open(string path, int baudRate)
    {
        OpenAttempts++;
        if (path != "COM7" || !Plugged) throw new IOException($"Opening {path}: File not found");
        if (Busy || _open is not null) throw new IOException($"Opening {path}: Access denied");
        Opens++;
        return Task.FromResult<ISerialLine>(_open = new Line(this));
    }

    private sealed class Line(SimElement amp) : ISerialLine
    {
        private int _closed;

        public bool IsOpen => _closed == 0;
        public event Action<byte[]>? Received;
        public event Action? Closed;

        public Task<bool> Write(byte[] data)
        {
            if (!IsOpen) return Task.FromResult(false);
            amp.OnBytes(this, Encoding.UTF8.GetString(data));
            return Task.FromResult(true);
        }

        public Task Close()
        {
            Interlocked.CompareExchange(ref amp._open, null, this);
            Gone();
            return Task.CompletedTask;
        }

        public void Gone()
        {
            if (Interlocked.Exchange(ref _closed, 1) == 0) Task.Run(() => Closed?.Invoke());
        }

        public void Deliver(byte[] bytes)
        {
            if (IsOpen) Received?.Invoke(bytes);
        }
    }

    private void OnBytes(Line line, string text)
    {
        if (Silent) return;
        foreach (var ch in text)
        {
            if (ch != '\0')
            {
                Rx += ch;
                continue;
            }
            var hit = FirstJson(Rx);
            Rx = hit is not null && KeepRemainder ? Rx[hit.Value.End..] : "";
            if (hit is not null) Execute(line, hit.Value.Command);
        }
    }

    private void Execute(Line line, JsonObject command)
    {
        JsonObject reply;
        lock (_gate)
        {
            reply = Handle(command);
            foreach (var output in new[] { Headphone, Rca }) Peak[output] = Math.Max(Peak[output], Volume[output]);
            Log.Add(new Entry(command, Volume[Headphone], Volume[Rca], Output));
        }
        if (DropReplies > 0)
        {
            DropReplies--;
            return;
        }
        var text = reply.ToJsonString(new JsonSerializerOptions { WriteIndented = command["Format Output"] is not null });
        if (TruncateReplies > 0)
        {
            TruncateReplies--;
            text = text[..(text.Length / 2)];
        }
        var bytes = Encoding.UTF8.GetBytes(text + "\0");
        var delay = (string?)command["Action"] == "Describe" ? DescribeDelay : ReplyDelay;
        var at = Math.Max(Environment.TickCount64, Interlocked.Read(ref _busyUntil)) + (long)delay.TotalMilliseconds;
        Interlocked.Exchange(ref _busyUntil, at);
        var half = (bytes.Length + 1) / 2;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, at - Environment.TickCount64)));
            line.Deliver(bytes[..half]); // a reply rarely arrives in one piece
            line.Deliver(bytes[half..]);
        });
    }

    /// <summary>The firmware's command handler.</summary>
    public JsonObject Handle(JsonObject command)
    {
        JsonObject Reply(bool status, params (string Key, JsonNode? Value)[] more)
        {
            var reply = new JsonObject { ["Status"] = status };
            foreach (var (key, value) in more) reply[key] = value;
            if (command["CommID"] is { } id) reply["CommID"] = id.DeepClone();
            return reply;
        }

        if ((string?)command["Product"] != "JDS Labs Element IV") return Reply(false, ("Reason", "Unknown product"));
        var output = (string?)command["OutputMode"] ?? "";
        switch ((string?)command["Action"])
        {
            case "GetVolume":
                return Reply(true, ("Volume", Volume[output]));
            case "UpdateVolume":
                var delta = VolumeStuck ? 0 : Math.Clamp(Math.Floor((double)command["Delta"]! * 2) / 2, -10, 10);
                Volume[output] = Math.Clamp(Volume[output] + delta, -127.5, 14);
                return Reply(true, ("Volume", Volume[output]));
            case "ListProfiles":
                return Reply(true, ("Profiles", new JsonArray([.. Profiles.Select(p => new JsonObject { ["ID"] = p.Id, ["Name"] = p.Name, ["Type"] = p.Type, ["Active"] = p.Active })])));
            case "ActivateProfile":
                var id = (int)(double)command["ProfileID"]!;
                if (Profiles.Find(p => p.Id == id) is not { } chosen) return Reply(false, ("Reason", "No such profile"));
                for (var i = 0; i < Profiles.Count; i++)
                    if (Profiles[i].Type == chosen.Type) Profiles[i] = Profiles[i] with { Active = Profiles[i].Id == id };
                if (ProfileBrings.TryGetValue(id, out var brings)) Patch((JsonObject)Settings["DSP"]![chosen.Type]!, brings, "", wholeGroups: true);
                return Reply(true);
            case "Describe":
                return Reply(true, ("Firmware", Firmware), ("Configuration", DescribeFrom(Settings, "")));
            case "Audition" when RefusesAudition:
                return Reply(false, ("Reason", "Invalid action requested"));
            case "Update" or "Audition":
                return Patch(Settings, command["Configuration"] as JsonObject ?? [], "", wholeGroups: false) is { } problem ? Reply(false, ("Reason", problem)) : Reply(true);
            default:
                return Reply(false, ("Reason", "Invalid action requested"));
        }
    }

    private string? Patch(JsonObject target, JsonObject patch, string trail, bool wholeGroups)
    {
        foreach (var (key, value) in patch)
        {
            if (!target.TryGetPropertyValue(key, out var existing)) return $"Unknown setting {trail}{key}";
            if (existing is JsonObject branch)
            {
                if (value is not JsonObject inner) return $"Invalid value for {key}";
                // Firmware of the careless kind: a group that is written loses whatever the patch left out.
                if (ResetsSiblings && !wholeGroups && inner.All(pair => pair.Value is not JsonObject wrapped || wrapped.ContainsKey("Current")))
                    foreach (var name in branch.Select(pair => pair.Key).Where(name => !inner.ContainsKey(name) && branch[name] is not JsonObject).ToList())
                        branch[name] = DefaultOf(name, branch[name]!);
                if (Patch(branch, inner, $"{trail}{key}/", wholeGroups) is { } problem) return problem;
            }
            else
            {
                var plain = value is JsonObject wrapped && wrapped.ContainsKey("Current") ? wrapped["Current"] : value;
                if (plain is JsonObject) return $"Invalid value for {key}";
                if (Choices.TryGetValue(key, out var allowed) && !allowed.Contains(Tree.AsText(plain) ?? "")) return $"Invalid value for {key}";
                target[key] = existing!.GetValueKind() == JsonValueKind.Number ? Tree.AsNumber(plain) ?? 0 : Tree.AsText(plain);
            }
        }
        return null;
    }

    private static JsonNode DefaultOf(string key, JsonNode current) =>
        Choices.TryGetValue(key, out var allowed) ? allowed[0] : current.GetValueKind() == JsonValueKind.Number ? 0 : current.DeepClone();

    // ---- The settings
    private static readonly Dictionary<string, string[]> Choices = new()
    {
        ["Output Mode"] = [Rca, Headphone], ["Input Mode"] = ["USB", "SPDIF"], ["UAC Mode"] = ["Auto", "UAC2", "Set UAC1"],
        ["Inactive Mute"] = ["DISABLED", "ENABLED"], ["Max Sample Rate"] = ["192000", "384000"],
        ["DAC Filter"] = ["FAST ROLLOFF", "SLOW ROLLOFF", "MIN PHASE"], ["Screen Contrast"] = ["LOW", "MEDIUM", "HIGH"],
        ["LED Mode"] = ["ON", "5 MIN STANDBY", "WITH SCREEN", "OFF"], ["Enabled"] = ["OFF", "ON"], ["Mode"] = ["AUTO", "MANUAL"],
        ["Type"] = ["LOWSHELF", "PEAKING", "HIGHSHELF"], ["Channel Mode"] = ["DSP MONO", "DSP LR"],
        ["Screen Timeout"] = ["2 SECONDS", "5 SECONDS", "NEVER"], ["Knob Button"] = ["TOGGLE INPUT", "TOGGLE OUTPUT"],
    };

    public static JsonObject Fresh()
    {
        static JsonObject Band(string type, double frequency, double q) => new() { ["Type"] = type, ["Gain"] = 0, ["Frequency"] = frequency, ["Q"] = q };
        static JsonObject Dsp() => new()
        {
            ["Preamp"] = new JsonObject { ["Mode"] = "AUTO", ["Gain"] = 0 },
            ["Output Offset"] = new JsonObject { ["Offset"] = 0 },
            ["Loudness"] = new JsonObject { ["Enabled"] = "OFF", ["ReferenceLevel"] = -20 },
            ["Balance"] = new JsonObject { ["Offset"] = 0 },
            ["Crossfeed"] = new JsonObject { ["Enabled"] = "OFF", ["Gain"] = -6, ["Frequency"] = 700 },
            ["Channel Mode"] = "DSP MONO",
            ["Left"] = new JsonObject { ["Lowshelf 1"] = Band("LOWSHELF", 80, 0.707), ["Peaking 1"] = Band("PEAKING", 1000, 1) },
            ["Right"] = new JsonObject { ["Lowshelf 1"] = Band("LOWSHELF", 80, 0.707), ["Peaking 1"] = Band("PEAKING", 1000, 1) },
        };
        return new JsonObject
        {
            ["General"] = new JsonObject { ["Output Mode"] = Rca, ["Input Mode"] = "USB", ["UAC Mode"] = "UAC2", ["Inactive Mute"] = "DISABLED" },
            ["DAC"] = new JsonObject { ["Max Sample Rate"] = "192000", ["DAC Filter"] = "FAST ROLLOFF" },
            ["UI"] = new JsonObject { ["Screen Timeout"] = "5 SECONDS", ["Screen Contrast"] = "MEDIUM", ["LED Mode"] = "ON", ["Knob Button"] = "TOGGLE OUTPUT" },
            ["DSP"] = new JsonObject { [Headphone] = Dsp(), [Rca] = Dsp() },
        };
    }

    private static JsonNode DescribeFrom(JsonNode node, string key)
    {
        if (node is JsonObject branch)
        {
            var described = new JsonObject();
            foreach (var (name, value) in branch) described[name] = DescribeFrom(value!, name);
            return described;
        }
        if (Choices.TryGetValue(key, out var allowed)) return new JsonObject { ["Elements"] = new JsonArray([.. allowed.Select(choice => (JsonNode)choice)]), ["Current"] = node.DeepClone() };
        return key == "Offset"
            ? new JsonObject { ["Min"] = -127.5, ["Max"] = 0, ["Current"] = node.DeepClone() }
            : new JsonObject { ["Min"] = -1000, ["Max"] = 20000, ["Current"] = node.DeepClone() };
    }

    /// <summary>The first complete JSON object in a string, and where it ends.</summary>
    private static (JsonObject Command, int End)? FirstJson(string text)
    {
        var start = text.IndexOf('{');
        if (start < 0) return null;
        int depth = 0;
        bool inString = false, escaped = false;
        for (var i = start; i < text.Length; i++)
        {
            var ch = text[i];
            if (inString)
            {
                if (escaped) escaped = false;
                else if (ch == '\\') escaped = true;
                else if (ch == '"') inString = false;
                continue;
            }
            if (ch == '"') inString = true;
            else if (ch == '{') depth++;
            else if (ch == '}' && --depth == 0)
            {
                try { return JsonNode.Parse(text[start..(i + 1)]) is JsonObject command ? (command, i + 1) : null; }
                catch (JsonException) { return null; }
            }
        }
        return null;
    }
}
