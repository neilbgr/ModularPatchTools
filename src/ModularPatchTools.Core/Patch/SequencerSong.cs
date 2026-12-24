using System.Text.Json.Nodes;

namespace ModularPatchTools.Core.Patch;

/// <summary>
/// What a Tessera Roll holds that explains a patch: its tracks, their note effects, automation lanes and mixer. The
/// music itself (notes, clips, scenes) is left out. Names are as saved: unchecked text.
/// </summary>
public sealed record SequencerSong(string Name, IReadOnlyList<SequencerTrack> Tracks, IReadOnlyList<SequencerGroup> Groups, long? MasterId, double MasterDb)
{
    /// <summary>The song of a Tessera Roll module, null for any other module.</summary>
    public static SequencerSong? Read(JsonObject module)
    {
        if (PatchJson.String(module["plugin"]) != "Tessera" || module["data"] is not JsonObject data
            || data["song"] is not JsonObject song || song["tracks"] is not JsonArray)
        {
            return null;
        }
        Dictionary<long, JsonObject> clips = new Dictionary<long, JsonObject>();
        foreach (JsonObject clip in Objects(song["clips"]))
        {
            if (PatchJson.Long(clip["id"]) is long id)
            {
                clips[id] = clip;
            }
        }
        JsonObject? master = song["master"] as JsonObject;
        return new SequencerSong(
            Text(data["name"]),
            Objects(song["tracks"]).Where(t => PatchJson.Long(t["id"]) is not null).Select(t => ReadTrack(t, clips)).ToList(),
            Objects(song["groups"]).Select(g => new SequencerGroup(Text(g["name"]), Longs(g["tracks"]), Volume(g))).ToList(),
            PatchJson.Long(master?["id"]),
            PatchJson.Double(master?["volume"]) ?? 0);
    }

    private static SequencerTrack ReadTrack(JsonObject track, Dictionary<long, JsonObject> clips)
    {
        IEnumerable<long> played = Longs(track["slots"]).Concat(Objects(track["arrangement"]).Select(a => PatchJson.Long(a["clip"])).OfType<long>());
        List<JsonObject> ownClips = played.Distinct().Where(clips.ContainsKey).Select(id => clips[id]).ToList();
        return new SequencerTrack(PatchJson.Long(track["id"])!.Value, Text(track["name"]), Text(track["type"]))
        {
            Voices = PatchJson.Int(track["polyphony"]) ?? 0,
            Listen = Text(track["listen"]),
            ListenTrack = PatchJson.Long(track["listenTrack"]),
            VolumeDb = Volume(track),
            Mute = PatchJson.Bool(track["mute"]) ?? false,
            ToMaster = PatchJson.Bool(track["toMaster"]) ?? true,
            Devices = Objects(track["devices"]).Select(d => new TrackDevice(PatchJson.Long(d["id"]) ?? 0, Text(d["type"]), Text(d["name"]), PatchJson.Bool(d["on"]) ?? true)).ToList(),
            Modulators = Objects(track["modulators"]).Select(m => new TrackModulator(PatchJson.Long(m["id"]) ?? 0, Text(m["name"]) is { Length: > 0 } name ? name : Text(m["type"]),
                Objects(m["routes"]).Select(r => At(r["knob"], 0)).OfType<long>().ToList())).ToList(),
            Lanes = Objects(track["automation"]).Select(ReadLane).ToList(),
            ClipLanes = ownClips.SelectMany(c => Objects(c["automation"])).Select(ReadLane).ToList(),
            ClipEffects = ownClips.Any(c => c["ownChain"] is JsonObject own && PatchJson.Bool(own["plays"]) == true),
            Sends = Objects(track["sends"]).Select(s => new TrackSend(PatchJson.Long(s["to"]) ?? 0, PatchJson.Double(s["volume"]) ?? 0, PatchJson.Bool(s["pre"]) ?? false,
                Text(s["from"]), PatchJson.Int(s["lane"]) ?? -1)).ToList(),
            DrumLanes = Objects(track["drumLanes"]).Select(l => new TrackDrumLane(Text(l["name"]), PatchJson.Int(l["output"]) ?? 0)).ToList(),
        };
    }

