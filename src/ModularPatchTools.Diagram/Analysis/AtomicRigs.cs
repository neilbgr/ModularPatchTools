using ModularPatchTools.Core.Catalog;
using ModularPatchTools.Core.Patch;

namespace ModularPatchTools.Diagram.Analysis;

/// <summary>
/// One side of an Atomic rig: Atomic modules bonded edge to edge, acting on each other with no cables, up to a GAP.
/// Shown as one box, as the rig is one instrument of the user's own making.
/// </summary>
/// <param name="Members">Left to right.</param>
/// <param name="BaseId">The member the box stands for: its last SEQ, MIX or POLY (what the side gives out), else its first.</param>
/// <param name="Title">The members by kind, left to right: "CLK · CV×4 · SEQ".</param>
/// <param name="Labels">Each member's name in the box's port names: "SEQ", or "CV 2" when the side has several.</param>
/// <param name="Rig">Rig number in the patch (1-based, rack order).</param>
/// <param name="Side">Side number in its rig (1-based), out of <paramref name="SideCount"/>: GAPs split a rig into sides.</param>
public sealed record AtomicSide(IReadOnlyList<PatchModule> Members, long BaseId, string Title, IReadOnlyDictionary<long, string> Labels, int Rig, int Side, int SideCount)
{
    /// <summary>"Atomic rig", or "Atomic rig, side 1 of 2" for a rig a GAP splits.</summary>
    public string Description => SideCount > 1 ? $"Atomic rig, side {Side} of {SideCount}" : "Atomic rig";
}

/// <summary>
/// Atomic (github.com/jakub-ciupinski/Atomic) bonds its modules on contact (docs/bonding.html):
///  - modules side by side, none bypassed, form a rig; a space, another plugin's module or a bypassed one ends it, and a
///    RIG always starts one. Every Atomic module is 3 HP wide (Look.hpp, PANEL_W), so the rack positions alone say who
///    touches whom, in a patch and in a rig file (.vcvs) alike, as Atomic itself works it out;
///  - a GAP splits a rig softly: nothing acts across it, so each side is one instrument;
///  - a SEQ steps the nearest block (modules of one kind side by side) to its left, passing over a CLK, a MIX or another
///    SEQ: what it gives out depends on the block's kind (seq.html): CVs give voltages (notes once a QNT to their left sets
///    a scale), CRVs a curve (an LFO or an envelope, or a sound when a CLK in Hz clocks it), TRGs triggers, QNTs chords;
///  - a CLK clocks every SEQ to its right, up to the next CLK; in its Hz variant it runs at audio rate and its jacks
///    change: BPM becomes V/OCT, RUN becomes PHASE (Clock.cpp).
/// </summary>
public static class AtomicRigs
{
    public const string Plugin = "Atomic";

    /// <summary>SEQ's PHASE input (Seq.cpp, InputId): what drives a SEQ nothing clocks, a waveshaper's signal.</summary>
    public const int SeqPhaseInput = 4;

    /// <summary>Whether a signal drives this member's PHASE input.</summary>
    public static bool PhaseCabled(PatchDocument patch, PatchModule member) =>
        patch.Cables.Any(c => c.To.ModuleId == member.Id && c.To.PortId == SeqPhaseInput);

    private const int width = 3;

    // CLK's params (Clock.cpp, ParamId): the variant switch, 0 BPM, 1 Hz.
    private const int clockModeParam = 0;

