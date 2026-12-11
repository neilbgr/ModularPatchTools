namespace ModularPatchTools.Diagram.Analysis;

/// <summary>Whether cable colors say what a cable carries (<see cref="SignalClassifier.DefaultPalette"/>).</summary>
public enum ColorConvention
{
    /// <summary>Colors type the cables, unless most of the cables whose ports say their type disagree with their color.</summary>
    Auto,

    /// <summary>Colors always type the cables they're in the palette for.</summary>
    Follow,

    /// <summary>Colors are ignored: ports and roles alone type the cables.</summary>
    Ignore,
}