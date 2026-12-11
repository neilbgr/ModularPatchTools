using ModularPatchTools.Core.Catalog;
using ModularPatchTools.Diagram.Analysis;

namespace ModularPatchTools.Tests;

public class SignalClassifierTests
{
    private readonly SignalClassifier classifier = new SignalClassifier();

    [Fact]
    public void ACvOutputIntoAPitchInputIsPitchEvidence() =>
        // A sequencer's CV row into a V/Oct carries pitch: a yellow cable there agrees with the convention.
        Assert.Equal(SignalType.Pitch, SignalClassifier.Evidence("CV", "V/Oct", Role.Time, Role.Source));

    [Fact]
    public void ColorWinsOverDestinationPort()
    {
        // Pitch patched into an envelope's Attack input (key tracking) is still pitch.
        (SignalType type, string? mismatch) = classifier.Classify("#ffd452", "1V/octave pitch", "Attack", Role.Io, Role.Controller);

        Assert.Equal(SignalType.Pitch, type);
        Assert.Null(mismatch);
    }

    [Fact]
    public void MismatchBetweenColorAndOutputIsReported()
    {
        (SignalType type, string? mismatch) = classifier.Classify("#ff5252", "Gate", "Left", Role.Io, Role.Modifier);

        Assert.Equal(SignalType.Audio, type);
        Assert.NotNull(mismatch);
    }

    [Theory]
    [InlineData("Clk 2", "Trigger", SignalType.Gate)]
    [InlineData("Sequence", "Pitch (1V/octave)", SignalType.Pitch)]
    [InlineData("Signal", "Pulse width CV", SignalType.Cv)]
    public void UnknownColorFallsBackToPortNames(string fromPort, string toPort, SignalType expected) =>
        Assert.Equal(expected, classifier.Classify("#123456", fromPort, toPort, Role.Controller, Role.Source).Type);

    [Fact]
    public void UnknownColorBetweenAudioRolesIsAudio() =>
        Assert.Equal(SignalType.Audio, classifier.Classify(null, "Out", "In", Role.Source, Role.Modifier).Type);

    [Theory]
    [InlineData("Velocity Zone B", "1V/octave pitch")]
    [InlineData("Aftertouch", "Pitch")]
    public void ExpressionOutputsAreCvWhereverTheyGo(string fromPort, string toPort) =>
        Assert.Equal(SignalType.Cv, classifier.Classify("#00b56e", fromPort, toPort, Role.Io, Role.Pitch).Type);

    [Fact]
    public void RetriggerIsAGate() =>
        Assert.Equal(SignalType.Gate, classifier.Classify(null, "Retrigger", "Retrigger (poly)", Role.Io, Role.Io).Type);

    [Fact]
    public void AnInputNamedCvTakesAModulationEvenFromAProcessor() =>
        Assert.Equal(SignalType.Cv, classifier.Classify(null, "Channel", "Channel 2 CV", Role.Modifier, Role.Mixer).Type);

    [Fact]
    public void ASourceOutputIntoAnAudioInputIsAudioWhateverTheColor()
    {
        (SignalType type, string? mismatch) = classifier.Classify("#52beff", "Pulse", "In", Role.Source, Role.Effect);
        Assert.Equal(SignalType.Audio, type);
        Assert.NotNull(mismatch);
    }

    [Theory]
    [InlineData("Clock")]
    [InlineData("FM")]
    public void ASourceOutputIntoAControlInputKeepsItsColor(string toPort)
    {
        (SignalType type, string? mismatch) = classifier.Classify("#52beff", "Pulse", toPort, Role.Source, Role.Effect);
        Assert.Equal(SignalType.Gate, type);
        Assert.Null(mismatch);
    }

    [Fact]
    public void AnEffectOutputIsAudioWhereverItGoes()
    {
        Assert.Equal(SignalType.Audio, classifier.Classify(null, "Left", "In1", Role.Effect, Role.Controller).Type);
        Assert.Equal(SignalType.Cv, classifier.Classify(null, "Left", "Level CV", Role.Effect, Role.Controller).Type);
    }

    [Fact]
    public void ALogicModuleTakesGates() =>
        Assert.Equal(SignalType.Gate, classifier.Classify(null, "Cell 5 · CC 31", "Logic signal B", Role.Io, Role.Time, SignalClassifier.InputsOf(new[] { "Logic", "Polyphonic" })).Type);

    [Fact]
    public void AnEnvelopeFollowerTakesAudio() =>
        Assert.Equal(SignalType.Audio, classifier.Classify(null, "Max", "External source", Role.Controller, Role.Controller, SignalClassifier.InputsOf(new[] { "Envelope follower", "Utility" })).Type);

    [Fact]
    public void AComparatorTaggedLogicTakesAnySignal() =>
        Assert.Null(SignalClassifier.InputsOf(new[] { "Distortion", "Logic", "Waveshaper" }));

    [Theory]
    [InlineData(new[] { "Logic", "Sample and hold" }, SignalType.Cv)]
    [InlineData(new[] { "Switch", "Logic" }, null)]
    [InlineData(new[] { "Logic", "VCA" }, null)]
    [InlineData(new[] { "Logic, Utility" }, SignalType.Gate)]
    [InlineData(new[] { "Clock modulator", "Logic", "Poly" }, SignalType.Gate)]
    [InlineData(new[] { "S&H" }, SignalType.Cv)]
    public void WhatAModuleTakesComesFromAllItsTags(string[] tags, SignalType? expected) =>
        Assert.Equal(expected, SignalClassifier.InputsOf(tags));

    [Fact]
    public void ANoiseIntoASampleAndHoldIsCv() =>
        Assert.Equal(SignalType.Cv, classifier.Classify(null, "White", "In", Role.Source, Role.Controller, SignalClassifier.InputsOf(new[] { "Sample and hold" })).Type);

    [Fact]
    public void AnOscillatorIntoARingModulatorsModInputIsStillAudio()
    {
        (SignalType type, string? mismatch) = classifier.Classify("#52beff", "Sine", "Mod", Role.Source, Role.Modifier);
        Assert.Equal(SignalType.Audio, type);
        Assert.NotNull(mismatch);
    }
}