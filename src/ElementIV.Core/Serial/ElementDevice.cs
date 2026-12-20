using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ElementIV.Serial;

/// <summary>How long things take, and how long to wait for them. The tests shrink these.</summary>
public sealed record DeviceTimings
{
    /// <summary>JDS Labs' own app sends its commands 200 ms apart.</summary>
    public TimeSpan CommandSpacing { get; init; } = TimeSpan.FromMilliseconds(200);
    public TimeSpan ReplyTimeout { get; init; } = TimeSpan.FromMilliseconds(2500);
    /// <summary>The port is given back when nothing has used it for this long, so that another program can have it. Zero keeps it.</summary>
    public TimeSpan IdleClose { get; init; } = TimeSpan.FromSeconds(2);
    /// <summary>How long the amp gets to answer a bare terminator while its buffer is being emptied.</summary>
    public TimeSpan FlushWait { get; init; } = TimeSpan.FromMilliseconds(150);
    /// <summary>What the amp needs after DTR and RTS are raised.</summary>
    public TimeSpan SignalSettle { get; init; } = TimeSpan.FromMilliseconds(50);
    /// <summary>How long the operating system may take over a write or a close…</summary>
    public TimeSpan DriverTimeout { get; init; } = TimeSpan.FromMilliseconds(1500);
    /// <summary>…and over opening a port.</summary>
    public TimeSpan OpenTimeout { get; init; } = TimeSpan.FromSeconds(6);
}

/// <summary>
/// The Element IV's serial protocol. The amp shows up as a USB serial port and speaks JSON: one
/// command at a time, each answered once, never anything unasked. This class owns the port, sends
/// commands in turn and a set time apart, matches each reply to its command by an ID, and gives
/// the port back when it is idle.
///
/// A port of the Stream Deck plugin's device.js, which is what is known to work with the real
/// amp: the bytes sent, their order and the pauses between them are the same. Everything here runs
/// on the <see cref="AmpLoop"/>.
/// </summary>
public sealed class ElementDevice
{
    public const string Product = "JDS Labs Element IV";
    public const string Headphone = "Headphone", Rca = "RCA";
    public const int DefaultBaudRate = 115200;
    /// <summary>The firmware reads its buffer when a NUL arrives, and ends its replies with one.</summary>
    public const string DefaultTerminator = "\0";

    private readonly ISerialDriver _driver;
    private readonly AmpLoop _loop;
    private readonly DeviceTimings _timings;
    private readonly Action<string> _log;
    private readonly Dictionary<string, Pending> _pending = [];
    private readonly JsonFramer _framer;
    private Decoder _decoder = Encoding.UTF8.GetDecoder();
    private ISerialLine? _line;
    private Task<ISerialLine>? _opening;
    private Task _closing = Task.CompletedTask; // the last close still under way
    private bool _shut; // given back for good: nothing opens it again
    private bool _held; // Sync display: the port stays open between uses
    private Task _chain = Task.CompletedTask; // the end of the queue of commands
    private string _port = "auto";
    private int _queued, _sequence, _idleRound;
    private long _lastWrite = long.MinValue / 2, _replies, _rawBytes;
    private bool _flushing, _everReplied;
    private (string Id, JsonObject? Reply)? _salvage; // while the buffer is drained: the command whose own answer may still come

    public ElementDevice(ISerialDriver driver, AmpLoop loop, DeviceTimings? timings = null, Action<string>? log = null)
    {
        (_driver, _loop, _timings, _log) = (driver, loop, timings ?? new DeviceTimings(), log ?? (_ => { }));
        _framer = new JsonFramer(OnObject, OnUnusable);
    }

    /// <summary>"auto", or the name of a port to use whatever else is there.</summary>
    public string Port
    {
        get => _port;
        set
        {
            var port = string.IsNullOrWhiteSpace(value) ? "auto" : value;
            if (port == _port) return;
            _port = port;
            _everReplied = false;
            if (_line is not null) _ = Close();
        }
    }

    public int BaudRate { get; set; } = DefaultBaudRate;

    public string Terminator { get; set; } = DefaultTerminator;

