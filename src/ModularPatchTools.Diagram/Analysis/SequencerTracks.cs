using ModularPatchTools.Core.Catalog;
using ModularPatchTools.Core.Patch;
using System.Globalization;

namespace ModularPatchTools.Diagram.Analysis;

/// <summary>
/// Tessera's Roll is a sequencer and a mixer in one: its tracks play notes and automation out of panels bound to them
/// (Track Out, Drum Out, Auto Out), and the sound comes back into the same panels, to be mixed inside Roll and leave by
/// its MAIN jacks. No cable says any of it. Here:
///  - each panel is told its track, as Tessera finds it (a Roll whose id changed is found by its own name);
///  - every audio jack of Roll and its panels moves to one box, the Roll's mixer: voices end there, an effect patched
///    between a panel's OUT and IN is a send/return of it, and the sequencer isn't part of a feedback loop;
///  - what the tracks hold (note effects, automation, levels, sends) is put in words.
/// A panel following the selected track, or whose track or Roll is gone, is left as it is.
/// </summary>
public sealed class SequencerTracks
{
    private const string trackOut = "TrackOut";
    private const string drumOut = "DrumOut";
    private const string autoOut = "AutoOut";
    private const int drumJacks = 8;

    /// <summary>The track a panel plays; a null track is the master.</summary>
    private sealed record Bound(PatchModule Roll, SequencerSong Song, SequencerTrack? Track);

    private readonly Dictionary<long, Bound> boundTo = new Dictionary<long, Bound>();
    private readonly Dictionary<PortRef, long> panelOf = new Dictionary<PortRef, long>();
    private readonly Dictionary<long, PatchModule> modules = new Dictionary<long, PatchModule>();

    public SequencerTracks(PatchDocument patch)
    {
        List<PatchModule> rolls = patch.Modules.Where(m => m.Song is not null).ToList();
        if (rolls.Count == 0)
        {
            Patch = patch;
            return;
        }
        foreach (PatchModule panel in patch.Modules)
        {
            if (panel.TrackBinding is TrackBinding { FollowsSelected: false } binding && Find(rolls, binding) is Bound bound)
            {
                boundTo[panel.Id] = bound;
            }
        }
        Patch = SplitMixers(patch with { Modules = patch.Modules.Select(Labeled).ToList() });
        foreach (PatchModule module in Patch.Modules)
        {
            modules.TryAdd(module.Id, module);
        }
    }

    /// <summary>The patch with each Roll's mixer as a module of its own.</summary>
    public PatchDocument Patch { get; }

    /// <summary>The name of the track this panel plays, if it has one.</summary>
    public string? Of(long panel) => boundTo.TryGetValue(panel, out Bound? bound) ? bound.Track is null ? "Master" : Named(bound.Track.Name) : null;

    /// <summary>The same, for naming a voice: the master is where voices end, not one of them.</summary>
    public string? ForVoice(long panel) => boundTo.GetValueOrDefault(panel)?.Track is null ? null : Of(panel);

    /// <summary>The panel whose jack this input of a mixer is; null for Roll's own.</summary>
    public long? PanelAt(PortRef mixerInput) => panelOf.TryGetValue(mixerInput, out long panel) ? panel : null;

    /// <summary>Whether a Roll drives one of these modules: then it's worth showing even without a cable of its own.</summary>
    public bool Drives(long roll, IReadOnlySet<long> panels) => boundTo.Any(b => b.Value.Roll.Id == roll && panels.Contains(b.Key));

    /// <summary>What a jack carries, when it doesn't depend on its name (a lane or a drum can be called "Gate").</summary>
    public SignalType? Gives(PortRef output)
    {
        if (modules.GetValueOrDefault(output.ModuleId) is not PatchModule module)
        {
            return null;
        }
        return module.Mixer is not null ? SignalType.Audio : !boundTo.ContainsKey(module.Id) ? null : module.Model switch
        {
            autoOut => SignalType.Cv,
            trackOut => output.PortId switch { 0 => SignalType.Pitch, 1 => SignalType.Gate, _ => SignalType.Cv },
            drumOut => output.PortId <= drumJacks ? SignalType.Gate : output.PortId >= 37 ? SignalType.Pitch : SignalType.Cv,
            _ => null,
        };
    }

