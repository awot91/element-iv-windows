using System.Text.Json.Nodes;

namespace ElementIV.Serial;

/// <summary>
/// Finds out, on the amp itself, how this firmware wants settings written, and puts everything
/// back. JDS Labs' document shows settings written as plain values but does not say whether a
/// patch may hold a single setting, nor whether "Audition" works outside the EQ. It runs once
/// per firmware; the answer is remembered.
/// </summary>
public static class SelfTest
{
    public sealed record Result(Capabilities Capabilities, string? Firmware, IReadOnlyList<(string Name, bool Ok, string Detail)> Steps);

    public static async Task<Result> Run(ElementDevice device, Action<string> log)
    {
        var steps = new List<(string Name, bool Ok, string Detail)>();
        void Step(string name, bool ok, string detail = "")
        {
            steps.Add((name, ok, detail));
            log($"self-test: {name}: {(ok ? "OK" : "FAILED")}{(detail.Length > 0 ? $" ({detail})" : "")}");
        }
        async Task<string?> TryApply(JsonObject patch, bool audition)
        {
            try
            {
                await device.ApplySettings(patch, audition);
                return null;
            }
            catch (DeviceException problem) when (problem.Fault == Fault.Rejected) { return problem.Message; }
        }
        async Task<JsonNode?> Described() => (await device.Describe())["Configuration"];

        var first = await device.Describe();
        var firmware = Tree.AsText(first["Firmware"]);
        var tree = first["Configuration"];
        var uiBefore = Tree.StripToCurrents(Tree.Node(tree, ["UI"]));
        var contrast = Tree.Current(tree, Tree.ScreenContrast)?.DeepClone();

        // 1. May a patch hold a single setting, and do its neighbours stay as they are? Tried by
        //    writing the screen contrast with the value it already has.
        bool? partial = null;
        var form = ValueForm.Bare;
        if (contrast is not null)
        {
            foreach (var candidate in new[] { ValueForm.Bare, ValueForm.Current })
            {
                var name = $"one setting alone ({(candidate == ValueForm.Bare ? "plain" : "wrapped")} value)";
                if (await TryApply(Tree.LeafPatch(Tree.ScreenContrast, contrast.DeepClone(), candidate), audition: false) is { } refusal)
                {
                    Step(name, false, refusal);
                    continue;
                }
                tree = await Described();
                var same = JsonNode.DeepEquals(Tree.StripToCurrents(Tree.Node(tree, ["UI"])), uiBefore);
                Step(name, same, same ? "its neighbours are untouched" : "its neighbours changed");
                if (same)
                {
                    (partial, form) = (true, candidate);
                    break;
                }
                // The neighbours changed: put them back by writing the whole group as it was.
                await TryApply(Tree.Nested(["UI"], uiBefore?.DeepClone()), audition: false);
                tree = await Described();
            }
            if (partial is null)
            {
                var refusal = await TryApply(Tree.GroupPatch(tree, Tree.ScreenContrast, contrast.DeepClone(), ValueForm.Bare), audition: false);
                Step("the whole group at once", refusal is null, refusal ?? "");
                partial = false;
            }
        }
        var caps = new Capabilities { PartialUpdates = partial ?? true, ValueForm = form };

        // 2. Does "Audition" apply a setting that is not EQ? Tried with the output offset, which is
        //    what mute uses: all the way down and back. This is the half second of silence.
        var output = Tree.Text(tree, Tree.OutputMode) is ElementDevice.Rca ? ElementDevice.Rca : ElementDevice.Headphone;
        var offsetPath = Tree.OutputOffset(output);
        var audition = false;
        if (Tree.Number(tree, offsetPath) is { } offsetBefore)
        {
            if (await TryApply(Tree.Patch(tree, offsetPath, Volume.MuteOffsetDb, caps), audition: true) is { } refusal)
            {
                Step("Audition for the output offset", false, refusal);
            }
            else
            {
                tree = await Described();
                var applied = Tree.Number(tree, offsetPath) == Volume.MuteOffsetDb;
                var back = await TryApply(Tree.Patch(tree, offsetPath, offsetBefore, caps), audition: true);
                tree = await Described();
                var restored = Tree.Number(tree, offsetPath) == offsetBefore;
                audition = applied && back is null && restored;
                Step("Audition for the output offset", audition, $"applied={applied} restored={restored}");
            }
            if (Tree.Number(tree, offsetPath) != offsetBefore)
            {
                await TryApply(Tree.Patch(tree, offsetPath, offsetBefore, caps), audition: false);
                tree = await Described();
                Step("the output offset put back with Update", Tree.Number(tree, offsetPath) == offsetBefore);
            }
        }
        else
        {
            Step("Audition for the output offset", false, "this firmware lists no output offset");
        }

        // The output switch itself is not tried: it is the same kind of write as step 1, and
        // switching outputs blind could put sound on headphones at full level.
        caps = caps with { Audition = audition };
        if (steps.Count > 0 && steps.All(step => !step.Ok))
        {
            // Nothing was accepted, so nothing was learnt: stay with what JDS Labs' own app does.
            log("self-test: the amp accepted no settings write at all; keeping the usual conventions");
            caps = new Capabilities();
        }
        return new Result(caps, firmware, steps);
    }
}