    /// <summary>False: talk exactly like JDS Labs' app, without an ID; replies are then matched by their order.</summary>
    public bool CommId { get; set; } = true;

    /// <summary>How many times the port has been opened; a new number means a new connection.</summary>
    public int Connections { get; private set; }

    public bool Connected => _line?.IsOpen == true;

    public string? PortPath { get; private set; }

    /// <summary>The amp has answered a command and the answer made sense.</summary>
    public event Action? Answered;

    /// <summary>The port closed without being asked to.</summary>
    public event Action? Disconnected;

    /// <summary>The port was opened, or closed by whatever reason: <see cref="Connected"/> has changed.</summary>
    public event Action? OpenChanged;

    /// <summary>Milliseconds on a clock that only goes forwards and is fine enough to space commands by.</summary>
    private static long Now => System.Diagnostics.Stopwatch.GetTimestamp() * 1000 / System.Diagnostics.Stopwatch.Frequency;

    // ---- Finding and opening the port ---------------------------------------------------

    /// <summary>Whether the port that would be used is there right now. Opens nothing.</summary>
    public bool Present()
    {
        var ports = _driver.List();
        return _port == "auto" ? ports.Any(port => port.Score > 0) : ports.Any(port => port.Path == _port);
    }

    private string ResolvePortPath()
    {
        if (_port != "auto") return _port;
        var ports = _driver.List();
        if (ports.Where(port => port.Score > 0).OrderByDescending(port => port.Score).FirstOrDefault() is { } best) return best.Path;
        var seen = ports.Count > 0 ? string.Join(", ", ports.Select(port => port.Describe())) : "none";
        throw new DeviceException($"No Element IV found. Check the USB cable and that it shows in Device Manager as a USB Serial Device. Ports seen: {seen}.", Fault.NotFound);
    }

    private Task<ISerialLine> EnsureOpen()
    {
        if (_line is { IsOpen: true } open) return Task.FromResult(open);
        return _opening ??= OpenThenForget();

        async Task<ISerialLine> OpenThenForget()
        {
            // Not before the caller has kept this task: an open that fails at once would otherwise
            // be forgotten first and kept afterwards, and every later command would get its failure.
            await Task.Yield();
            try { return await Open(); }
            finally { _opening = null; }
        }
    }

    private async Task<ISerialLine> Open()
    {
        if (_shut) throw new DeviceException("The port has been given back for good.", Fault.Closed);
        await _closing; // opening while our own last handle is still being closed would say "busy"
        if (_line is { } stale)
        {
            await CloseOf(stale);
            _line = null;
        }
        var path = ResolvePortPath();
        Task<ISerialLine> opening;
        try { opening = _driver.Open(path, BaudRate); }
        catch (Exception problem) when (problem is not DeviceException) { throw ClassifyOpenError(problem, path); }
        if (await Task.WhenAny(opening, Task.Delay(_timings.OpenTimeout)) != opening)
        {
            _ = opening.ContinueWith(late => late.Result.Close(), TaskContinuationOptions.OnlyOnRanToCompletion); // nobody is waiting for it any more
            throw new DeviceException($"{path} does not open.", Fault.OpenFailed);
        }
        ISerialLine line;
        try { line = await opening; }
        catch (Exception problem) when (problem is not DeviceException) { throw ClassifyOpenError(problem, path); }

        _framer.Reset();
        _decoder = Encoding.UTF8.GetDecoder();
        line.Received += bytes => _loop.Post(() => OnBytes(line, bytes));
        line.Closed += () => _loop.Post(() => OnClosed(line, path));
        _line = line;
        PortPath = path;
        // The driver has raised DTR and RTS, as the browser does for JDS Labs' app; some firmware stays silent until it sees them.
        await Task.Delay(_timings.SignalSettle);
        _log($"opened {path} at {BaudRate} baud");
        await FlushDeviceBuffer(line, Terminator, rounds: 2);
        if (!line.IsOpen) throw new DeviceException($"{path} closed while connecting.", Fault.Closed);
        Connections++;
        TouchIdle();
        OpenChanged?.Invoke();
        return line;
    }

