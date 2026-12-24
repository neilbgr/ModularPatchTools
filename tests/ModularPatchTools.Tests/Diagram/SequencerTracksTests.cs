using ModularPatchTools.Core.Catalog;
using ModularPatchTools.Core.Patch;
using ModularPatchTools.Diagram;
using ModularPatchTools.Diagram.Analysis;
using ModularPatchTools.Diagram.Layout;
using System.Text;
using System.Text.Json.Nodes;

namespace ModularPatchTools.Tests.Diagram;

public class SequencerTracksTests
{
    private const long roll = 100;
    private const int voct = 0;
    private const int inLeft = 0;

    private static JsonObject Module(long id, string plugin, string model, JsonObject? data = null) => new JsonObject
    {
        ["id"] = id,
        ["plugin"] = plugin,
        ["model"] = model,
        ["params"] = new JsonArray(),
        ["pos"] = new JsonArray { id * 10, 0 },
        ["data"] = data,
    };

    private static JsonObject Roll(params (long Id, string Name)[] tracks) => Module(roll, "Tessera", "Roll", new JsonObject
    {
        ["name"] = "Roll",
        ["song"] = new JsonObject
        {
            ["tracks"] = new JsonArray(tracks.Select(t => (JsonNode)new JsonObject { ["id"] = t.Id, ["name"] = t.Name }).ToArray()),
            ["master"] = new JsonObject { ["id"] = 9 },
        },
    });

    private static JsonObject TrackOut(long id, long track, long source = roll, bool follow = false) => Module(id, "Tessera", "TrackOut",
        new JsonObject { ["source"] = source, ["sourceName"] = "Roll", ["track"] = track, ["followSelected"] = follow });

    private static JsonObject Vco(long id) => Module(id, "Fundamental", "VCO");

    private static PatchAnalysis Analyze(JsonObject[] modules, params (long From, int Output, long To, int Input)[] cables)
    {
        JsonObject root = new JsonObject
        {
            ["version"] = "2.6.6",
            ["modules"] = new JsonArray(modules),
            ["cables"] = new JsonArray(cables.Select((c, i) => (JsonNode)new JsonObject
            {
                ["id"] = i + 1,
                ["outputModuleId"] = c.From,
                ["outputId"] = c.Output,
                ["inputModuleId"] = c.To,
                ["inputId"] = c.Input,
            }).ToArray()),
        };
        return PatchDiagram.Analyze(Encoding.UTF8.GetBytes(root.ToJsonString()));
    }

    // Track Out 1 plays VCO 2, whose saw goes to a VCF (3).
    private static PatchAnalysis OneVoice(JsonObject song, JsonObject panel) =>
        Analyze(new[] { song, panel, Vco(2), Module(3, "Fundamental", "VCF") }, (1, voct, 2, 0), (2, 2, 3, 3));

    [Fact]
    public void A_voice_and_its_panel_take_the_name_of_the_track()
    {
        PatchAnalysis patch = OneVoice(Roll((1, "Bass"), (2, "Take 5")), TrackOut(1, track: 2));

        Assert.Equal("Track Out · Take 5", patch.Module(1).Title);
        Assert.Equal("Track Out", patch.Module(1).TitleWithoutTrack);
        Assert.Equal("Take 5: VCO", Assert.Single(patch.Voices).Name);
        PatchGroup group = Assert.Single(PatchGrouping.Build(patch), g => g.Band == Band.Voice);
        Assert.Equal(("voice-1", "Take 5"), (group.Key, group.Label));
    }

    [Fact]
    public void A_roll_with_another_id_is_found_by_its_name() =>
        Assert.Equal("Track Out · Bass", OneVoice(Roll((1, "Bass")), TrackOut(1, track: 1, source: 555)).Module(1).Title);

    [Theory]
    [InlineData(2, false)] // blank name
    [InlineData(7, false)] // deleted track
    [InlineData(1, true)] // follows the selected track
    public void Without_a_track_name_nothing_changes(long track, bool follow)
    {
        PatchAnalysis patch = OneVoice(Roll((1, "Bass"), (2, "  ")), TrackOut(1, track, follow: follow));

        Assert.Equal("Track Out", patch.Module(1).Title);
        Assert.Equal("Voice 1: VCO ← Track Out", Assert.Single(patch.Voices).Name);
    }

    [Fact]
    public void The_master_names_its_panel_but_no_voice()
    {
        PatchAnalysis patch = OneVoice(Roll((1, "Bass")), TrackOut(1, track: 9));

        Assert.Equal("Track Out · Master", patch.Module(1).Title);
        Assert.Equal("Voice 1", Assert.Single(patch.Voices).Label);
    }

    [Fact]
    public void A_voice_playing_no_track_is_named_after_the_one_its_sound_returns_to()
    {
        PatchAnalysis patch = Analyze(new[] { Roll((1, "Drone")), TrackOut(1, track: 1), Vco(2) }, (2, 2, 1, inLeft));

        Assert.Equal("Drone: VCO", Assert.Single(patch.Voices).Name);
    }

