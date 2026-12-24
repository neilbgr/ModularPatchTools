using ModularPatchTools.Core.Catalog;
using ModularPatchTools.Core.Patch;
using System.Runtime.CompilerServices;

namespace ModularPatchTools.Diagram.Analysis;

/// <summary>Horizontal bands of the diagram, top to bottom: the order a patch is explained in, reversed.</summary>
public enum Band
{
    /// <summary>Performance: host MIDI/CV/audio inputs and controls played live (pads, joystick): what the musician (or the DAW) sends into the patch, and what relays it (keyboard zones…).</summary>
    External,
    Time,
    Pitch,
    Modulation,
    Voice,
    Bus,
    /// <summary>Scopes and displays: last, out of the signal flow.</summary>
    Monitor,
}

/// <param name="InsertOf">Module this one is patched into as an insert or send/return effect (drawn under it).</param>
public sealed record AnalyzedModule(
    PatchModule Module,
    string Title,
    string Plugin,
    Role Role,
    Band Band,
    int? Voice,
    long? InsertOf)
{
    /// <summary>Docked expanders folded into this module (see <see cref="ExpanderChains"/>), by name.</summary>
    public IReadOnlyList<string> Expanders { get; init; } = Array.Empty<string>();

    /// <summary>What it does within its role: filter, VCA, envelope, LFO…</summary>
    public ModuleFunction Function { get; init; }

    /// <summary>Described in the user's own catalog (see <see cref="UserCatalog"/>).</summary>
    public bool UserDefined { get; init; }

    /// <summary>The sequencer track this output panel plays, part of its title (see <see cref="SequencerTracks"/>).</summary>
    public string? Track { get; init; }

    /// <summary>What its sequencer track, or its mixer, does that no cable shows, one fact per line.</summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

    /// <summary>The note effects its track plays through: "Arpeggiator → Echo".</summary>
    public string? NoteEffects { get; init; }

    /// <summary>The title without its track: "Track Out" for "Track Out · Bass #2".</summary>
    public string TitleWithoutTrack => Track is null ? Title : Title[..Title.LastIndexOf($" · {Track}", StringComparison.Ordinal)];

    /// <summary>The Atomic rig side this box stands for, its bonded members folded into it (see <see cref="AtomicRigs"/>).</summary>
    public AtomicSide? Rig { get; init; }
}

/// <summary>
/// A module the catalog can't fully explain: ports known only by number, or a role guessed from its name.
/// Inputs/Outputs: how many ports of each side the patch's cables show at least (highest index used + 1).
/// </summary>
public sealed record UncataloguedModule(string Key, string Name, int Inputs, int Outputs, bool PortsUnknown, bool RoleGuessed, bool Published);

/// <param name="Layer">Which teaching layer shows this cable: audio, pitch, modulation or time.</param>
public sealed record AnalyzedCable(
    PatchCable Cable,
    string FromPort,
    string ToPort,
    SignalType Signal,
    string SuggestedIntent)
{
    /// <summary>For a programmable modulation input: the knobs it moves and how much.</summary>
    public IReadOnlyList<ModRoute> Routes { get; init; } = Array.Empty<ModRoute>();
}

/// <summary>One cell of a modulation matrix: the knob moved and the attenuverter depth (-1..1).</summary>
public sealed record ModRoute(string Target, double Depth)
{
    public override string ToString() => $"{Target} {Depth * 100:+0;-0}%";
}

/// <param name="PitchOrigin">Title of the module the voice's notes ultimately come from (sequencer, MIDI…), if any.</param>
public sealed record Voice(int Index, IReadOnlyList<long> ModuleIds, string Sources, string? PitchOrigin)
{
    /// <summary>The name of the sequencer track it plays, if known; numbered when several voices share one.</summary>
    public string? Track { get; init; }

    /// <summary>The track's name is the one of its <see cref="PitchOrigin"/>, which needn't be repeated.</summary>
    public bool TrackIsOrigin { get; init; }

    /// <summary>"Take 5" when it plays a named track, "Voice 1" otherwise.</summary>
    public string Label => Track ?? $"Voice {Index + 1}";

    public string Name => $"{Label}: {Description}";

    /// <summary>"LVCO ← ADDR-SEQ": its sources and where their notes come from.</summary>
    public string Description => PitchOrigin is null || TrackIsOrigin ? Sources : $"{Sources} ← {PitchOrigin}";
}

public sealed record PatchAnalysis(
    PatchDocument Patch,
    IReadOnlyList<AnalyzedModule> Modules,
    IReadOnlyList<AnalyzedCable> Cables,
    IReadOnlyList<Voice> Voices,
    IReadOnlyList<string> Diagnostics)
{
    // Built once per module list, outside the record so equality and "with" copies are unaffected.
    private static readonly ConditionalWeakTable<IReadOnlyList<AnalyzedModule>, Dictionary<long, AnalyzedModule>> indexes = new ConditionalWeakTable<IReadOnlyList<AnalyzedModule>, Dictionary<long, AnalyzedModule>>();

    public AnalyzedModule Module(long id) =>
        indexes.GetValue(Modules, Index).TryGetValue(id, out AnalyzedModule? module) ? module : throw new KeyNotFoundException($"No module {id} in the analysis");

    private static Dictionary<long, AnalyzedModule> Index(IReadOnlyList<AnalyzedModule> modules)
    {
        Dictionary<long, AnalyzedModule> index = new Dictionary<long, AnalyzedModule>(modules.Count);
        foreach (AnalyzedModule module in modules)
        {
            index.TryAdd(module.Module.Id, module);
        }
        return index;
    }

    /// <summary>
    /// Feedback loops (cross-modulation, audio feedback…): modules that all feed each other, in rack order. A loop of one
    /// module is a module patched into itself.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<long>> Loops { get; init; } = Array.Empty<IReadOnlyList<long>>();

    /// <summary>"LVCO ⇄ VCF #2", "VCO, VCF, VCA", or "LVCO ↺ itself ('Saw' → 'FM')" for a module patched into itself.</summary>
    public string DescribeLoop(IReadOnlyList<long> loop)
    {
        if (loop.Count == 1)
        {
            IEnumerable<string> self = Cables.Where(c => c.Cable.From.ModuleId == loop[0] && c.Cable.To.ModuleId == loop[0]).Select(c => $"'{c.FromPort}' → '{c.ToPort}'");
            return $"{Module(loop[0]).Title} ↺ itself ({string.Join(", ", self)})";
        }
        return string.Join(loop.Count == 2 ? " ⇄ " : ", ", loop.Select(id => Module(id).Title));
    }

    /// <summary>"Plugin/Model" of the published modules (VCV Library) whose port names the catalog lacks: worth reporting.</summary>
    public IReadOnlyList<string> MissingPortNames { get; init; } = Array.Empty<string>();

    /// <summary>Modules worth describing in a user catalog, one per "Plugin/Model", in key order.</summary>
    public IReadOnlyList<UncataloguedModule> Uncatalogued { get; init; } = Array.Empty<UncataloguedModule>();

    /// <summary>
    /// Cables between two members of one Atomic rig side: inside its box, so neither a link of the diagram nor a feedback
    /// loop. Both ends name the box (<see cref="PatchCable.From"/> and To are its id), their ports the members.
    /// </summary>
    public IReadOnlyList<AnalyzedCable> InsideCables { get; init; } = Array.Empty<AnalyzedCable>();
}