    public static DeviceException ClassifyOpenError(Exception problem, string path)
    {
        var message = problem.Message;
        bool Says(params string[] words) => words.Any(word => message.Contains(word, StringComparison.OrdinalIgnoreCase));
        if (problem is UnauthorizedAccessException || Says("access denied", "permission denied", "ebusy", "resource busy", "in use", "being used", "is denied"))
            return new DeviceException($"{path} is in use by another program: JDS Labs Core (the app or its browser tab) or the Stream Deck plugin.", Fault.PortBusy);
        if (problem is FileNotFoundException or DirectoryNotFoundException || Says("not found", "enoent", "cannot find", "could not find", "no such file", "does not exist"))
            return new DeviceException($"{path} was not found. Is the Element IV on and connected by USB?", Fault.PortNotFound);
        return new DeviceException($"Could not open {path}: {message}", Fault.OpenFailed);
    }

    private void OnBytes(ISerialLine line, byte[] bytes)
    {
        if (line != _line) return; // a port we have let go of
        _rawBytes += bytes.Length;
        var chars = new char[_decoder.GetCharCount(bytes, 0, bytes.Length)];
        _decoder.GetChars(bytes, 0, bytes.Length, chars, 0);
        _framer.Push(new string(chars));
    }

    private void OnClosed(ISerialLine line, string path)
    {
        var unexpected = _line == line; // Close() forgets the port first
        if (unexpected) _line = null;
        foreach (var entry in _pending.Values.Where(entry => entry.Line == line).ToList())
            Settle(entry.Id, new DeviceException("The COM port closed.", Fault.Closed));
        if (!unexpected) return;
        _log($"{path} closed");
        OpenChanged?.Invoke();
        Disconnected?.Invoke();
    }

    /// <summary>
    /// The firmware keeps bytes that were never terminated, from earlier sessions too, and would
    /// answer the first of those instead of our first command. A bare terminator makes it read
    /// and drop such a leftover; whatever it answers is ignored. It answers one buffered command
    /// per terminator, so this repeats for as long as it keeps answering. A bare terminator adds
    /// nothing to its buffer, which is why this catches up where sending the command again cannot.
    /// </summary>
    private async Task FlushDeviceBuffer(ISerialLine? line, string terminator, int rounds)
    {
        if (terminator.Length == 0 || line is not { IsOpen: true }) return;
        _flushing = true;
        try
        {
            for (var round = 0; round < rounds; round++)
            {
                var before = _rawBytes;
                if (!await Write(line, terminator)) break;
                await Task.Delay(_timings.FlushWait);
                if (_rawBytes == before) break;
                _log($"emptied {_rawBytes - before} leftover byte(s) from the amp's buffer");
            }
        }
        finally { _flushing = false; }
    }

    /// <summary>Resolves with whether the driver took the bytes; a driver that never comes back counts as "no".</summary>
    private async Task<bool> Write(ISerialLine line, string text)
    {
        if (!line.IsOpen) return false;
        var writing = line.Write(Encoding.UTF8.GetBytes(text));
        return await Task.WhenAny(writing, Task.Delay(_timings.DriverTimeout)) == writing && await writing;
    }

    /// <summary>Resolves when a port that is going away has finished closing, or the driver takes too long over it.</summary>
    private Task CloseOf(ISerialLine line)
    {
        if (!line.IsOpen) return Task.CompletedTask;
        var gone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        line.Closed += () => gone.TrySetResult();
        return Task.WhenAny(gone.Task, Task.Delay(_timings.DriverTimeout));
    }

    /// <summary>
    /// Closes the port for good. A command that is still on its way from somewhere fails instead of
    /// opening the port again, which at shutdown would leave it open with nobody to close it.
    /// </summary>
    public Task Shut()
    {
        _shut = true;
        return Close();
    }

    public Task Close()
    {
        _idleRound++;
        if (_line is not { } line) return _closing;
        _line = null;
        var closing = line.Close();
        _closing = Task.WhenAny(closing, Task.Delay(_timings.DriverTimeout));
        OpenChanged?.Invoke();
        return _closing;
    }

    /// <summary>Gives the port back right away if nothing is using it and it is not meant to stay open.</summary>
    public Task Release() => _queued == 0 && _pending.Count == 0 && _timings.IdleClose > TimeSpan.Zero && !_held ? Close() : Task.CompletedTask;