    [Fact]
    public void Voices_sharing_a_track_are_numbered()
    {
        PatchAnalysis patch = Analyze(new[] { Roll((1, "Drums")), TrackOut(1, track: 1), Vco(2), Vco(3) }, (2, 2, 1, inLeft), (3, 2, 1, inLeft + 1));

        Assert.Equal(new[] { "Drums #1", "Drums #2" }, patch.Voices.Select(v => v.Label));
        Assert.Equal(2, PatchGrouping.Build(patch).Count(g => g.Band == Band.Voice));
    }

    // Two voices on two tracks, both sent to a third one whose OUT goes through a reverb and back.
    private static PatchAnalysis Mix()
    {
        JsonObject song = Roll((1, "Gate"), (2, "Take 5"), (3, "Reverb"));
        JsonArray tracks = song["data"]!["song"]!["tracks"]!.AsArray();
        tracks[1]!["channel"] = new JsonObject { ["volume"] = -0.5 };
        tracks[1]!["sends"] = new JsonArray { new JsonObject { ["to"] = 3, ["volume"] = -19.2 } };
        tracks[1]!["devices"] = new JsonArray
        {
            new JsonObject { ["id"] = 20, ["type"] = "arpeggiator", ["name"] = "Arpeggiator", ["on"] = true },
            new JsonObject { ["id"] = 21, ["type"] = "noteLength", ["on"] = false },
        };
        tracks[1]!["automation"] = new JsonArray
        {
            new JsonObject { ["name"] = "Gate amount", ["output"] = 0, ["range"] = new JsonArray { 0, 10 } },
            new JsonObject { ["name"] = "Fade", ["output"] = 1, ["drive"] = "volume" },
            new JsonObject { ["name"] = "Rate", ["output"] = 2, ["paramTarget"] = new JsonArray { "device", 20, 1 } },
        };
        return Analyze(
            new[]
            {
                song, TrackOut(1, 1), TrackOut(2, 2), TrackOut(3, 3), Vco(4), Vco(5), Module(6, "Valley", "Plateau"), Module(7, "Core", "AudioInterface2"),
                Module(8, "Tessera", "AutoOut", new JsonObject { ["source"] = roll, ["track"] = 2 }), Module(9, "Fundamental", "VCF"),
            },
            (1, voct, 4, 0), (2, voct, 5, 0), (4, 2, 1, inLeft), (5, 2, 9, 3), (9, 0, 2, inLeft),
            (3, 7, 6, 0), (3, 8, 6, 1), (6, 0, 3, 0), (6, 1, 3, 1), (roll, 6, 7, 0), (roll, 7, 7, 1), (8, 0, 9, 0));
    }

    [Fact]
    public void The_sound_of_the_tracks_goes_to_a_mixer_of_its_own()
    {
        PatchAnalysis patch = Mix();

        AnalyzedModule mixer = Assert.Single(patch.Modules, m => m.Module.Mixer is not null);
        Assert.Equal(("Roll · Mixer", Role.Mixer, Band.Bus), (mixer.Title, mixer.Role, mixer.Band));
        Assert.Equal(Band.Time, patch.Module(roll).Band);
        Assert.DoesNotContain(patch.Modules, m => m.Module.Id == 3); // only the sound of the Reverb track is cabled
        Assert.Equal(mixer.Module.Id, patch.Module(6).InsertOf);
        Assert.Empty(patch.Loops);
        Assert.Equal(new[] { "Gate", "Take 5" }, patch.Voices.Select(v => v.Label));
        List<AnalyzedCable> sound = patch.Cables.Where(c => c.Cable.From.ModuleId == mixer.Module.Id || c.Cable.To.ModuleId == mixer.Module.Id).ToList();
        Assert.Equal(8, sound.Count);
        Assert.All(sound, c => Assert.Equal(SignalType.Audio, c.Signal));
        Assert.Contains(sound, c => c.ToPort == "IN left · Take 5");
        Assert.Contains(sound, c => c.FromPort == "MAIN right");
        Assert.Equal(10, patch.Patch.Modules.Count); // the saved patch is untouched
    }

    [Fact]
    public void Automation_is_named_after_its_lane_and_stays_cv()
    {
        AnalyzedCable cable = Assert.Single(Mix().Cables, c => c.Cable.From.ModuleId == 8);

        Assert.Equal(("AUTO 1 · Gate amount", SignalType.Cv), (cable.FromPort, cable.Signal));
        Assert.StartsWith("Gate amount moves ", cable.SuggestedIntent);
    }