    /// <summary>What moves the knob at the other end of a CV jack: the automation lanes on it, "velocity"… Null when unknown.</summary>
    public string? Mover(PortRef output)
    {
        if (boundTo.GetValueOrDefault(output.ModuleId)?.Track is not SequencerTrack track)
        {
            return null;
        }
        switch (modules[output.ModuleId].Model)
        {
            case autoOut:
                return LaneName(track, output.PortId);
            case trackOut when output.PortId == 6:
            case drumOut when output.PortId == 10:
                List<string> lanes = Enumerable.Range(0, 8).Select(i => LaneName(track, i)).OfType<string>().ToList();
                return lanes.Count > 0 ? string.Join(" + ", lanes) : null;
            case trackOut:
                return output.PortId switch { 2 => "velocity", 3 => "release velocity", 4 => "timbre", 5 => "pressure", _ => null };
            case drumOut:
                return output.PortId switch { 9 or >= 11 and <= 18 => "velocity", 19 or >= 21 and <= 28 => "timbre", 20 or >= 29 and <= 36 => "pressure", _ => null };
            default:
                return null;
        }
    }

    /// <summary>The note effects of a panel's track, in order: "Arpeggiator → Echo".</summary>
    public string? Effects(long panel) => boundTo.GetValueOrDefault(panel)?.Track is SequencerTrack track && track.Devices.Any(d => d.On)
        ? string.Join(" → ", track.Devices.Where(d => d.On).Select(NameOf)) : null;

    /// <summary>What the sequencer does here that no cable shows, one fact per line.</summary>
    /// <param name="titleOf">The title of a module of the diagram, null for one it doesn't show.</param>
    public IReadOnlyList<string> Notes(PatchModule module, Func<long, string?> titleOf)
    {
        if (module.Mixer is MixerPorts mixer)
        {
            return MixerNotes(modules[mixer.SequencerId].Song!);
        }
        if (module.Song is SequencerSong song)
        {
            return new[] { $"tracks: {string.Join(", ", song.Tracks.Select((t, i) => Label(song, t)))}" };
        }
        return boundTo.TryGetValue(module.Id, out Bound? bound) && bound.Track is SequencerTrack track ? TrackNotes(bound.Song, track, titleOf) : Array.Empty<string>();
    }

    private static Bound? Find(List<PatchModule> rolls, TrackBinding binding)
    {
        PatchModule? roll = rolls.FirstOrDefault(r => r.Id == binding.SourceId)
            ?? rolls.FirstOrDefault(r => binding.SourceName.Length > 0 && r.Song!.Name == binding.SourceName);
        if (roll?.Song is not SequencerSong song)
        {
            return null;
        }
        SequencerTrack? track = song.Tracks.FirstOrDefault(t => t.Id == binding.Track);
        return track is not null || binding.Track == song.MasterId ? new Bound(roll, song, track) : null;
    }

    /// <summary>The panel with the names it shows by its jacks: Auto Out's lanes, Drum Out's drums.</summary>
    private PatchModule Labeled(PatchModule panel)
    {
        if (boundTo.GetValueOrDefault(panel.Id)?.Track is not SequencerTrack track)
        {
            return panel;
        }
        IEnumerable<string?> Labels(Func<int, string?> name) => Enumerable.Range(0, 8).Select(name);
        return panel.Model switch
        {
            autoOut => panel with { Labels = Labels(i => LaneName(track, i)).Select(n => n ?? "").ToList() },
            drumOut => panel with { Labels = Labels(i => DrumName(track, i)).Select(n => n ?? "").ToList() },
            _ => panel,
        };
    }