    private static TrackLane ReadLane(JsonObject lane) => new TrackLane(Text(lane["name"]), PatchJson.Int(lane["output"]) ?? 0, Text(lane["drive"]) is { Length: > 0 } drive ? drive : "auto")
    {
        Min = PatchJson.Double((lane["range"] as JsonArray)?.ElementAtOrDefault(0)) ?? 0,
        Max = PatchJson.Double((lane["range"] as JsonArray)?.ElementAtOrDefault(1)) ?? 10,
        Mute = PatchJson.Bool(lane["mute"]) ?? false,
        SendTo = PatchJson.Long(lane["sendTo"]),
        // ["device", id, setting]: turns a note effect's or a modulator's setting instead of an AUTO channel.
        SettingOf = At(lane["paramTarget"], 1),
        KnobModules = (lane["targets"] as JsonArray ?? new JsonArray()).Select(t => At(t, 0)).OfType<long>().ToList(),
    };

    private static double Volume(JsonObject strip) => PatchJson.Double((strip["channel"] as JsonObject)?["volume"]) ?? 0;

    private static string Text(JsonNode? node) => PatchJson.String(node) ?? "";

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => (node as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>();

    private static List<long> Longs(JsonNode? node) => (node as JsonArray ?? new JsonArray()).Select(PatchJson.Long).OfType<long>().ToList();

    private static long? At(JsonNode? node, int index) => PatchJson.Long((node as JsonArray)?.ElementAtOrDefault(index));
}

public sealed record SequencerGroup(string Name, IReadOnlyList<long> Tracks, double VolumeDb);

/// <param name="Type">"instrument", "drum" or "audio".</param>
public sealed record SequencerTrack(long Id, string Name, string Type)
{
    /// <summary>1 to 16, or 0 for as many as its clips need.</summary>
    public int Voices { get; init; }

    /// <summary>What it plays besides its clips: "external", or the notes of <see cref="ListenTrack"/> "trackAfter" or "trackBefore" its note effects.</summary>
    public string Listen { get; init; } = "";

    public long? ListenTrack { get; init; }

    public double VolumeDb { get; init; }

    public bool Mute { get; init; }

    /// <summary>False when only its sends carry its sound.</summary>
    public bool ToMaster { get; init; } = true;

    /// <summary>Its note effects (arpeggiator, chord, echo…), in the order notes go through them.</summary>
    public IReadOnlyList<TrackDevice> Devices { get; init; } = Array.Empty<TrackDevice>();

    public IReadOnlyList<TrackModulator> Modulators { get; init; } = Array.Empty<TrackModulator>();

    public IReadOnlyList<TrackLane> Lanes { get; init; } = Array.Empty<TrackLane>();

    /// <summary>The lanes of the clips it plays.</summary>
    public IReadOnlyList<TrackLane> ClipLanes { get; init; } = Array.Empty<TrackLane>();

    /// <summary>Some of its clips play through note effects of their own instead of the track's.</summary>
    public bool ClipEffects { get; init; }

    public IReadOnlyList<TrackSend> Sends { get; init; } = Array.Empty<TrackSend>();

    public IReadOnlyList<TrackDrumLane> DrumLanes { get; init; } = Array.Empty<TrackDrumLane>();
}

public sealed record TrackDevice(long Id, string Type, string Name, bool On);

/// <param name="KnobModules">Modules of the rack whose knobs it turns, without a cable.</param>
public sealed record TrackModulator(long Id, string Name, IReadOnlyList<long> KnobModules);

/// <param name="Output">AUTO channel, from 0.</param>
/// <param name="Drive">What it moves: "auto" (its AUTO channel), "pitch", "pressure", "volume", "pan" or "send".</param>
public sealed record TrackLane(string Name, int Output, string Drive)
{
    public double Min { get; init; }

    public double Max { get; init; }

    public bool Mute { get; init; }

    public long? SendTo { get; init; }

    /// <summary>The note effect or modulator whose setting it turns, instead of its AUTO channel.</summary>
    public long? SettingOf { get; init; }

    /// <summary>Modules of the rack whose knobs it turns, without a cable.</summary>
    public IReadOnlyList<long> KnobModules { get; init; } = Array.Empty<long>();

    /// <summary>Whether it comes out of the AUTO jacks.</summary>
    public bool OnAutoJack => Drive == "auto" && SettingOf is null;
}

/// <param name="From">"" for the whole track, "clips", "input", or "lane" for the drum lane on output <paramref name="Lane"/>.</param>
public sealed record TrackSend(long To, double Db, bool PreFader, string From, int Lane);

public sealed record TrackDrumLane(string Name, int Output);