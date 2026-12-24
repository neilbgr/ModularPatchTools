namespace ModularPatchTools.Core.Patch;

/// <summary>One module instance placed in the rack. Column is in HP, Row is the rack row.</summary>
public sealed record PatchModule(long Id, string Plugin, string Model, int Column, int Row)
{
    public string CatalogKey => $"{Plugin}/{Model}";

    /// <summary>Knob/switch values by param id (only needed for modulation matrices, so empty by default).</summary>
    public IReadOnlyDictionary<int, double> Params { get; init; } = new Dictionary<int, double>();

    /// <summary>Modules docked on each side, as saved by Rack 2: what lets an expander talk to its base.</summary>
    public long? LeftModuleId { get; init; }

    public long? RightModuleId { get; init; }

    /// <summary>MIDI note (gate modules) or controller number (CC modules) learned by each cell, -1 when unassigned.</summary>
    public IReadOnlyList<int> LearnedNotes { get; init; } = Array.Empty<int>();

    public IReadOnlyList<int> LearnedCcs { get; init; } = Array.Empty<int>();

    /// <summary>
    /// Labels typed on the panel, "" when left blank: one per fader (data.faders) or button (data.buttons), or the
    /// module's single data.label (Aluminium's PadX).
    /// </summary>
    public IReadOnlyList<string> Labels { get; init; } = Array.Empty<string>();

    /// <summary>Bypassed in Rack (⌘-E): saved as "bypass": true.</summary>
    public bool Bypassed { get; init; }

    /// <summary>Module this one receives from without a cable (data.srcId: a Venom Bay Output's source Bay Input), if any.</summary>
    public long? LinkedSourceId { get; init; }

    /// <summary>The track a Tessera output panel (Track Out, Drum Out, Auto Out) plays, if this is one.</summary>
    public TrackBinding? TrackBinding { get; init; }

    /// <summary>The song of a Tessera Roll, if this is one.</summary>
    public SequencerSong? Song { get; init; }

    /// <summary>Set on the box standing for a sequencer's own mixer: not a module of the patch, the audio side of one.</summary>
    public MixerPorts? Mixer { get; init; }
}

/// <summary>The jacks of a sequencer's mixer, gathered from the sequencer and its output panels.</summary>
public sealed record MixerPorts(long SequencerId, IReadOnlyList<string> Inputs, IReadOnlyList<string> Outputs);

/// <summary>Which sequencer and track an output panel follows, without a cable.</summary>
/// <param name="SourceName">The sequencer's own name: finds it when its id changed (an imported or pasted patch).</param>
/// <param name="FollowsSelected">Plays whatever track is selected in the editor: no track of its own.</param>
public sealed record TrackBinding(long SourceId, string SourceName, long Track, bool FollowsSelected);

/// <summary>A port on a module: Output ports are cable sources, Input ports are cable destinations.</summary>
public sealed record PortRef(long ModuleId, int PortId);

/// <summary>A cable from an output port to an input port. Color is the raw "#rrggbb" string, if any.</summary>
public sealed record PatchCable(long Id, PortRef From, PortRef To, string? Color);

public sealed record PatchDocument(string? RackVersion, IReadOnlyList<PatchModule> Modules, IReadOnlyList<PatchCable> Cables)
{
    public PatchModule Module(long id) => Modules.First(m => m.Id == id);
}