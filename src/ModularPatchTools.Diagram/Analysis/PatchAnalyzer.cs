using ModularPatchTools.Core.Catalog;
using ModularPatchTools.Core.Patch;

namespace ModularPatchTools.Diagram.Analysis;

/// <summary>
/// Turns a raw patch into an explained one: names ports, types cables, gives each module a role and a band,
/// groups the audio path into voices (sources and what processes them before a mixer), tells bus processing
/// (after a mixer) and inserts / send-returns apart, and lists anything suspicious.
/// Modules without any cable (blanks, spare modules) are left out; a docked expander is folded into its base
/// (see <see cref="ExpanderChains"/>): its cables attach to the base, its ports named after it.
/// </summary>
public sealed class PatchAnalyzer
{
    private readonly PortCatalog ports;
    private readonly RoleCatalog roles;
    private readonly SignalClassifier classifier;
    private readonly IReadOnlySet<string> userDefined;

    // Read once: the embedded port catalog is large, and every analyzer built on a user catalog starts from it.
    private static readonly Lazy<(PortCatalog Ports, RoleCatalog Roles)> embedded =
        new Lazy<(PortCatalog, RoleCatalog)>(() => (PortCatalog.LoadEmbedded(), RoleCatalog.LoadEmbedded()));

    /// <param name="userDefined">"Plugin/Model" keys the user described: their modules are flagged <see cref="AnalyzedModule.UserDefined"/>.</param>
    public PatchAnalyzer(PortCatalog ports, RoleCatalog roles, SignalClassifier? classifier = null, IReadOnlySet<string>? userDefined = null)
    {
        this.ports = ports;
        this.roles = roles;
        this.classifier = classifier ?? new SignalClassifier();
        this.userDefined = userDefined ?? new HashSet<string>();
    }

    public static PatchAnalyzer CreateDefault() => new PatchAnalyzer(embedded.Value.Ports, embedded.Value.Roles);

    /// <summary>What the embedded catalog knows of each module (no user catalog), to start a user description from.</summary>
    public static PortCatalog EmbeddedPorts => embedded.Value.Ports;

    /// <summary>The embedded catalog with a user's own module descriptions on top.</summary>
    public static PatchAnalyzer Create(UserCatalog? user) => user is null || user.Count == 0
        ? CreateDefault()
        : new PatchAnalyzer(embedded.Value.Ports.MergedWith(user.Ports), embedded.Value.Roles.MergedWith(user.Roles), userDefined: user.Modules.Keys.ToHashSet(StringComparer.Ordinal));

