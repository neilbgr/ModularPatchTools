using ModularPatchTools.Core.Catalog;
using ModularPatchTools.Diagram;
using ModularPatchTools.Diagram.Analysis;
using System.Text;
using System.Text.Json.Nodes;

namespace ModularPatchTools.Tests;

public class AtomicRigsTests
{
    /// <summary>A plain JSON patch: Atomic modules side by side on row 0 (3 HP each, from column 0), then any other module.</summary>
    private static PatchAnalysis Rig(string models, params (long From, int Output, long To, int Input)[] cables) => Rig(models, new Dictionary<int, JsonObject>(), cables);

    /// <param name="models">Space-separated models, one per 3 HP; "_" leaves a space, "VCO" is Fundamental's, a trailing "!" bypasses.</param>
    /// <param name="extra">Extra properties of the module at a given position (its params…).</param>
    private static PatchAnalysis Rig(string models, Dictionary<int, JsonObject> extra, params (long From, int Output, long To, int Input)[] cables)
    {
        JsonArray modules = new JsonArray();
        string[] slots = models.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] == "_")
            {
                continue;
            }
            string model = slots[i].TrimEnd('!');
            JsonObject module = new JsonObject
            {
                ["id"] = i + 1,
                ["plugin"] = model == "VCO" ? "Fundamental" : "Atomic",
                ["model"] = model,
                ["params"] = new JsonArray(),
                ["pos"] = new JsonArray { i * 3, 0 },
            };
            if (slots[i].EndsWith('!'))
            {
                module["bypass"] = true;
            }
            foreach ((string key, JsonNode? value) in extra.GetValueOrDefault(i) ?? new JsonObject())
            {
                module[key] = value?.DeepClone();
            }
            modules.Add(module);
        }
        JsonArray list = new JsonArray();
        long id = 1;
        foreach ((long from, int output, long to, int input) in cables)
        {
            list.Add(new JsonObject { ["id"] = id++, ["outputModuleId"] = from, ["outputId"] = output, ["inputModuleId"] = to, ["inputId"] = input });
        }
        JsonObject root = new JsonObject { ["version"] = "2.6.0", ["modules"] = modules, ["cables"] = list };
        return PatchDiagram.Analyze(Encoding.UTF8.GetBytes(root.ToJsonString()));
    }

    private static JsonObject Hz => new JsonObject { ["params"] = new JsonArray { new JsonObject { ["id"] = 0, ["value"] = 1.0 } } };

    private const int sequence = 1;
    private const int vOct = 0;

    [Fact]
    public void BondedModulesAreOneBoxNamedByTheirMembers()
    {
        PatchAnalysis patch = PatchDiagram.Analyze(File.ReadAllBytes(Fixtures.Path("Atomic1.vcv")));

        // CLK, four CVs and a SEQ: one box for the step sequencer, the CVs shown although no cable touches them.
        AnalyzedModule rig = Assert.Single(patch.Modules, m => m.Plugin == "Atomic");
        Assert.Equal("CLK · CV×4 · SEQ", rig.Title);
        Assert.Equal(Role.Time, rig.Role);
        Assert.Equal(new[] { "CLK", "CV 1", "CV 2", "CV 3", "CV 4", "SEQ" }, rig.Rig!.Members.Select(m => rig.Rig.Labels[m.Id]));
        Assert.Contains(patch.Cables, c => c.FromPort == "SEQ › Sequence" && c.Signal == SignalType.Pitch);
        Assert.Contains(patch.Cables, c => c.FromPort == "CLK › Clock" && c.Signal == SignalType.Gate);
    }

    [Fact]
    public void AGapASpaceABypassOrARigSplitTheBoxes()
    {
        static List<string> Titles(PatchAnalysis patch) => patch.Modules.Where(m => m.Rig is not null).Select(m => m.Title).ToList();

        // A GAP: one rig, two sides, each its own box.
        PatchAnalysis gap = Rig("CLK CV SEQ GAP CLK TRG SEQ");
        Assert.Equal(new[] { "CLK · CV · SEQ", "CLK · TRG · SEQ" }, Titles(gap));
        Assert.Equal("Atomic rig, side 2 of 2", gap.Modules.Single(m => m.Title == "CLK · TRG · SEQ").Rig!.Description);

        // A space, a bypassed module, another plugin's module: two rigs. Nothing bonds to a RIG's left.
        Assert.Equal(new[] { "CV×2", "CV · SEQ" }, Titles(Rig("CV CV _ CV SEQ")));
        Assert.Equal(new[] { "CV×2", "CV · SEQ" }, Titles(Rig("CV CV CV! CV SEQ")));
        Assert.Equal(new[] { "CV×2", "CV · SEQ" }, Titles(Rig("CV CV VCO CV SEQ")));
        Assert.Equal(new[] { "CV×2", "RIG · CV · SEQ" }, Titles(Rig("CV CV RIG CV SEQ")));
    }

    [Fact]
    public void ASeqGivesWhatItsBlockHolds()
    {
        // Triggers, notes once a QNT sets their scale, chords; plain CVs leave it to where they're patched.
        Assert.Equal(SignalType.Gate, Rig("CLK TRG TRG SEQ VCO", (4, sequence, 5, 2)).Cables.Single().Signal);
        Assert.Equal(SignalType.Pitch, Rig("CLK QNT ATN CV CV SEQ VCO", (6, sequence, 7, 2)).Cables.Single().Signal);
        Assert.Equal(SignalType.Pitch, Rig("CLK QNT QNT SEQ VCO", (4, sequence, 5, 2)).Cables.Single().Signal);
        Assert.Equal(SignalType.Pitch, Rig("CLK CV CV SEQ VCO", (4, sequence, 5, vOct)).Cables.Single().Signal);
        // Past a CLK, a MIX or another SEQ: two SEQs side by side step the same block.
        Assert.Equal(SignalType.Gate, Rig("TRG TRG CLK SEQ SEQ VCO", (5, sequence, 6, 2)).Cables.Single().Signal);
    }

    [Fact]
    public void CurvesMakeAnLfoAWaveshaperOrASound()
    {
        // Clocked in BPM: an LFO or an envelope.
        PatchAnalysis lfo = Rig("CLK CRV SEQ VCO", (3, sequence, 4, 2));
        Assert.Equal((Role.Controller, SignalType.Cv), (lfo.Modules.Single(m => m.Rig is not null).Role, lfo.Cables.Single().Signal));

        // Clocked in Hz: an oscillator, and CLK's own jacks are V/OCT and PHASE.
        PatchAnalysis oscillator = Rig("CLK CRV SEQ VCO", new Dictionary<int, JsonObject> { [0] = Hz }, (3, sequence, 4, 2), (4, 0, 1, 0));
        Assert.Equal(Role.Source, oscillator.Modules.Single(m => m.Rig is not null).Role);
        Assert.Equal(SignalType.Audio, oscillator.Cables.Single(c => c.FromPort == "SEQ › Sequence").Signal);
        Assert.Equal("CLK › V/Oct", oscillator.Cables.Single(c => c.Cable.From.ModuleId == 4).ToPort);

        // Nothing clocking it and a signal driving its phase: a waveshaper.
        PatchAnalysis shaper = Rig("CRV CRV SEQ VCO", (4, 0, 3, AtomicRigs.SeqPhaseInput));
        Assert.Equal(Role.Modifier, shaper.Modules.Single(m => m.Rig is not null).Role);
        Assert.Equal(SignalType.Audio, Rig("CRV CRV SEQ VCO", (4, 0, 3, AtomicRigs.SeqPhaseInput), (3, sequence, 4, 2)).Cables.Single(c => c.FromPort == "SEQ › Sequence").Signal);
    }

    [Fact]
    public void ClockInHzIsAnOscillatorOnBothOutputs()
    {
        // In Hz, Clock is a square at the cycle's rate (Clock.cpp), not a gate.
        PatchAnalysis patch = Rig("CLK VCO", new Dictionary<int, JsonObject> { [0] = Hz }, (1, 1, 2, 2));
        Assert.Equal(SignalType.Audio, patch.Cables.Single().Signal);
    }

    [Fact]
    public void CablesBetweenMembersStayInsideTheBox()
    {
        // A SEQ's end of cycle resetting its neighbour: inside the box, neither a link nor a feedback loop.
        PatchAnalysis patch = Rig("CLK TRG SEQ SEQ", (3, 0, 4, 3));

        Assert.Empty(patch.Cables);
        Assert.Empty(patch.Loops);
        AnalyzedCable inside = Assert.Single(patch.InsideCables);
        Assert.Equal(("SEQ 1 › End of cycle", "SEQ 2 › Reset", SignalType.Gate), (inside.FromPort, inside.ToPort, inside.Signal));
    }

    [Fact]
    public void LoneAtomicModulesKeepTheirOwnRoles()
    {
        // Tagged "Visual" (their screens), yet a mixer and an attenuverter, not displays.
        PatchAnalysis patch = Rig("CV CV GAP MIX _ ATN", (1, 0, 4, 0), (4, 0, 6, 2));

        Assert.Equal(Role.Mixer, patch.Modules.Single(m => m.Title == "MIX").Role);
        Assert.Equal(Role.Modifier, patch.Modules.Single(m => m.Title == "ATN").Role);
    }
}