    /// <summary>
    /// Keeps the port open between uses, for as long as the amp is read every few seconds anyway
    /// (Sync display). Letting go starts the usual wait before the port is given back. Closing it
    /// for good still closes it.
    /// </summary>
    public void Hold(bool held)
    {
        _held = held;
        if (!held) TouchIdle();
    }

    private void TouchIdle()
    {
        var round = ++_idleRound;
        if (_timings.IdleClose <= TimeSpan.Zero || _line is null || _held) return;
        _ = CloseWhenIdle();

        async Task CloseWhenIdle()
        {
            await Task.Delay(_timings.IdleClose);
            if (round != _idleRound || _line is null || _held) return; // used again in the meantime, gone by itself, or held
            if (_queued == 0 && _pending.Count == 0)
            {
                _log("giving the port back (idle)");
                await Close();
            }
            else TouchIdle();
        }
    }

    // ---- One command and its answer -------------------------------------------------------

    private sealed record Pending(string Id, ISerialLine Line, TaskCompletionSource<JsonObject> Answer, long RepliesBefore, string Action, bool AnyReply);

    /// <summary>Ends the wait for a reply: with the reply, or with what went wrong, which then says which command it was and when it was sent.</summary>
    private void Settle(string id, object outcome)
    {
        if (!_pending.Remove(id, out var entry)) return;
        if (outcome is DeviceException problem)
        {
            (problem.CommId, problem.RepliesBefore) = (id, entry.RepliesBefore);
            entry.Answer.TrySetException(problem);
        }
        else entry.Answer.TrySetResult((JsonObject)outcome);
    }

    private void OnUnusable(string why, string text)
    {
        _log($"unusable reply ({why}): {(text.Length > 300 ? text[..300] : text)}");
        // Commands go out one at a time, so it was the answer to the one that is waiting.
        if (_pending.Count == 1 && !_flushing)
        {
            var waiting = _pending.Values.First();
            Settle(waiting.Id, new DeviceException($"The answer to {waiting.Action} was garbled.", Fault.BadReply));
        }
    }

    private void OnObject(JsonObject reply)
    {
        // The firmware repeats the ID on every reply it could read, so replies are matched on it
        // and on nothing else. A reply with an ID nobody is waiting for is a stray or a late one.
        var id = Tree.AsText(reply["CommID"]);
        _pending.TryGetValue(id ?? "", out var entry);
        if (entry is null && id is null)
        {
            // Commands sent without an ID get replies without one: those are matched by their order.
            var waiting = _pending.Values.Where(candidate => candidate.AnyReply).ToList();
            if (waiting.Count == 1) entry = waiting[0];
        }
        _replies++;
        if (entry is not null)
        {
            Settle(entry.Id, reply);
            return;
        }
        if (_flushing)
        {
            if (id is not null && id == _salvage?.Id) _salvage = (id, reply);
            return; // a leftover's answer, which is what emptying the buffer is for
        }
        _log($"unexpected reply: {Wire.Text(reply)}");
        // The firmware answers one buffered command per terminator, so this reply was spent on
        // something left in its buffer, and the command that is waiting is still in there. End
        // the wait now (the caller empties the buffer) instead of sitting out the timeout.
        if (_pending.Count == 1)
        {
            var stale = _pending.Values.First();
            Settle(stale.Id, new DeviceException($"The Element IV answered an earlier command instead of {stale.Action}.", Fault.OutOfStep));
        }
    }

    /// <summary>
    /// Sends one command and resolves with its reply. Commands wait their turn and go out a set
    /// time apart. The product name and the ID are added here. Throws when the amp answers
    /// "Status": false.
    /// </summary>
    public async Task<JsonObject> Send(JsonObject command)
    {
        _queued++;
        var before = _chain;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _chain = done.Task;
        try
        {
            await before;
            return await Transact(command);
        }
        finally
        {
            done.SetResult();
            _queued--;
            TouchIdle();
        }
    }