    /// <param name="colors">Whether cable colors type the cables (by default, unless the patch plainly doesn't follow the convention).</param>
    public PatchAnalysis Analyze(PatchDocument saved, ColorConvention colors = ColorConvention.Auto)
    {
        // Bays and other cable-less links are analyzed as the direct cables they stand for; the saved patch is kept for display.
        SequencerTracks tracks = new SequencerTracks(WirelessLinks.Bypass(saved));
        PatchDocument patch = tracks.Patch;
        List<string> diagnostics = new List<string>();
        bool PhaseCabled(PatchModule member) => AtomicRigs.PhaseCabled(patch, member);
        Dictionary<long, PatchModule> byId = ById(patch.Modules);
        Dictionary<long, long> baseOf = ExpanderChains.BaseOf(patch.Modules, ports);
        // Atomic rigs: every side (a lone module included) says what its outputs carry; a side of several modules is one box.
        IReadOnlyList<AtomicSide> sides = AtomicRigs.Sides(patch.Modules);
        Dictionary<long, AtomicSide> sideOf = sides.SelectMany(s => s.Members.Select(m => (m.Id, Side: s))).ToDictionary(p => p.Id, p => p.Side);
        Dictionary<long, AtomicSide> rigOf = sideOf.Where(kv => kv.Value.Members.Count > 1).ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach ((long member, AtomicSide side) in rigOf.Where(kv => kv.Key != kv.Value.BaseId))
        {
            baseOf[member] = side.BaseId;
        }
        HashSet<long> cabled = patch.Cables.SelectMany(c => new[] { c.From.ModuleId, c.To.ModuleId }).Where(byId.ContainsKey)
            .Select(id => baseOf.GetValueOrDefault(id, id)).ToHashSet();
        // A rig side works with no cable at all (a step sequencer playing to its own faders): shown all the same, as is a
        // sequencer whose tracks play out of other panels.
        List<PatchModule> shown = patch.Modules.Where(m => cabled.Contains(m.Id) || rigOf.TryGetValue(m.Id, out AtomicSide? side) && side.BaseId == m.Id || tracks.Drives(m.Id, cabled)).ToList();
        Dictionary<long, string> titles = Titles(shown, rigOf, tracks);

        Dictionary<long, Role> roleById = new Dictionary<long, Role>();
        SortedSet<string> missingPortNames = new SortedSet<string>(StringComparer.Ordinal);
        SortedDictionary<string, UncataloguedModule> uncatalogued = new SortedDictionary<string, UncataloguedModule>(StringComparer.Ordinal);
        foreach (PatchModule module in shown)
        {
            ModuleInfo info = ports.Get(module.Plugin, module.Model);
            (Role role, RoleSource roleSource) = module.Mixer is not null ? (Role.Mixer, RoleSource.Explicit) : rigOf.TryGetValue(module.Id, out AtomicSide? rig)
                ? (AtomicRigs.RoleOf(rig, PhaseCabled), RoleSource.Explicit)
                : roles.ResolveWithSource(module.Plugin, module.Model, info);
            bool guessed = roleSource >= RoleSource.Description;
            roleById[module.Id] = role;

            // Modules known only by name (VCV Library manifests) or not at all: ports go by number.
            // Blank names only (a template imported unfilled) still leave the ports unknown.
            string? unknownPorts = info.Inputs.Concat(info.Outputs).Any(n => n.Length > 0) ? null
                : info != ModuleInfo.Empty ? $"{module.CatalogKey} has no readable sources"
                : module.Plugin != "Cardinal" && !VcvLibrary.IsListed(module.Plugin) ? $"{module.CatalogKey} is not in the VCV Library (private or unpublished plugin)"
                : $"{module.CatalogKey} is not in the catalog yet";
            if (unknownPorts is not null && VcvLibrary.IsListed(module.Plugin))
            {
                missingPortNames.Add(module.CatalogKey);
            }
            if (unknownPorts is not null || guessed)
            {
                int Count(bool output) => saved.Cables.Select(c => output ? c.From : c.To).Where(p => p.ModuleId == module.Id).Select(p => p.PortId + 1).DefaultIfEmpty(0).Max();
                UncataloguedModule seen = new UncataloguedModule(module.CatalogKey, info.Name ?? module.Model, Count(false), Count(true), unknownPorts is not null, guessed, VcvLibrary.IsListed(module.Plugin));
                uncatalogued[module.CatalogKey] = uncatalogued.TryGetValue(module.CatalogKey, out UncataloguedModule? other)
                    ? seen with { Inputs = Math.Max(seen.Inputs, other.Inputs), Outputs = Math.Max(seen.Outputs, other.Outputs) }
                    : seen;
            }
            string? guess = guessed ? $"role guessed as {role} from its {(roleSource == RoleSource.Description ? "VCV Library description" : "name")}" : null;
            if (unknownPorts is not null || guess is not null)
            {
                string portsNote = unknownPorts is null ? "" : unknownPorts + ": ports shown by number";
                diagnostics.Add($"{titles[module.Id]}: {string.Join(", ", new[] { portsNote, guess ?? "" }.Where(s => s.Length > 0))}");
            }
        }

        List<AnalyzedCable> inside = new List<AnalyzedCable>();
        List<AnalyzedCable> cables = TypeCables(patch, byId, baseOf, titles, roleById, diagnostics, colors, sideOf, rigOf, inside, tracks);
        ResolveContextualRoles(shown, cables, roleById);

        // Host modules that send audio into the patch act as audio sources (external audio in).
        Dictionary<long, Role> audioRole = new Dictionary<long, Role>(roleById);
        foreach (PatchModule module in shown.Where(m => roleById[m.Id] == Role.Io))
        {
            if (cables.Any(c => c.Cable.From.ModuleId == module.Id && c.Signal == SignalType.Audio))
            {
                audioRole[module.Id] = Role.Source;
            }
        }

        Dictionary<long, AnalyzedCable?> originOf = shown.Where(m => audioRole[m.Id] == Role.Source)
            .ToDictionary(m => m.Id, m => PitchOrigin(m.Id, cables, roleById));
        AudioTopology topology = new AudioTopology(shown.Select(m => m.Id).ToList(), cables, audioRole, id => originOf.GetValueOrDefault(id)?.Cable.From,
            shown.Where(m => m.Mixer is not null).Select(m => m.Id).ToHashSet());

        // A module sending notes to voices from several outputs (keyboard zones…) names the output too.
        HashSet<long> splitOrigins = originOf.Values.OfType<AnalyzedCable>()
            .GroupBy(c => c.Cable.From.ModuleId)
            .Where(g => g.Select(c => c.Cable.From.PortId).Distinct().Count() > 1)
            .Select(g => g.Key)
            .ToHashSet();
        string OriginName(AnalyzedCable origin) => splitOrigins.Contains(origin.Cable.From.ModuleId)
            ? $"{titles[origin.Cable.From.ModuleId]} › {origin.FromPort}"
            : titles[origin.Cable.From.ModuleId];
        AnalyzedCable? OriginOfVoice(List<long> members) => members.Where(id => audioRole[id] == Role.Source)
            .Select(id => originOf.GetValueOrDefault(id)).FirstOrDefault(o => o is not null);
        // Voices played from the outputs of one module (keyboard zones A, B…) stay together, in output order.
        List<List<long>> ordered = topology.Voices
            .Select((members, position) => (Members: members, Position: position, Origin: OriginOfVoice(members)))
            .GroupBy(v => v.Origin is AnalyzedCable o && splitOrigins.Contains(o.Cable.From.ModuleId) ? o.Cable.From.ModuleId : -1 - v.Position)
            .OrderBy(g => g.Min(v => v.Position))
            .SelectMany(g => g.OrderBy(v => v.Origin?.Cable.From.PortId ?? 0).ThenBy(v => v.Position))
            .Select(v => v.Members)
            .ToList();
        // The track of the panel playing its notes, or else the only track its sound goes back to.
        (string? Track, bool IsOrigin) TrackOf(List<long> members)
        {
            if (OriginOfVoice(members) is AnalyzedCable origin && tracks.ForVoice(origin.Cable.From.ModuleId) is string played)
            {
                return (played, true);
            }
            List<string?> returns = cables.Where(c => members.Contains(c.Cable.From.ModuleId)).Select(c => tracks.PanelAt(c.Cable.To)).OfType<long>()
                .Select(tracks.ForVoice).Distinct().ToList();
            return (returns.Count == 1 ? returns[0] : null, false);
        }
        List<(string? Track, bool IsOrigin)> trackOf = ordered.Select(TrackOf).ToList();
        string? TrackLabel(int index)
        {
            string? track = trackOf[index].Track;
            return track is null || trackOf.Count(t => t.Track == track) == 1 ? track : $"{track} #{trackOf.Take(index + 1).Count(t => t.Track == track)}";
        }
        List<Voice> voices = ordered.Select((members, index) =>
        {
            List<long> sources = members.Where(id => audioRole[id] == Role.Source).ToList();
            AnalyzedCable? origin = OriginOfVoice(members);
            return new Voice(index, members, string.Join(" + ", sources.Select(id => titles[id])), origin is null ? null : OriginName(origin))
            {
                Track = TrackLabel(index),
                TrackIsOrigin = trackOf[index].IsOrigin,
            };
        }).ToList();
        Dictionary<long, int> voiceById = voices.SelectMany(v => v.ModuleIds.Select(id => (id, v.Index))).ToDictionary(p => p.id, p => p.Index);

        List<AnalyzedModule> modules = new List<AnalyzedModule>();
        foreach (PatchModule module in shown)
        {
            long? host = topology.InsertHost.TryGetValue(module.Id, out long h) ? h : null;
            // An insert lives wherever its host lives: in the host's voice, or on the bus.
            long placedAs = host ?? module.Id;
            int? voice = voiceById.TryGetValue(placedAs, out int v) ? v : null;
            Band band = voice is not null ? Band.Voice : BandFor(placedAs, roleById[placedAs], cables);
            modules.Add(new AnalyzedModule(module, titles[module.Id], module.Plugin, roleById[module.Id], band, voice, host)
            {
                Expanders = baseOf.Where(kv => kv.Value == module.Id && !rigOf.ContainsKey(kv.Key)).Select(kv => ExpanderName(byId[kv.Key])).ToList(),
                Function = module.Mixer is not null ? ModuleFunction.Mixer : ModuleFunctions.Of(roleById[module.Id], ports.Get(module.Plugin, module.Model).Tags, module.Model, ports.Get(module.Plugin, module.Model).Name),
                UserDefined = userDefined.Contains(module.CatalogKey),
                Rig = rigOf.GetValueOrDefault(module.Id),
                Track = tracks.Of(module.Id),
                Notes = tracks.Notes(module, id => titles.GetValueOrDefault(id)),
                NoteEffects = tracks.Effects(module.Id),
            });
        }

        // An insert or send/return chain returning into its host is an effect loop, not feedback.
        Dictionary<long, long> hostOf = modules.Where(m => m.InsertOf is not null).ToDictionary(m => m.Module.Id, m => m.InsertOf!.Value);
        long LoopHost(long id) => hostOf.GetValueOrDefault(id, id);
        List<List<long>> loops = GraphOrder.Loops(
            shown.Select(m => m.Id).ToList(),
            cables.Where(c => LoopHost(c.Cable.From.ModuleId) != LoopHost(c.Cable.To.ModuleId)).Select(c => (c.Cable.From.ModuleId, c.Cable.To.ModuleId)).ToList());
        // A module patched into itself (an output back into its own FM or feedback input) is a loop of one.
        HashSet<long> selfPatched = cables.Where(c => c.Cable.From.ModuleId == c.Cable.To.ModuleId).Select(c => c.Cable.From.ModuleId).ToHashSet();
        List<long> order = shown.Select(m => m.Id).ToList();
        loops = loops.Concat(order.Where(selfPatched.Contains).Select(id => new List<long> { id }))
            .OrderBy(loop => order.IndexOf(loop[0])).ThenByDescending(loop => loop.Count).ToList();
        return new PatchAnalysis(saved, modules, cables, voices, diagnostics) { Loops = loops, MissingPortNames = missingPortNames.ToList(), Uncatalogued = uncatalogued.Values.ToList(), InsideCables = inside };
    }