    [Fact]
    public void Notes_tell_what_no_cable_shows()
    {
        PatchAnalysis patch = Mix();

        AnalyzedModule panel = patch.Module(2);
        Assert.Equal("Arpeggiator", panel.NoteEffects);
        Assert.Contains("note effects: Arpeggiator → Note Length (off)", panel.Notes);
        Assert.Contains("automation: Gate amount → AUTO 1 (0 to 10 V)", panel.Notes);
        Assert.Contains("automation: Fade → the fader", panel.Notes);
        Assert.Contains("automation: Rate → a setting of Arpeggiator", panel.Notes);
        AnalyzedModule mixer = Assert.Single(patch.Modules, m => m.Module.Mixer is not null);
        Assert.Contains("Take 5: -0.5 dB to Master, sent to Reverb at -19.2 dB", mixer.Notes);
        DiagramLayout layout = PatchDiagram.Layout(patch, "Mix", PatchDiagram.GroupKeys(patch));
        Assert.Contains(layout.Nodes, n => n.Title == "Roll · Mixer" && n.Notes.Count == mixer.Notes.Count);
    }

    [Fact]
    public void Drum_out_jacks_are_named_after_the_drums()
    {
        JsonObject song = Roll((1, "Kit"));
        song["data"]!["song"]!["tracks"]![0]!["drumLanes"] = new JsonArray { new JsonObject { ["name"] = "Kick", ["output"] = 0 }, new JsonObject { ["name"] = "Snare", ["output"] = 1 } };
        PatchAnalysis patch = Analyze(
            new[] { song, Module(1, "Tessera", "DrumOut", new JsonObject { ["source"] = roll, ["track"] = 1 }), Vco(2), Module(3, "Fundamental", "ADSR") },
            (1, 1, 3, 4), (1, 12, 2, 1), (2, 2, 1, 1));

        Assert.Equal(new[] { "Snare", "Snare velocity" }, patch.Cables.Where(c => c.Cable.From.ModuleId == 1).Select(c => c.FromPort));
        Assert.Contains(patch.Cables, c => c.ToPort == "Snare audio · Kit");
    }

    [Theory]
    [InlineData("""{"tracks":[{"id":1,"name":5,"devices":[3,{}],"automation":[{"range":"x","targets":[7]}],"sends":[{}],"slots":[null,false,"a"]}],"clips":{},"master":[]}""")]
    [InlineData("""{"tracks":[{"name":"no id"},null,4]}""")]
    public void A_malformed_song_is_read_as_far_as_it_makes_sense(string song)
    {
        JsonObject module = Module(roll, "Tessera", "Roll", new JsonObject { ["song"] = JsonNode.Parse(song) });

        PatchAnalysis patch = OneVoice(module, TrackOut(1, track: 1));

        Assert.Single(patch.Voices);
    }

    [Fact]
    public void Notes_tell_groups_modulators_and_knobs_turned_without_a_cable()
    {
        JsonObject song = Roll((1, "Bass"), (2, "Lead"));
        JsonObject content = song["data"]!["song"]!.AsObject();
        content["groups"] = new JsonArray { new JsonObject { ["id"] = 9, ["name"] = "Synths", ["tracks"] = new JsonArray { 1 }, ["channel"] = new JsonObject { ["volume"] = -3 } } };
        JsonObject bass = content["tracks"]![0]!.AsObject();
        bass["modulators"] = new JsonArray
        {
            new JsonObject { ["id"] = 30, ["type"] = "lfo", ["name"] = "Wobble", ["routes"] = new JsonArray { new JsonObject { ["kind"] = "knob", ["knob"] = new JsonArray { 5, 0, 0, 1 } } } },
        };
        bass["automation"] = new JsonArray { new JsonObject { ["name"] = "Depth", ["paramTarget"] = new JsonArray { "modulator", 30, 1 } } };
        content["tracks"]![1]!["listen"] = "trackAfter";
        content["tracks"]![1]!["listenTrack"] = 1;
        content["tracks"]![1]!["toMaster"] = false;
        PatchAnalysis patch = Analyze(new[] { song, TrackOut(1, 1), TrackOut(2, 2), Vco(4), Vco(5) }, (1, voct, 4, 0), (4, 2, 1, inLeft), (2, voct, 5, 0), (5, 2, 2, inLeft));

        IReadOnlyList<string> notes = patch.Module(1).Notes;
        Assert.Contains($"modulator: Wobble, turns a knob of {patch.Module(5).Title} without a cable", notes);
        Assert.Contains("automation: Depth → a setting of Wobble", notes);
        Assert.Contains("also plays the notes of Bass, after its note effects", patch.Module(2).Notes);
        IReadOnlyList<string> mix = Assert.Single(patch.Modules, m => m.Module.Mixer is not null).Notes;
        Assert.Contains("Bass: 0.0 dB to Synths", mix);
        Assert.Contains("Lead: 0.0 dB sends only", mix);
        Assert.Contains("group Synths: -3.0 dB to Master", mix);
    }

    [Fact]
    public void Two_modules_with_the_same_id_give_one_mixer()
    {
        PatchDocument patch = new SequencerTracks(Mix().Patch with { Modules = Mix().Patch.Modules.Concat(Mix().Patch.Modules.Where(m => m.Song is not null)).ToList() }).Patch;

        Assert.Single(patch.Modules, m => m.Mixer is not null);
    }
}