    private async Task<JsonObject> Transact(JsonObject command)
    {
        // A reply spent on a leftover command means the amp has a backlog: empty it with bare
        // terminators. Our own command may be part of that backlog, in which case emptying it
        // runs the command; its answer is caught by its ID, and the command is sent again only
        // when the buffer ran dry without it. Sending it again blindly would apply a volume step twice.
        var action = Tree.AsText(command["Action"]) ?? "";
        var repeated = false;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return Checked(await Exchange(command), action);
            }
            catch (DeviceException problem)
            {
                // Commands go out one at a time, so any reply read since this one was sent is
                // something the amp produced in answer to our bytes. Replies are counted rather
                // than timed: a reply and the next command can fall into the same tick of the clock.
                var outOfStep = problem.Fault == Fault.OutOfStep || (problem.Fault == Fault.Timeout && _replies > problem.RepliesBefore);
                if (outOfStep && attempt < 2)
                {
                    _log($"the reply was for an earlier command; emptying the amp's buffer for {action}");
                    if (await DrainFor(problem.CommId!) is { } answer) return Checked(answer, action);
                    // Without an ID, or with the port gone, there is no telling whether a volume step ran.
                    if (action == "UpdateVolume" && (!CommId || _line is not { IsOpen: true })) throw;
                    continue;
                }
                if (problem.Fault is Fault.Closed or Fault.WriteFailed or Fault.BadReply && !repeated && action != "UpdateVolume")
                {
                    // The handle had gone stale (sleep, a cable pulled and put back) or the answer was
                    // garbled. Repeat, once, on a new connection if need be. Not for UpdateVolume: it
                    // is relative, so whoever asked has to look at the level first.
                    repeated = true;
                    _log($"{problem.Message} Repeating {action}.");
                    continue;
                }
                // Silence from an amp that has answered before: start the next command on a new connection.
                if (problem.Fault == Fault.Timeout && _everReplied) await Close();
                throw;
            }
        }
    }

    /// <summary>Empties the amp's buffer; resolves with the reply to command <paramref name="id"/> if that was still in there.</summary>
    private async Task<JsonObject?> DrainFor(string id)
    {
        _salvage = (id, null);
        try
        {
            await FlushDeviceBuffer(_line, Terminator, rounds: 8);
            return _salvage?.Reply;
        }
        finally { _salvage = null; }
    }

    private JsonObject Checked(JsonObject reply, string action)
    {
        _everReplied = true;
        Answered?.Invoke();
        if (reply["Status"] is JsonValue status && status.TryGetValue<bool>(out var ok) && !ok)
            throw new DeviceException($"The Element IV refused {action}: {Wire.Text(reply)}", Fault.Rejected);
        return reply;
    }

    /// <summary>One write and the one reply that belongs to it.</summary>
    private async Task<JsonObject> Exchange(JsonObject command)
    {
        var line = await EnsureOpen();
        var sinceLast = Now - _lastWrite;
        if (sinceLast < _timings.CommandSpacing.TotalMilliseconds)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(_timings.CommandSpacing.TotalMilliseconds - sinceLast));
            line = await EnsureOpen(); // the port can go during the wait; nothing is sent yet, so it is opened again
        }
        var id = $"ew-{++_sequence}";
        var action = Tree.AsText(command["Action"]) ?? "";
        var text = Wire.Text(Wire.Framed(command, CommId ? id : null)) + Terminator;

        // One task covers the whole exchange: the reply, the timeout, a failed write and a closed
        // port all end it through Settle.
        var answer = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rawBefore = _rawBytes;
        _pending[id] = new Pending(id, line, answer, _replies, action, AnyReply: !CommId);
        _ = Expire();
        _lastWrite = Now;
        _ = WriteIt();
        return await answer.Task;

        async Task Expire()
        {
            await Task.Delay(_timings.ReplyTimeout);
            Settle(id, new DeviceException($"No reply from the Element IV within {_timings.ReplyTimeout.TotalMilliseconds:0} ms ({action}); {_rawBytes - rawBefore} byte(s) received meanwhile.", Fault.Timeout));
        }

        async Task WriteIt()
        {
            if (await Write(line, text)) _lastWrite = Now;
            else Settle(id, new DeviceException($"Could not write to {PortPath}.", Fault.WriteFailed));
        }
    }

    // ---- The commands ------------------------------------------------------------------

    /// <summary>The level in a reply. A reply without one must not turn into "not a number": no ceiling holds against that.</summary>
    private static double LevelIn(JsonObject reply, string action) =>
        Tree.AsNumber(reply["Volume"]) ?? throw new DeviceException($"{action} came back without a volume: {Wire.Text(reply)}", Fault.BadReply);

    public async Task<double> GetVolume(string output) =>
        LevelIn(await Send(new JsonObject { ["Action"] = "GetVolume", ["OutputMode"] = Normalize(output) }), "GetVolume");

    /// <summary>A relative change, the only kind the amp knows: whole half decibels, at most ±10 dB. Resolves with the level it led to.</summary>
    public async Task<double> UpdateVolume(string output, double delta)
    {
        var step = Volume.ClampDelta(delta);
        if (step == 0) return await GetVolume(output);
        return LevelIn(await Send(new JsonObject { ["Action"] = "UpdateVolume", ["OutputMode"] = Normalize(output), ["Delta"] = step }), "UpdateVolume");
    }

    /// <summary>
    /// Walks an output to a level in steps of at most 10 dB, never above <paramref name="ceiling"/>.
    /// It goes by the levels the amp reports, not by its own sums. <paramref name="from"/> is the
    /// level if it has just been read; <paramref name="onStep"/> hears every level on the way.
    /// </summary>
    public async Task<double> SetVolume(string output, double target, double ceiling, double? from = null, Action<double>? onStep = null)
    {
        var goal = Math.Max(Volume.MinDb, Math.Min(Math.Min(ceiling, Volume.MaxDb), Volume.RoundHalf(target)));
        if (!double.IsFinite(goal)) throw new DeviceException($"{target} is not a level.", Fault.Refused);
        var level = from ?? await GetVolume(output);
        onStep?.Invoke(level);
        for (var i = 0; i < 30 && Math.Abs(goal - level) >= 0.5; i++)
        {
            var next = await UpdateVolume(output, goal - level);
            if (next == level) break; // a limit of the amp's own
            level = next;
            onStep?.Invoke(level);
        }
        return level;
    }

    public async Task<IReadOnlyList<JsonObject>> ListProfiles() =>
        (await Send(new JsonObject { ["Action"] = "ListProfiles" }))["Profiles"] is JsonArray profiles ? [.. profiles.OfType<JsonObject>()] : [];

    public Task<JsonObject> ActivateProfile(long id) => Send(new JsonObject { ["Action"] = "ActivateProfile", ["ProfileID"] = id });

    public Task<JsonObject> Describe() => Send(new JsonObject { ["Action"] = "Describe" });

    /// <summary>
    /// Changes settings. "Update" stores them for good; "Audition" applies them without writing to
    /// the amp's flash memory, for what is switched many times a day. The names are spelled the way
    /// JDS Labs' app sends them: the firmware refuses the lower-case ones of the protocol document.
    /// </summary>
    public Task<JsonObject> ApplySettings(JsonObject configuration, bool audition = false) =>
        Send(new JsonObject { ["Format Output"] = true, ["Action"] = audition ? "Audition" : "Update", ["Configuration"] = configuration.DeepClone() });

    public static string Normalize(string output) => output == Rca ? Rca : Headphone;
}

/// <summary>Commands as bytes on the wire.</summary>
internal static class Wire
{
    private static readonly JsonWriterOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// The command as it is sent: the product first and the ID last, around what the command itself
    /// says. Without an ID it is what JDS Labs' app sends: "Format Output" first and the product last.
    /// </summary>
    public static JsonObject Framed(JsonObject command, string? id)
    {
        var framed = new JsonObject();
        if (id is not null) framed["Product"] = ElementDevice.Product;
        else framed["Format Output"] = true;
        foreach (var (key, value) in command) framed[key] = value?.DeepClone();
        if (id is not null) framed["CommID"] = id;
        else framed["Product"] = ElementDevice.Product;
        return framed;
    }

    /// <summary>JSON the way JavaScript writes it: nothing escaped that does not have to be.</summary>
    public static string Text(JsonNode node)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, Plain)) node.WriteTo(writer);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