    /// <summary>Every side of every rig, in rack order (a side of one module included).</summary>
    public static IReadOnlyList<AtomicSide> Sides(IReadOnlyList<PatchModule> modules)
    {
        List<List<PatchModule>> runs = new List<List<PatchModule>>();
        foreach (IGrouping<int, PatchModule> row in modules.Where(m => m.Plugin == Plugin && !m.Bypassed).GroupBy(m => m.Row).OrderBy(g => g.Key))
        {
            List<PatchModule>? run = null;
            foreach (PatchModule module in row.OrderBy(m => m.Column))
            {
                // Nothing bonds to a RIG's left: it starts the rig it saves.
                if (run is null || module.Column != run[^1].Column + width || module.Model == "RIG")
                {
                    run = new List<PatchModule>();
                    runs.Add(run);
                }
                run.Add(module);
            }
        }

        List<AtomicSide> sides = new List<AtomicSide>();
        for (int r = 0; r < runs.Count; r++)
        {
            List<List<PatchModule>> parts = new List<List<PatchModule>> { new List<PatchModule>() };
            foreach (PatchModule module in runs[r])
            {
                if (module.Model == "GAP")
                {
                    parts.Add(new List<PatchModule>());
                    continue;
                }
                parts[^1].Add(module);
            }
            parts.RemoveAll(p => p.Count == 0);
            for (int s = 0; s < parts.Count; s++)
            {
                sides.Add(Side(parts[s], r + 1, s + 1, parts.Count));
            }
        }
        return sides;
    }

    private static AtomicSide Side(List<PatchModule> members, int rig, int side, int sideCount)
    {
        PatchModule baseModule = members.LastOrDefault(m => m.Model is "SEQ" or "MIX" or "POLY") ?? members[0];
        Dictionary<string, int> counts = members.GroupBy(m => m.Model).ToDictionary(g => g.Key, g => g.Count());
        Dictionary<string, int> seen = new Dictionary<string, int>();
        Dictionary<long, string> labels = new Dictionary<long, string>();
        foreach (PatchModule member in members)
        {
            int n = seen[member.Model] = seen.GetValueOrDefault(member.Model) + 1;
            labels[member.Id] = counts[member.Model] > 1 ? $"{member.Model} {n}" : member.Model;
        }
        return new AtomicSide(members, baseModule.Id, Title(members), labels, rig, side, sideCount);
    }