    /// <summary>
    /// Modules by id. Rack never saves two modules with one id: cables name modules by id, so with two of them there is no
    /// telling which one a cable plugs into. Such a file was edited by hand or by a faulty tool: refused rather than guessed.
    /// </summary>
    private static Dictionary<long, PatchModule> ById(IReadOnlyList<PatchModule> modules)
    {
        Dictionary<long, PatchModule> byId = new Dictionary<long, PatchModule>(modules.Count);
        foreach (PatchModule module in modules)
        {
            if (!byId.TryAdd(module.Id, module))
            {
                throw new InvalidDataException($"The patch has more than one module with id {module.Id} ({byId[module.Id].CatalogKey} and {module.CatalogKey}), so its cables can't be told apart.");
            }
        }
        return byId;
    }

    private string OutputName(PatchModule module, int index) =>
        AtomicRigs.Name(module, index, PortLabels.Name(module, index, ports.OutputName(module.Plugin, module.Model, index), input: false), input: false);

    private string InputName(PatchModule module, int index) =>
        AtomicRigs.Name(module, index, PortLabels.Name(module, index, ports.InputName(module.Plugin, module.Model, index), input: true), input: true);

    private List<AnalyzedCable> TypeCables(PatchDocument patch, Dictionary<long, PatchModule> byId, Dictionary<long, long> baseOf, Dictionary<long, string> titles, Dictionary<long, Role> roleById, List<string> diagnostics, ColorConvention colors,
        Dictionary<long, AtomicSide> sideOf, Dictionary<long, AtomicSide> rigOf, List<AnalyzedCable> inside, SequencerTracks tracks)
    {
        string PortOn(PatchModule module, string port) => rigOf.TryGetValue(module.Id, out AtomicSide? rig) ? $"{rig.Labels[module.Id]} › {port}" : this.PortOn(module, port, baseOf);
        SignalType? Gives(PortRef output) => sideOf.TryGetValue(output.ModuleId, out AtomicSide? side) ? AtomicRigs.Gives(side, byId[output.ModuleId], output.PortId, m => AtomicRigs.PhaseCabled(patch, m)) : tracks.Gives(output);
        bool ToMixer(PatchCable c) => byId[c.To.ModuleId].Mixer is not null;
        List<PatchCable> kept = patch.Cables.Where(c => byId.ContainsKey(c.From.ModuleId) && byId.ContainsKey(c.To.ModuleId)).ToList();
        // The signal is typed from what the port is, not from what its controller usually does.
        string TypedFromPort(PatchCable c) => PortOn(byId[c.From.ModuleId], MidiLearn.Name(byId[c.From.ModuleId], c.From.PortId, OutputName(byId[c.From.ModuleId], c.From.PortId), meaning: false));
        string ToPort(PatchCable c) => PortOn(byId[c.To.ModuleId], MidiLearn.Name(byId[c.To.ModuleId], c.To.PortId, InputName(byId[c.To.ModuleId], c.To.PortId)));
        Role RoleOf(long moduleId) => roleById[baseOf.GetValueOrDefault(moduleId, moduleId)];
        bool useColors = colors switch
        {
            ColorConvention.Follow => true,
            ColorConvention.Ignore => false,
            _ => ColorsFollowConvention(kept.Select(c => (c.Color, TypedFromPort(c), ToPort(c), RoleOf(c.From.ModuleId), RoleOf(c.To.ModuleId), ToMixer(c) ? SignalType.Audio : Gives(c.From))), diagnostics),
        };

        List<AnalyzedCable> cables = new List<AnalyzedCable>();
        // Whether each cable's input port carries a typed label, by index in cables.
        List<bool> labeledInputs = new List<bool>();
        List<(PortRef Plugged, AnalyzedCable Cable)> plugged = new List<(PortRef, AnalyzedCable)>();
        foreach (PatchCable original in kept)
        {
            // Ports are named on the module they're on (an expander's prefixed with its name), the cable then attaches to the base.
            PatchModule fromModule = byId[original.From.ModuleId];
            PatchModule toModule = byId[original.To.ModuleId];
            string fromPort = PortOn(fromModule, MidiLearn.Name(fromModule, original.From.PortId, OutputName(fromModule, original.From.PortId)));
            string toPort = ToPort(original);
            bool labeledTo = PortLabels.IsLabeled(toModule, original.To.PortId, input: true);
            string typedFromPort = TypedFromPort(original);
            // A modulation-matrix input is shown with the knobs it moves ("Mod 1 → Pitch -3%"), but it's typed as itself.
            string typedToPort = toPort;
            PatchCable cable = original with
            {
                From = original.From with { ModuleId = baseOf.GetValueOrDefault(original.From.ModuleId, original.From.ModuleId) },
                To = original.To with { ModuleId = baseOf.GetValueOrDefault(original.To.ModuleId, original.To.ModuleId) },
            };
            PatchModule from = byId[cable.From.ModuleId];
            PatchModule to = byId[cable.To.ModuleId];
            IReadOnlyList<ModRoute> routes = baseOf.ContainsKey(toModule.Id) ? Array.Empty<ModRoute>() : ModRoutes(to, cable.To.PortId);
            if (!baseOf.ContainsKey(toModule.Id) && ports.Get(to.Plugin, to.Model).Modulation is ModMatrix matrix && cable.To.PortId >= matrix.FirstInput && cable.To.PortId < matrix.FirstInput + matrix.InputCount)
            {
                if (routes.Count == 0)
                {
                    diagnostics.Add($"{titles[from.Id]} → {titles[to.Id]} '{toPort}': no target knob has a depth for this input, so the cable does nothing");
                }
                else
                {
                    toPort = $"Mod {cable.To.PortId - matrix.FirstInput + 1} → {string.Join(", ", routes.Select(r => r.ToString()))}";
                }
            }

            (SignalType signal, string? mismatch) = classifier.Classify(useColors ? cable.Color : null, typedFromPort, typedToPort, roleById[from.Id], roleById[to.Id],
                baseOf.ContainsKey(toModule.Id) || rigOf.ContainsKey(toModule.Id) ? null : SignalClassifier.InputsOf(ports.Get(to.Plugin, to.Model).Tags), Gives(original.From));
            // A sequencer's mixer only takes and gives sound, whatever its tracks are called.
            if (from.Mixer is not null || to.Mixer is not null)
            {
                (signal, mismatch) = (SignalType.Audio, null);
            }
            if (mismatch is not null)
            {
                diagnostics.Add($"{titles[from.Id]} '{fromPort}' → {titles[to.Id]} '{toPort}': {mismatch}");
            }

            string? mover = tracks.Mover(original.From);
            string intent = to.Mixer is not null ? $"into {toPort.Split(" · ", 2)[^1]}" : routes.Count > 0
                ? IntentSuggester.SuggestMod(titles[from.Id], roleById[from.Id], routes, mover)
                : IntentSuggester.Suggest(signal, titles[from.Id], fromPort.Split(" › ")[^1], titles[to.Id], toPort.Split(" › ")[^1], roleById[from.Id], roleById[to.Id], labeledTo, mover);
            AnalyzedCable analyzed = new AnalyzedCable(cable, fromPort, toPort, signal, intent) { Routes = routes };
            // Between two members of one rig side: inside the box.
            if (rigOf.TryGetValue(fromModule.Id, out AtomicSide? fromRig) && rigOf.GetValueOrDefault(toModule.Id) == fromRig)
            {
                inside.Add(analyzed);
                continue;
            }
            cables.Add(analyzed);
            labeledInputs.Add(labeledTo);
            plugged.Add((original.To, analyzed));
        }

        // Some modules pass on what they get, whatever their output is called: an octave shifter fed a velocity outputs a
        // velocity, a switch routing oscillators outputs audio. Only when the cable color doesn't already say so, and a
        // switch's output into a 1V/octave input stays pitch. Repeated for chains of them, each time from the cables'
        // own types, so a switch typed before what feeds it is typed again. A chain can't be longer than there are such
        // modules: more rounds mean a loop that never settles, and it stops there.
        List<AnalyzedCable> own = cables.ToList();
        ILookup<long, int> fedInto = Enumerable.Range(0, cables.Count).ToLookup(i => cables[i].Cable.To.ModuleId);
        HashSet<long> passing = roleById.Where(kv => kv.Value is Role.Pitch or Role.Router).Select(kv => kv.Key).ToHashSet();
        for (int round = 0, changed = 1; changed > 0 && round <= passing.Count; round++)
        {
            changed = 0;
            Dictionary<long, SignalType?> passedOn = passing.ToDictionary(id => id, id => PassedOn(roleById[id], fedInto[id].Select(i => cables[i])));
            for (int i = 0; i < cables.Count; i++)
            {
                AnalyzedCable cable = cables[i];
                long from = cable.Cable.From.ModuleId;
                // The 1V/octave input is told by its own name, not by a modulation matrix's routes shown in its place.
                if (!passing.Contains(from) || useColors && classifier.KnowsColor(cable.Cable.Color)
                    || roleById[from] == Role.Router && cable.Routes.Count == 0 && SignalClassifier.FromPortName(cable.ToPort) == SignalType.Pitch)
                {
                    continue;
                }
                SignalType wanted = passedOn[from] ?? own[i].Signal;
                if (wanted == cable.Signal)
                {
                    continue;
                }
                cables[i] = wanted == own[i].Signal ? own[i] : cable with
                {
                    Signal = wanted,
                    SuggestedIntent = IntentSuggester.Suggest(wanted, titles[from], cable.FromPort.Split(" › ")[^1], titles[cable.Cable.To.ModuleId], cable.ToPort.Split(" › ")[^1], roleById[from], roleById[cable.Cable.To.ModuleId], labeledInputs[i]),
                };
                changed++;
            }
        }

        foreach (IGrouping<PortRef, (PortRef Plugged, AnalyzedCable Cable)> stacked in plugged.GroupBy(p => p.Plugged).Where(g => g.Count() > 1))
        {
            AnalyzedCable first = stacked.First().Cable;
            diagnostics.Add($"{titles[first.Cable.To.ModuleId]} '{first.ToPort}' has {stacked.Count()} stacked cables (summed by Rack ≥ 2.5, only the first one kept by Cardinal)");
        }
        return cables;
    }

