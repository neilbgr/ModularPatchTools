using ModularPatchTools.Core.Patch;
using ModularPatchTools.Diagram.Analysis;

namespace ModularPatchTools.Cli;

/// <summary>"inspect": text summary of how the patch is understood (bands, voices, typed cables, diagnostics).</summary>
internal static class InspectCommand
{
    public static int Run(PatchAnalysis analysis, TextWriter output)
    {
        PatchDocument patch = analysis.Patch;
        output.WriteLine($"Rack {patch.RackVersion}: {patch.Modules.Count} modules, {patch.Cables.Count} cables, {analysis.Voices.Count} voices");

        foreach (Band band in Enum.GetValues<Band>())
        {
            List<AnalyzedModule> inBand = analysis.Modules.Where(m => m.Band == band).ToList();
            if (inBand.Count == 0)
            {
                continue;
            }
            output.WriteLine();
            output.WriteLine($"[{band}]");
            if (band == Band.Voice)
            {
                foreach (Voice voice in analysis.Voices)
                {
                    output.WriteLine($"  {voice.Name}");
                    output.WriteLine($"    {string.Join(" → ", voice.ModuleIds.Select(id => analysis.Module(id).Title))}");
                    foreach (AnalyzedModule insert in inBand.Where(m => m.Voice == voice.Index && m.InsertOf is not null))
                    {
                        output.WriteLine($"      + {insert.Title} (insert of {analysis.Module(insert.InsertOf!.Value).Title})");
                    }
                }
                continue;
            }
            foreach (AnalyzedModule module in inBand)
            {
                string attached = module.InsertOf is long host ? $" (insert of {analysis.Module(host).Title})"
                    : module.Rig is AtomicSide rig ? $" ({rig.Description})" : "";
                output.WriteLine($"  {module.Title,-24} {module.Role,-10} {module.Plugin}{attached}");
            }
        }

        output.WriteLine();
        output.WriteLine("[Groups] (fold/unfold units, keys usable with render --unfold)");
        foreach (PatchGroup group in PatchGrouping.Build(analysis))
        {
            output.WriteLine($"  {group.Key,-16} {group.Title}");
            output.WriteLine($"  {"",-16}   {string.Join(", ", group.Members.Select(id => analysis.Module(id).Title))}");
        }

        if (analysis.Modules.Any(m => m.Notes.Count > 0))
        {
            output.WriteLine();
            output.WriteLine("[Tracks] (inside the sequencer: no cable shows it)");
            foreach (AnalyzedModule module in analysis.Modules.Where(m => m.Notes.Count > 0))
            {
                output.WriteLine($"  {module.Title}");
                foreach (string note in module.Notes)
                {
                    output.WriteLine($"    {note}");
                }
            }
        }

        output.WriteLine();
        output.WriteLine("[Cables]");
        foreach (AnalyzedCable cable in analysis.Cables.OrderBy(c => c.Signal))
        {
            string from = analysis.Module(cable.Cable.From.ModuleId).Title;
            string to = analysis.Module(cable.Cable.To.ModuleId).Title;
            output.WriteLine($"  {cable.Signal,-6} {from} '{cable.FromPort}' → {to} '{cable.ToPort}'   ~ {cable.SuggestedIntent}");
        }
        foreach (AnalyzedCable cable in analysis.InsideCables)
        {
            output.WriteLine($"  {cable.Signal,-6} inside {analysis.Module(cable.Cable.From.ModuleId).Title}: '{cable.FromPort}' → '{cable.ToPort}'");
        }

        if (analysis.Loops.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("[Loops] (feedback, cross-modulation)");
            foreach (IReadOnlyList<long> loop in analysis.Loops)
            {
                // A loop of one says its cables; a wider one the kinds of signal going round.
                IEnumerable<string> signals = analysis.Cables
                    .Where(c => loop.Contains(c.Cable.From.ModuleId) && loop.Contains(c.Cable.To.ModuleId) && c.Cable.From.ModuleId != c.Cable.To.ModuleId)
                    .Select(c => c.Signal.ToString().ToLowerInvariant()).Distinct();
                output.WriteLine(loop.Count == 1 ? $"  {analysis.DescribeLoop(loop)}" : $"  {analysis.DescribeLoop(loop)}   ({string.Join(", ", signals)})");
            }
        }

        if (analysis.Diagnostics.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("[Diagnostics]");
            foreach (string diagnostic in analysis.Diagnostics)
            {
                output.WriteLine($"  ! {diagnostic}");
            }
        }
        return 0;
    }
}