    private PatchDocument SplitMixers(PatchDocument patch)
    {
        Dictionary<long, PatchModule> byId = new Dictionary<long, PatchModule>();
        foreach (PatchModule module in patch.Modules)
        {
            byId.TryAdd(module.Id, module);
        }
        long nextId = 1;
        long FreeId()
        {
            while (byId.ContainsKey(nextId))
            {
                nextId++;
            }
            return nextId++;
        }

        Dictionary<long, (long Id, List<string> Inputs, List<string> Outputs)> mixers = new Dictionary<long, (long, List<string>, List<string>)>();
        Dictionary<(PortRef Port, bool Input), PortRef> moved = new Dictionary<(PortRef, bool), PortRef>();
        PortRef Move(PortRef port, bool input)
        {
            if (!byId.TryGetValue(port.ModuleId, out PatchModule? module) || AudioJack(module, port.PortId, input) is not string jack)
            {
                return port;
            }
            if (moved.TryGetValue((port, input), out PortRef? known))
            {
                return known;
            }
            bool panel = boundTo.TryGetValue(module.Id, out Bound? bound);
            long roll = bound?.Roll.Id ?? module.Id;
            if (!mixers.TryGetValue(roll, out (long Id, List<string> Inputs, List<string> Outputs) mixer))
            {
                mixers[roll] = mixer = (FreeId(), new List<string>(), new List<string>());
            }
            List<string> names = input ? mixer.Inputs : mixer.Outputs;
            names.Add(panel ? $"{jack} · {(bound!.Track is null ? "Master" : Label(bound.Song, bound.Track))}" : jack);
            PortRef there = new PortRef(mixer.Id, names.Count - 1);
            moved[(port, input)] = there;
            if (panel && input)
            {
                panelOf[there] = module.Id;
            }
            return there;
        }
        List<PatchCable> cables = patch.Cables.Select(c => c with { From = Move(c.From, input: false), To = Move(c.To, input: true) }).ToList();
        return patch with
        {
            Cables = cables,
            Modules = patch.Modules.SelectMany(m => ReferenceEquals(byId[m.Id], m) && mixers.TryGetValue(m.Id, out (long Id, List<string> Inputs, List<string> Outputs) mixer)
                ? new[] { m, new PatchModule(mixer.Id, m.Plugin, m.Model, m.Column, m.Row) { Mixer = new MixerPorts(m.Id, mixer.Inputs, mixer.Outputs) } }
                : new[] { m }).ToList(),
        };
    }

    /// <summary>The name of a jack that carries sound to or from a Roll's mixer, null for the others.</summary>
    private string? AudioJack(PatchModule module, int port, bool input)
    {
        string Side(int first) => port == first ? "left" : "right";
        if (module.Song is not null)
        {
            return input ? port is 10 or 11 ? $"Audio IN {Side(10)}" : null : port is 6 or 7 ? $"MAIN {Side(6)}" : null;
        }
        if (!boundTo.TryGetValue(module.Id, out Bound? bound))
        {
            return null;
        }
        return module.Model switch
        {
            trackOut => input ? port is 0 or 1 ? $"IN {Side(0)}" : null : port is 7 or 8 ? $"OUT {Side(7)}" : null,
            drumOut when input => port is 8 or 9 ? $"Kit IN {Side(8)}"
                : port is >= 0 and < drumJacks ? $"{(bound.Track is SequencerTrack drums ? DrumName(drums, port) : null) ?? $"Lane {port + 1}"} audio" : null,
            drumOut => port is 46 or 47 ? $"Kit OUT {Side(46)}" : null,
            _ => null,
        };
    }

    private static List<string> TrackNotes(SequencerSong song, SequencerTrack track, Func<long, string?> titleOf)
    {
        List<string> lines = new List<string>
        {
            $"{(track.Type.Length > 0 ? UserCatalog.Clean(track.Type) : "instrument")} track, {(track.Voices == 0 ? "as many voices as it needs" : track.Voices == 1 ? "1 voice" : $"{track.Voices} voices")}",
        };
        if (track.Listen == "external")
        {
            lines.Add("also plays the notes coming in from MIDI or the RECORD jacks");
        }
        else if (track.ListenTrack is long id && song.Tracks.FirstOrDefault(t => t.Id == id) is SequencerTrack heard)
        {
            lines.Add($"also plays the notes of {Label(song, heard)}, {(track.Listen == "trackBefore" ? "before" : "after")} its note effects");
        }
        if (track.Devices.Count > 0)
        {
            lines.Add($"note effects: {string.Join(" → ", track.Devices.Select(d => d.On ? NameOf(d) : $"{NameOf(d)} (off)"))}");
        }
        if (track.ClipEffects)
        {
            lines.Add("some clips play through note effects of their own");
        }
        string Knobs(IEnumerable<long> turned) => string.Join(", ", turned.Distinct().Select(m => $"a knob of {titleOf(m) ?? "a module without cables"}"));
        foreach (TrackModulator modulator in track.Modulators)
        {
            lines.Add($"modulator: {Named(modulator.Name) ?? "unnamed"}{(modulator.KnobModules.Count > 0 ? $", turns {Knobs(modulator.KnobModules)} without a cable" : "")}");
        }
        foreach ((TrackLane lane, bool inClip) in track.Lanes.Select(l => (l, false)).Concat(track.ClipLanes.DistinctBy(l => (l.Name, l.Output, l.Drive, l.SettingOf)).Select(l => (l, true))))
        {
            string target = lane.SettingOf is long setting ? $"a setting of {SettingOwner(track, setting)}" : lane.Drive switch
            {
                "pitch" => "pitch bend",
                "pressure" => "pressure",
                "volume" => "the fader",
                "pan" => "the pan",
                "send" => $"the send to {(song.Tracks.FirstOrDefault(t => t.Id == lane.SendTo) is SequencerTrack to ? Label(song, to) : "a missing track")}",
                _ => FormattableString.Invariant($"AUTO {lane.Output + 1} ({lane.Min:0.#} to {lane.Max:0.#} V)"),
            };
            lines.Add($"{(inClip ? "clip automation" : "automation")}: {Named(lane.Name) ?? "unnamed"} → {target}"
                + (lane.KnobModules.Count > 0 ? $", turns {Knobs(lane.KnobModules)} without a cable" : "") + (lane.Mute ? " (muted)" : ""));
        }
        return lines;
    }