    /// <summary>
    /// Whether the cable colors follow the convention: not when, of at least 3 cables with a palette color whose ports
    /// say what they carry, most disagree with their color (a patch keeping Rack's or Cardinal's colors as they came).
    /// </summary>
    private bool ColorsFollowConvention(IEnumerable<(string? Color, string FromPort, string ToPort, Role FromRole, Role ToRole, SignalType? FromGives)> cables, List<string> diagnostics)
    {
        int evidenced = 0, disagreeing = 0;
        foreach ((string? color, string fromPort, string toPort, Role fromRole, Role toRole, SignalType? fromGives) in cables)
        {
            if (!classifier.KnowsColor(color) || SignalClassifier.Evidence(fromPort, toPort, fromRole, toRole, fromGives) is not SignalType byPorts)
            {
                continue;
            }
            evidenced++;
            if (classifier.ColorType(color) != byPorts)
            {
                disagreeing++;
            }
        }
        if (evidenced >= 3 && disagreeing * 2 > evidenced)
        {
            diagnostics.Add($"Cable colors don't follow the signal convention ({disagreeing} of the {evidenced} cables whose ports say what they carry disagree with their color): cables typed by their ports, colors ignored");
            return false;
        }
        return true;
    }

    /// <summary>
    /// What a pass-through module sends out, from what it gets: a pitch processor fed only CV sends CV; a switch sends
    /// the one signal type of everything it routes (its clock, reset and select inputs left aside). Null otherwise.
    /// </summary>
    private static SignalType? PassedOn(Role role, IEnumerable<AnalyzedCable> fedCables)
    {
        List<AnalyzedCable> fed = fedCables.ToList();
        if (role == Role.Pitch)
        {
            return fed.Count > 0 && fed.All(c => c.Signal == SignalType.Cv) ? SignalType.Cv : null;
        }
        if (role == Role.Router)
        {
            List<SignalType> routed = fed.Where(c => !SignalClassifier.IsControlPort(c.ToPort)).Select(c => c.Signal).Distinct().ToList();
            return routed.Count == 1 ? routed[0] : null;
        }
        return null;
    }