    /// <summary>"CLK · CV×4 · SEQ": runs of one kind counted.</summary>
    private static string Title(List<PatchModule> members)
    {
        List<string> parts = new List<string>();
        for (int i = 0; i < members.Count;)
        {
            int j = i;
            while (j < members.Count && members[j].Model == members[i].Model)
            {
                j++;
            }
            parts.Add(j - i > 1 ? $"{members[i].Model}×{j - i}" : members[i].Model);
            i = j;
        }
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// The role of the side as a whole: a sound source when a CLK in Hz clocks a SEQ (an oscillator), a controller when
    /// its SEQs only step curves (an LFO, an envelope) or a waveshaper when nothing clocks them and a signal drives their
    /// phase, a sequencer otherwise when it has a SEQ or a CLK, a mixer for a MIX alone, a controller for anything else
    /// (a fader bank…).
    /// </summary>
    /// <param name="phaseCabled">Whether a module's PHASE input (SEQ) has a cable in.</param>
    public static Role RoleOf(AtomicSide side, Func<PatchModule, bool> phaseCabled)
    {
        List<PatchModule> members = side.Members.ToList();
        List<int> seqs = Enumerable.Range(0, members.Count).Where(i => members[i].Model == "SEQ").ToList();
        if (seqs.Any(i => ClockOf(members, i) is PatchModule clock && IsHz(clock)))
        {
            return Role.Source;
        }
        if (seqs.Count > 0)
        {
            List<string?> blocks = seqs.Select(i => BlockOf(members, i)?.Model).ToList();
            if (blocks.All(b => b == "CRV"))
            {
                return seqs.All(i => ClockOf(members, i) is null) && seqs.Any(i => phaseCabled(members[i])) ? Role.Modifier : Role.Controller;
            }
            return Role.Time;
        }
        if (members.Any(m => m.Model == "CLK"))
        {
            return Role.Time;
        }
        return members.Any(m => m.Model == "MIX") ? Role.Mixer : Role.Controller;
    }

    /// <summary>
    /// What a member's output carries, from what the rig makes of it; null when the rig doesn't say (a CV block without a
    /// scale gives any voltage: where it's patched tells).
    /// </summary>
    /// <param name="phaseCabled">Whether a member's PHASE input is cabled (a SEQ over curves, nothing clocking it, a
    /// signal driving its phase: a waveshaper).</param>
    public static SignalType? Gives(AtomicSide side, PatchModule module, int output, Func<PatchModule, bool> phaseCabled)
    {
        List<PatchModule> members = side.Members.ToList();
        int index = members.FindIndex(m => m.Id == module.Id);
        if (index < 0)
        {
            return null;
        }
        switch (module.Model)
        {
            case "SEQ" when output == 0:
                // EOC (or STEP, TIE): a trigger.
                return SignalType.Gate;
            case "SEQ":
                return SequenceOf(members, index, phaseCabled(module));
            case "CLK":
                // RUN and CLOCK are gates; in Hz, PHASE (the cycle's ramp) and CLOCK (a square) run at audio rate.
                return IsHz(module) ? SignalType.Audio : SignalType.Gate;
            case "TRG":
                return SignalType.Gate;
            case "QNT":
                return SignalType.Pitch;
            case "CV":
                return Scaled(members, index) ? SignalType.Pitch : null;
            case "CRV":
                return SignalType.Cv;
            case "MIX":
                // Sums SEQs: a sound when they're oscillators (additive, super saw).
                return members.Take(index).Where(m => m.Model == "SEQ").Any(m => ClockOf(members, members.IndexOf(m)) is PatchModule clock && IsHz(clock)) ? SignalType.Audio : null;
            default:
                return null;
        }
    }

    /// <summary>A port as the module itself names it: CLK in Hz takes a V/OCT and a PHASE, and gives a PHASE.</summary>
    public static string Name(PatchModule module, int index, string port, bool input)
    {
        if (module.Plugin != Plugin || module.Model != "CLK" || !IsHz(module))
        {
            return port;
        }
        return (input, index) switch
        {
            (true, 0) => "V/Oct",
            (true, 4) => "Phase",
            (false, 0) => "Phase",
            _ => port,
        };
    }

    private static SignalType? SequenceOf(List<PatchModule> members, int seq, bool phaseCabled)
    {
        PatchModule? block = BlockOf(members, seq);
        return block?.Model switch
        {
            "CV" => Scaled(members, members.IndexOf(block)) ? SignalType.Pitch : null,
            "CRV" => ClockOf(members, seq) is PatchModule clock ? (IsHz(clock) ? SignalType.Audio : SignalType.Cv)
                // Nothing clocking it: a waveshaper when a signal drives its phase.
                : phaseCabled ? SignalType.Audio : SignalType.Cv,
            "TRG" => SignalType.Gate,
            "QNT" => SignalType.Pitch,
            // Right of a POLY, a SEQ arpeggiates its chord.
            "POLY" => SignalType.Pitch,
            // Over ATNs, a sequential switch: what it switches.
            _ => null,
        };
    }

    /// <summary>The nearest module of the block a SEQ steps: to its left, past any CLK, MIX or SEQ.</summary>
    private static PatchModule? BlockOf(List<PatchModule> members, int seq)
    {
        for (int i = seq - 1; i >= 0; i--)
        {
            if (members[i].Model is not ("CLK" or "MIX" or "SEQ" or "RIG"))
            {
                return members[i];
            }
        }
        return null;
    }

    /// <summary>The CLK clocking a SEQ: the nearest one to its left (each CLK reaches up to the next).</summary>
    private static PatchModule? ClockOf(List<PatchModule> members, int seq) =>
        members.Take(seq).LastOrDefault(m => m.Model == "CLK");

    /// <summary>Whether a QNT to the left of this CV sets its scale (a QNT reaches every block of CVs to its right).</summary>
    private static bool Scaled(List<PatchModule> members, int index) => members.Take(index).Any(m => m.Model == "QNT");

    private static bool IsHz(PatchModule clock) => clock.Params.TryGetValue(clockModeParam, out double mode) && mode >= 0.5;
}