    private static List<string> MixerNotes(SequencerSong song)
    {
        List<string> lines = new List<string>();
        foreach (SequencerTrack track in song.Tracks)
        {
            SequencerGroup? group = song.Groups.FirstOrDefault(g => g.Tracks.Contains(track.Id));
            string goesTo = track.ToMaster ? $"to {(group is null ? "Master" : Named(group.Name) ?? "its group")}" : "sends only";
            string sends = string.Join("", track.Sends.Select(s =>
                $", {(s.From == "lane" ? $"{DrumName(track, s.Lane) ?? $"lane {s.Lane + 1}"} " : s.From.Length > 0 ? "part of it " : "")}sent to "
                + $"{(song.Tracks.FirstOrDefault(t => t.Id == s.To) is SequencerTrack to ? Label(song, to) : "a missing track")} at {Decibels(s.Db)}{(s.PreFader ? " (pre-fader)" : "")}"));
            lines.Add($"{Label(song, track)}: {Decibels(track.VolumeDb)} {goesTo}{sends}{(track.Mute ? " (muted)" : "")}");
        }
        lines.AddRange(song.Groups.Select(g => $"group {Named(g.Name) ?? "unnamed"}: {Decibels(g.VolumeDb)} to Master"));
        lines.Add($"Master: {Decibels(song.MasterDb)}");
        return lines;
    }

    private static string Decibels(double db) => db <= -100 ? "-inf dB" : db.ToString("0.0", CultureInfo.InvariantCulture) + " dB";

    private static string SettingOwner(SequencerTrack track, long id) =>
        track.Devices.FirstOrDefault(d => d.Id == id) is TrackDevice device ? NameOf(device)
        : Named(track.Modulators.FirstOrDefault(m => m.Id == id)?.Name ?? "") ?? "a note effect";

    /// <summary>A track's name, or its place in the song when it has none.</summary>
    private static string Label(SequencerSong song, SequencerTrack track) =>
        Named(track.Name) ?? $"Track {song.Tracks.TakeWhile(t => t.Id != track.Id).Count() + 1}";

    /// <summary>The name its author gave a note effect, or its type: "noteLength" is a Note Length.</summary>
    private static string NameOf(TrackDevice device)
    {
        if (Named(device.Name) is string name)
        {
            return name;
        }
        string words = System.Text.RegularExpressions.Regex.Replace(UserCatalog.Clean(device.Type), "(?<=[a-z])(?=[A-Z])", " ");
        return words.Length > 0 ? char.ToUpperInvariant(words[0]) + words[1..] : "note effect";
    }

    /// <summary>The lane on an AUTO channel: the track's own, else the first one its clips have there.</summary>
    private static string? LaneName(SequencerTrack track, int output) =>
        track.Lanes.Concat(track.ClipLanes).Where(l => l.OnAutoJack && l.Output == output).Select(l => Named(l.Name)).FirstOrDefault(n => n is not null);

    private static string? DrumName(SequencerTrack track, int output) =>
        track.DrumLanes.Where(l => l.Output == output).Select(l => Named(l.Name)).FirstOrDefault(n => n is not null);

    private static string? Named(string name) => UserCatalog.Clean(name) is { Length: > 0 } clean ? clean : null;
}