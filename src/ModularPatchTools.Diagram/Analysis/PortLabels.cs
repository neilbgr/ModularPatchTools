using ModularPatchTools.Core.Patch;

namespace ModularPatchTools.Diagram.Analysis;

/// <summary>
/// Aluminium's Fader, Faders2, Faders4 and Buttons rename their ports after the label typed above each fader or button
/// ("Fader 2" becomes "Cutoff"), PadX after its one label ("Lane 3" becomes "Drums 3"): the name the module itself shows.
/// So do Tessera's Auto Out and Drum Out, after their track's lanes (see <see cref="SequencerTracks"/>).
/// </summary>
public static class PortLabels
{
    /// <summary>The port named as its module names it from <see cref="PatchModule.Labels"/>; unlabeled ports are unchanged.</summary>
    public static string Name(PatchModule module, int index, string port, bool input)
    {
        if (module.Mixer is MixerPorts mixer)
        {
            return (input ? mixer.Inputs : mixer.Outputs).ElementAtOrDefault(index) ?? port;
        }
        if (module.Plugin == "Tessera")
        {
            return Tessera(module, index, port, input);
        }
        if (module.Plugin != "Aluminium")
        {
            return port;
        }
        if (module.Model == "PadX")
        {
            return Label(module, 0) is string lane
                ? input ? $"{lane} (poly)" : $"{lane} {index + 1}"
                : port;
        }
        return module.Model is "Fader" or "Faders2" or "Faders4" or "Buttons" && Label(module, index) is string label ? label : port;
    }

    /// <summary>Auto Out shows each lane by its jack; Drum Out renames its jacks after the drums ("Snare pitch").</summary>
    private static string Tessera(PatchModule module, int index, string port, bool input)
    {
        if (input)
        {
            return port;
        }
        if (module.Model == "AutoOut")
        {
            return Label(module, index) is string lane ? $"AUTO {index + 1} · {lane}" : port;
        }
        (int drum, string what) = index switch
        {
            < 8 => (index, ""),
            >= 11 and <= 18 => (index - 11, " velocity"),
            >= 21 and <= 28 => (index - 21, " timbre"),
            >= 29 and <= 36 => (index - 29, " pressure"),
            >= 38 and <= 45 => (index - 38, " pitch"),
            _ => (-1, ""),
        };
        return module.Model == "DrumOut" && drum >= 0 && Label(module, drum) is string name ? name + what : port;
    }

    /// <summary>Whether <see cref="Name"/> names this port after a typed label.</summary>
    public static bool IsLabeled(PatchModule module, int index, bool input) => Name(module, index, "", input).Length > 0;

    private static string? Label(PatchModule module, int index) => index < module.Labels.Count && module.Labels[index].Length > 0 ? module.Labels[index] : null;
}