    /// <summary>
    /// Roles that depend on the patch:
    ///  - a performance module that sends nothing out only shows what it receives (a piano keyboard lighting the notes
    ///    played): it's a display;
    ///  - an I/O or performance module with inputs and outputs (keyboard zones, MIDI pads, on-screen pads, joystick…) relays
    ///    the outside world only when everything it receives comes from the outside (Host MIDI, the musician or another
    ///    relay); otherwise another module plays it and it's a pitch/time/control utility;
    ///  - a "visual" module that also sends signals out (a piano display with outputs) is a controller, not a monitor;
    ///  - a controller passing audio through (an envelope with its own VCA) is part of the sound path: a modifier;
    ///  - a switch takes the role of what it routes: audio makes it part of the sound path (a modifier), pitch a pitch
    ///    processor, gates a time utility, CV a controller.
    /// </summary>
    private static void ResolveContextualRoles(List<PatchModule> shown, List<AnalyzedCable> cables, Dictionary<long, Role> roleById)
    {
        bool HasOutputs(long id) => cables.Any(c => c.Cable.From.ModuleId == id);
        List<AnalyzedCable> Inputs(long id) => cables.Where(c => c.Cable.To.ModuleId == id).ToList();

        foreach (PatchModule module in shown.Where(m => roleById[m.Id] == Role.Router))
        {
            SignalType? routed = cables.Where(c => c.Cable.To.ModuleId == module.Id && !SignalClassifier.IsControlPort(c.ToPort))
                .GroupBy(c => c.Signal).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => (SignalType?)g.Key).FirstOrDefault();
            roleById[module.Id] = routed switch
            {
                SignalType.Audio => Role.Modifier,
                SignalType.Pitch => Role.Pitch,
                SignalType.Gate => Role.Time,
                _ => Role.Controller,
            };
        }
        foreach (PatchModule module in shown.Where(m => roleById[m.Id] == Role.Controller
            && cables.Any(c => c.Cable.To.ModuleId == m.Id && c.Signal == SignalType.Audio)
            && cables.Any(c => c.Cable.From.ModuleId == m.Id && c.Signal == SignalType.Audio)))
        {
            roleById[module.Id] = Role.Modifier;
        }
        foreach (PatchModule module in shown.Where(m => roleById[m.Id] == Role.Monitor && HasOutputs(m.Id)))
        {
            roleById[module.Id] = Role.Controller;
        }
        foreach (PatchModule module in shown.Where(m => roleById[m.Id] == Role.Performance && !HasOutputs(m.Id)))
        {
            roleById[module.Id] = Role.Monitor;
        }

        bool Outer(long id) => roleById[id] is Role.Io or Role.Performance && HasOutputs(id);
        List<long> relays = shown.Where(m => Outer(m.Id) && Inputs(m.Id).Count > 0).Select(m => m.Id).ToList();
        HashSet<long> outside = shown.Where(m => Outer(m.Id) && Inputs(m.Id).Count == 0).Select(m => m.Id).ToHashSet();
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (long relay in relays.Where(r => !outside.Contains(r)))
            {
                if (Inputs(relay).All(c => outside.Contains(c.Cable.From.ModuleId)))
                {
                    outside.Add(relay);
                    changed = true;
                }
            }
        }

        foreach (long relay in relays.Where(r => !outside.Contains(r)))
        {
            SignalType dominant = cables.Where(c => c.Cable.From.ModuleId == relay)
                .GroupBy(c => c.Signal).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
            roleById[relay] = dominant switch
            {
                SignalType.Pitch => Role.Pitch,
                SignalType.Gate => Role.Time,
                _ => Role.Controller,
            };
        }
    }

    /// <summary>Band of a module that is not part of a voice.</summary>
    private static Band BandFor(long moduleId, Role role, List<AnalyzedCable> cables) => role switch
    {
        Role.Time => Band.Time,
        Role.Pitch => Band.Pitch,
        // A VCA or a filter that only handles CV (scaling an envelope by the velocity…) is modulation.
        Role.Effect or Role.Modifier when !cables.Any(c => c.Signal == SignalType.Audio && (c.Cable.From.ModuleId == moduleId || c.Cable.To.ModuleId == moduleId)) => Band.Modulation,
        // Audio processing outside any voice is fed by a mixer (or by nothing): it's bus processing.
        Role.Mixer or Role.Effect or Role.Modifier => Band.Bus,
        // Inputs from the outside world get their own band on top; outputs to the outside close the bus.
        Role.Io => cables.Any(c => c.Cable.From.ModuleId == moduleId) ? Band.External : Band.Bus,
        Role.Performance => Band.External,
        Role.Monitor => Band.Monitor,
        _ => Band.Modulation,
    };

    /// <summary>Knobs a programmable modulation input actually reaches, with their depth (Surge XT style matrices).</summary>
    private IReadOnlyList<ModRoute> ModRoutes(PatchModule module, int inputId)
    {
        if (ports.Get(module.Plugin, module.Model).Modulation is not ModMatrix matrix)
        {
            return Array.Empty<ModRoute>();
        }
        int modulator = inputId - matrix.FirstInput;
        if (modulator < 0 || modulator >= matrix.InputCount)
        {
            return Array.Empty<ModRoute>();
        }

        List<ModRoute> routes = new List<ModRoute>();
        for (int target = 0; target < matrix.Targets.Count; target++)
        {
            double depth = module.Params.GetValueOrDefault(matrix.FirstDepthParam + (target * matrix.InputCount) + modulator);
            if (Math.Abs(depth) >= 0.005)
            {
                routes.Add(new ModRoute(matrix.Targets[target], depth));
            }
        }
        return routes;
    }

    /// <summary>
    /// Walks back the pitch cable into a source, through pitch processors (quantizers…), to where the notes come from:
    /// the cable leaving that module, so its output port is known too.
    /// </summary>
    private static AnalyzedCable? PitchOrigin(long sourceId, List<AnalyzedCable> cables, Dictionary<long, Role> roleById)
    {
        long current = sourceId;
        HashSet<long> seen = new HashSet<long> { current };
        AnalyzedCable? origin = null;
        while (true)
        {
            AnalyzedCable? pitchIn = cables.FirstOrDefault(c => c.Cable.To.ModuleId == current && c.Signal == SignalType.Pitch);
            if (pitchIn is null || !seen.Add(pitchIn.Cable.From.ModuleId))
            {
                return origin;
            }
            current = pitchIn.Cable.From.ModuleId;
            origin = pitchIn;
            if (roleById[current] != Role.Pitch)
            {
                return origin;
            }
        }
    }

    /// <summary>"Mix Pan" for Venom's "Mix Pan Expander": the name it adds to its base's ports.</summary>
    private string ExpanderName(PatchModule expander)
    {
        string name = ports.Get(expander.Plugin, expander.Model).Name ?? expander.Model;
        string shortName = name.Replace("Expander", "", StringComparison.OrdinalIgnoreCase).Trim();
        return shortName.Length > 0 ? shortName : name;
    }

    private string PortOn(PatchModule module, string port, Dictionary<long, long> baseOf) =>
        baseOf.ContainsKey(module.Id) ? $"{ExpanderName(module)} › {port}" : port;

    /// <summary>Catalog name, or the model slug, or an Atomic rig side's members ("CLK · CV×4 · SEQ"), then the track it plays ("Track Out · Bass"); duplicates get "#2", "#3"… in rack order.</summary>
    private Dictionary<long, string> Titles(IReadOnlyList<PatchModule> shown, Dictionary<long, AtomicSide> rigOf, SequencerTracks tracks)
    {
        string Name(PatchModule m) => ports.Get(m.Plugin, m.Model).Name ?? m.Model;
        Dictionary<long, string> titles = new Dictionary<long, string>();
        void Number(IEnumerable<IGrouping<string, PatchModule>> groups)
        {
            foreach (IGrouping<string, PatchModule> group in groups)
            {
                List<PatchModule> ordered = group.OrderBy(m => m.Row).ThenBy(m => m.Column).ToList();
                for (int i = 0; i < ordered.Count; i++)
                {
                    titles[ordered[i].Id] = ordered.Count == 1 ? group.Key : $"{group.Key} #{i + 1}";
                }
            }
        }
        Number(shown.Where(m => m.Mixer is null).GroupBy(m => rigOf.TryGetValue(m.Id, out AtomicSide? rig) ? rig.Title : tracks.Of(m.Id) is string track ? $"{Name(m)} · {track}" : Name(m)));
        // A sequencer's mixer, after the sequencer: "Roll #2 · Mixer".
        Number(shown.Where(m => m.Mixer is not null).GroupBy(m => $"{titles.GetValueOrDefault(m.Mixer!.SequencerId) ?? Name(m)} · Mixer"));
        return titles;
    }
}