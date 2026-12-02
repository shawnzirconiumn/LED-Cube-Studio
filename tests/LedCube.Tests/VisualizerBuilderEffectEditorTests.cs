using LedCube.App.ViewModels;
using LedCube.App.VisualizerBuilder;
using LedCube.Core.Audio;
using LedCube.Core.Devices;
using LedCube.Core.Scene;
using LedCube.Core.Visualization;
using LedCube.Core.Visualization.Builder;

namespace LedCube.Tests;

public sealed class VisualizerBuilderEffectEditorTests
{
    private static readonly VisualizationFrame PreviewFrame =
        new(TimeSpan.FromSeconds(.25), TimeSpan.FromMilliseconds(50), 1, DeviceCapabilities.Rgb);

    [Fact]
    public void AddLayerOffersAllTenEffects()
    {
        var builder = new VisualizerBuilderViewModel();

        Assert.Equal(["Volume", "Plane", "Spectrum Columns", "Pulse", "Rain", "Wave", "Helix", "Particles", "Sphere", "Scanner"],
            builder.EffectChoices);
        Assert.False(builder.ShowAdvancedControls);
        Assert.False(builder.ShowExpertControls);
    }

    [Theory]
    [InlineData("Wave", EffectKind.Wave, .5, ColorMappingKind.Gradient, false)]
    [InlineData("Helix", EffectKind.Helix, .35, ColorMappingKind.Gradient, false)]
    [InlineData("Particles", EffectKind.Particles, .6, ColorMappingKind.Gradient, false)]
    [InlineData("Sphere", EffectKind.Sphere, .45, ColorMappingKind.Fixed, false)]
    [InlineData("Scanner", EffectKind.Scanner, .7, ColorMappingKind.Fixed, true)]
    public void NewLayersStartVisibleAndAnimateInSilence(string choice, EffectKind effect, double speed,
        ColorMappingKind color, bool audioDrivenIntensity)
    {
        var builder = new VisualizerBuilderViewModel();
        Assert.False(builder.IsDirty);
        var layer = Add(builder, choice);
        Assert.True(builder.IsDirty);
        Assert.True(layer.Enabled);
        Assert.Equal(effect, layer.Effect);
        Assert.Equal(ControlSourceKind.Constant, layer.SourceKind);
        Assert.Equal(Axis.Z, layer.Axis);
        Assert.Equal(1, layer.Direction);
        Assert.Equal(speed, layer.Speed);
        Assert.Equal(color, layer.ColorMapping);
        Assert.Equal(audioDrivenIntensity, layer.AudioDrivenIntensity);
        Assert.Equal(100, layer.IntensityPercent);

        switch (effect)
        {
            case EffectKind.Wave:
                Assert.Equal(100, layer.WavelengthPercent);
                Assert.Equal(35, layer.WaveAmplitudePercent);
                break;
            case EffectKind.Helix:
                Assert.Equal(35, layer.RadiusPercent);
                Assert.Equal(1.25, layer.HelixTurns);
                break;
            case EffectKind.Particles:
                Assert.Equal(20, layer.DensityPercent);
                Assert.Equal(72, layer.ParticleSpreadDegrees);
                Assert.Equal(1, layer.Lifetime);
                Assert.Equal(.2, layer.TrailSeconds);
                Assert.Equal(50, layer.ParticleFadePercent);
                break;
            case EffectKind.Sphere:
                Assert.Equal(33, layer.RadiusPercent);
                Assert.Equal(15, layer.ThicknessPercent);
                Assert.Equal(8, layer.SphereExpansionPercent);
                break;
            case EffectKind.Scanner:
                Assert.Equal(15, layer.ThicknessPercent);
                Assert.Equal(.25, layer.TrailSeconds);
                break;
        }

        builder.Layers[0].Enabled = false;
        Assert.False(builder.HasValidationMessage);
        var initial = Render(builder.Runtime, PreviewFrame with { Elapsed = TimeSpan.Zero });
        Assert.InRange(initial.Count(voxel => voxel.IsLit), 1, 511);
        Assert.NotEqual(initial, Render(builder.Runtime, PreviewFrame));
    }

    [Theory]
    [InlineData("Wave", "cube/s")]
    [InlineData("Helix", "rev/s")]
    [InlineData("Particles", "cube/s")]
    [InlineData("Sphere", "cycle/s")]
    [InlineData("Scanner", "cube/s")]
    public void ModesExposeOnlyParametersThatTheSelectedEffectUses(string effect, string speedUnits)
    {
        var builder = new VisualizerBuilderViewModel();
        var layer = Add(builder, effect);
        layer.SourceChoice = "Music Loudness";
        Assert.True(layer.ShowSpeed);
        Assert.EndsWith(speedUnits, layer.SpeedDisplay, StringComparison.Ordinal);
        Assert.Equal(effect == "Wave", layer.ShowWaveShape);
        Assert.Equal(effect is "Helix" or "Sphere", layer.ShowRadius);
        Assert.Equal(effect == "Helix", layer.ShowHelixTurns);
        Assert.Equal(effect == "Particles", layer.ShowDensity);
        Assert.Equal(effect == "Particles", layer.ShowParticleSpread);
        Assert.Equal(effect == "Sphere", layer.ShowSphereExpansion);
        Assert.Equal(effect is "Sphere" or "Scanner", layer.ShowThickness);
        Assert.Equal(effect == "Scanner", layer.ShowTrailTime);
        Assert.False(layer.ShowAxis);
        Assert.False(layer.ShowDirection);
        Assert.False(layer.ShowLifetime);
        Assert.False(layer.ShowAudioIntensity);
        Assert.False(layer.ShowOffset);
        Assert.False(layer.ShowDecay);

        builder.SelectedMode = BuilderMode.Advanced;
        Assert.True(builder.ShowAdvancedControls);
        Assert.False(builder.ShowExpertControls);
        Assert.Equal(effect != "Sphere", layer.ShowAxis);
        Assert.True(layer.ShowDirection);
        Assert.Equal(effect == "Particles", layer.ShowLifetime);
        Assert.Equal(effect is "Particles" or "Scanner", layer.ShowTrailTime);
        Assert.Equal(effect != "Particles", layer.ShowAudioIntensity);
        Assert.True(layer.ShowReactionStrength);
        if (effect == "Sphere")
        {
            layer.ColorMappingChoice = "Rainbow";
            Assert.True(layer.ShowAxis);
            Assert.Equal("Color Axis", layer.AxisLabel);
        }

        builder.SelectedMode = BuilderMode.Expert;
        Assert.True(builder.ShowAdvancedControls);
        Assert.True(builder.ShowExpertControls);
        Assert.True(layer.ShowExpertParameters);
        Assert.True(layer.ShowMotionPhase);
        Assert.Equal(effect == "Particles", layer.ShowParticleFade);
        Assert.Equal(100, layer.SpeedMaximum);
    }

    [Theory]
    [InlineData("Wave", "amplitude")]
    [InlineData("Helix", "helix radius")]
    [InlineData("Sphere", "shell radius")]
    public void ReactionRoutingUpdatesTheControlsAndExplainsContinuousBeatModulation(string effect, string geometry)
    {
        var builder = new VisualizerBuilderViewModel { SelectedMode = BuilderMode.Advanced };
        var layer = Add(builder, effect);
        Assert.False(layer.ShowAudioIntensity);

        layer.SourceChoice = "Beat";
        Assert.True(layer.ShowAudioIntensity);
        Assert.Contains(geometry, layer.ReactToHelp, StringComparison.Ordinal);
        Assert.Contains(geometry, layer.ReactionStrengthHelp, StringComparison.Ordinal);
        Assert.Contains("continuously modulates", layer.ReactToHelp, StringComparison.Ordinal);

        layer.ReactionTargetChoice = "Brightness";
        Assert.True(layer.ToDefinition().Color.AudioDrivenIntensity);
        Assert.Contains("brightness", layer.ReactToHelp, StringComparison.Ordinal);
        Assert.Contains("brightness", layer.ReactionStrengthHelp, StringComparison.Ordinal);

        layer.SourceChoice = "Frequency Band";
        Assert.True(layer.ShowAudioBand);
        Assert.True(layer.ShowReactionStrength);
        layer.SourceChoice = "Automatic Pulse";
        Assert.True(layer.ShowOscillatorFrequency);
        Assert.True(layer.ShowSourcePhase);
        Assert.False(layer.ShowReactionStrength);
    }

    [Fact]
    public void BeatParticlesExposeBurstControlsAndKeepContinuousMotionOffset()
    {
        var builder = new VisualizerBuilderViewModel { SelectedMode = BuilderMode.Expert };
        var particles = Add(builder, "Particles");
        particles.MotionPhasePercent = -45;
        particles.SourceChoice = "Beat";

        Assert.Contains("launch particle bursts", particles.ReactToHelp, StringComparison.Ordinal);
        Assert.Contains("each beat launches", particles.ReactionStrengthHelp, StringComparison.Ordinal);
        Assert.True(particles.ShowReactionStrength);
        Assert.False(particles.ShowMotionPhase);
        Assert.True(particles.ShowExpertParameters);
        Assert.True(particles.ShowParticleFade);
        Assert.False(particles.ShowAudioIntensity);

        particles.SourceChoice = "Automatic Pulse";
        Assert.True(particles.ShowMotionPhase);
        Assert.Equal(-45, particles.MotionPhasePercent);
        Assert.Contains("how many particles", particles.ReactToHelp, StringComparison.Ordinal);
    }

    [Fact]
    public void ScannerCanTurnAudioResponseOffWithoutDiscardingItsInputSettings()
    {
        var builder = new VisualizerBuilderViewModel { SelectedMode = BuilderMode.Advanced };
        var scanner = Add(builder, "Scanner");
        scanner.SourceChoice = "Frequency Band";
        scanner.Band = 6;
        scanner.ReactionStrengthPercent = 180;
        Assert.Equal("Brightness", scanner.ReactionTargetChoice);
        Assert.True(scanner.ShowAudioBand);

        scanner.ReactionTargetChoice = "Off";
        Assert.True(scanner.ShowAudioBand);
        Assert.False(scanner.ShowReactionStrength);
        Assert.Contains("Reaction Target", scanner.ReactToHelp, StringComparison.Ordinal);

        scanner.ReactionTargetChoice = "Brightness";
        Assert.True(scanner.ShowAudioBand);
        Assert.Equal(6, scanner.Band);
        Assert.Equal(180, scanner.ReactionStrengthPercent);
        scanner.SourceChoice = "Beat";
        Assert.Contains("continuously modulates", scanner.ReactToHelp, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadingOptionalParameterDefaultsDoesNotMaterializeAnEdit()
    {
        var definition = new LayerDefinition { Effect = EffectKind.Wave };
        var edits = 0;
        var layer = new LayerEditorViewModel(definition, () => edits++);

        Assert.Equal(100, layer.WavelengthPercent);
        Assert.Equal(35, layer.WaveAmplitudePercent);
        layer.WavelengthPercent = 100;
        Assert.Null(layer.ToDefinition().Wave);
        Assert.Equal(0, edits);

        layer.WavelengthPercent = 75;
        Assert.Equal(.75, layer.ToDefinition().Wave!.Wavelength);
        Assert.Equal(1, edits);
    }

    [Fact]
    public void EffectConversionPreservesShapeSettingsAndKeepsSharedFieldsValid()
    {
        var builder = new VisualizerBuilderViewModel { SelectedMode = BuilderMode.Advanced };
        var layer = Add(builder, "Sphere");
        layer.ThicknessPercent = 0;
        layer.RadiusPercent = 29;
        layer.DirectionChoice = "Contract First";

        layer.EffectChoice = "Helix";
        Assert.False(builder.HasValidationMessage);
        Assert.Equal(layer.ThicknessMinimumPercent, layer.ThicknessPercent);
        Assert.Equal("Reverse", layer.DirectionChoice);
        layer.RadiusPercent = 40;

        layer.EffectChoice = "Sphere";
        Assert.Equal(29, layer.RadiusPercent, 6);
        Assert.Equal(.4, layer.ToDefinition().Helix!.Radius);
        Assert.Equal("Contract First", layer.DirectionChoice);
    }

    [Fact]
    public async Task EditedEffectsRoundTripThroughSaveAndOpenWithHiddenValuesIntact()
    {
        var directory = Directory.CreateTempSubdirectory("ledcube-effect-editor-");
        try
        {
            var store = new JsonVisualizerDefinitionStore(directory.FullName);
            var builder = new VisualizerBuilderViewModel(store) { SelectedMode = BuilderMode.Expert };
            var wave = Add(builder, "Wave");
            wave.WavelengthPercent = 125;
            wave.WaveAmplitudePercent = 20;
            wave.Speed = 12;
            wave.SourceChoice = "Automatic Pulse";
            wave.Frequency = 11;
            wave.ReactionTargetChoice = "Brightness";
            wave.MotionPhasePercent = 25;
            wave.ColorMappingChoice = "Rainbow";
            wave.RainbowSpeed = -4;
            wave.BlendChoice = "Add Light";
            var helix = Add(builder, "Helix");
            helix.RadiusPercent = 42;
            helix.HelixTurns = 2.75;
            var particles = Add(builder, "Particles");
            particles.ParticleSpreadDegrees = 135;
            particles.ParticleFadePercent = 60;
            particles.Lifetime = 6.5;
            particles.TrailSeconds = .8;
            var sphere = Add(builder, "Sphere");
            sphere.RadiusPercent = 28;
            sphere.SphereExpansionPercent = 12;
            sphere.ThicknessPercent = 0;
            sphere.DirectionChoice = "Contract First";
            var scanner = Add(builder, "Scanner");
            scanner.ThicknessPercent = 17;
            scanner.TrailSeconds = .35;
            scanner.AxisChoice = "Left ↔ Right (X)";
            scanner.DirectionChoice = "High End";

            var waveDefinition = wave.ToDefinition();
            var helixDefinition = helix.ToDefinition();
            var particleDefinition = particles.ToDefinition();
            var sphereDefinition = sphere.ToDefinition();
            var scannerDefinition = scanner.ToDefinition();
            Assert.Equal((1.25, .2), (waveDefinition.Wave!.Wavelength, waveDefinition.Wave.Amplitude));
            Assert.Equal((.42, 2.75), (helixDefinition.Helix!.Radius, helixDefinition.Helix.Turns));
            Assert.Equal((.75, .8), (particleDefinition.Particles!.Spread, particleDefinition.Particles.TrailSeconds));
            Assert.Equal(.6, particleDefinition.Timing.Decay);
            Assert.Equal((.28, .12), (sphereDefinition.Sphere!.Radius, sphereDefinition.Sphere.Expansion));
            Assert.Equal((0d, -1), (sphereDefinition.Spatial.Thickness, sphereDefinition.Spatial.Direction));
            Assert.Equal((.17, .35), (scannerDefinition.Spatial.Thickness, scannerDefinition.Scanner!.TrailSeconds));
            Assert.Equal((Axis.X, -1), (scannerDefinition.Spatial.Axis, scannerDefinition.Spatial.Direction));

            Assert.True(await builder.SaveAsCurrentAsync("Five More Effects"));
            wave.WaveAmplitudePercent = 22;
            Assert.True(builder.IsDirty);
            await builder.SaveCurrentAsync();
            Assert.False(builder.IsDirty);
            Assert.False(builder.HasValidationMessage);
            var savedSnapshot = VisualizerDefinitionSerializer.Serialize(builder.GetDefinitionSnapshot());

            var reopened = new VisualizerBuilderViewModel(store);
            await reopened.InitializeAsync();
            Assert.Single(reopened.SavedVisualizers);
            await ExecuteAsync(reopened.OpenCommand);
            Assert.False(reopened.IsDirty);
            Assert.False(reopened.HasPendingDiscard);
            Assert.Equal(2, reopened.GetDefinitionSnapshot().SchemaVersion);
            Assert.Equal(savedSnapshot, VisualizerDefinitionSerializer.Serialize(reopened.GetDefinitionSnapshot()));

            reopened.SelectedLayer = reopened.Layers[1];
            Assert.Equal(22, reopened.SelectedLayer.WaveAmplitudePercent);
            Assert.Equal(12, reopened.SelectedLayer.SpeedMaximum);
            Assert.Equal(11, reopened.SelectedLayer.FrequencyMaximum);
            Assert.Equal(-4, reopened.SelectedLayer.RainbowSpeedMinimum);
            reopened.SelectedMode = BuilderMode.Expert;
            Assert.Equal(25, reopened.SelectedLayer.MotionPhasePercent);
            Assert.Equal(100, reopened.SelectedLayer.SpeedMaximum);
            reopened.SelectedLayer = reopened.Layers[3];
            Assert.Equal(120, reopened.SelectedLayer.LifetimeMaximum);
            Assert.True(reopened.SelectedLayer.ShowLifetime);
            reopened.SelectedMode = BuilderMode.Simple;
            Assert.False(reopened.SelectedLayer.ShowLifetime);
            Assert.Equal(6.5, reopened.SelectedLayer.LifetimeMaximum);
            reopened.SelectedLayer = reopened.Layers[1];
            Assert.False(reopened.SelectedLayer.ShowAxis);
            Assert.Equal(12, reopened.SelectedLayer.Speed);
            Assert.False(reopened.IsDirty);
            Assert.Equal(savedSnapshot, VisualizerDefinitionSerializer.Serialize(reopened.GetDefinitionSnapshot()));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("Wave")]
    [InlineData("Helix")]
    [InlineData("Particles")]
    [InlineData("Sphere")]
    [InlineData("Scanner")]
    public void EditingNewEffectControlsUpdatesTheAlreadySelectedPreview(string effect)
    {
        var builder = new VisualizerBuilderViewModel();
        builder.RemoveLayerCommand.Execute(null);
        var editor = Add(builder, effect);
        var requests = new List<CustomVisualizerRuntime>();
        builder.PreviewRequested += requests.Add;
        builder.TryNowCommand.Execute(null);
        var preview = Assert.Single(requests);
        var initial = Render(preview, PreviewFrame);

        switch (editor.Effect)
        {
            case EffectKind.Wave: editor.WaveAmplitudePercent = 0; break;
            case EffectKind.Helix: editor.RadiusPercent = 0; break;
            case EffectKind.Particles: editor.DensityPercent = 0; break;
            case EffectKind.Sphere: editor.RadiusPercent = 0; break;
            case EffectKind.Scanner: editor.ThicknessPercent = 80; break;
        }

        Assert.False(builder.HasValidationMessage);
        Assert.Same(preview, builder.Runtime);
        Assert.Single(requests);
        Assert.NotEqual(initial, Render(preview, PreviewFrame));
    }

    private static LayerEditorViewModel Add(VisualizerBuilderViewModel builder, string effect)
    {
        builder.EffectToAdd = effect;
        builder.AddLayerCommand.Execute(null);
        return builder.SelectedLayer!;
    }

    private static VoxelColor[] Render(CustomVisualizerRuntime runtime, VisualizationFrame frame)
    {
        var scene = new VoxelScene(8, 8, 8);
        runtime.Render(scene, AudioAnalysisSnapshot.Silence, frame);
        return Enumerable.Range(0, 512).Select(index => scene[index % 8, index / 8 % 8, index / 64]).ToArray();
    }

    private static async Task ExecuteAsync(AsyncCommand command)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnCanExecuteChanged(object? sender, EventArgs args)
        {
            if (command.CanExecute(null)) completed.TrySetResult();
        }

        command.CanExecuteChanged += OnCanExecuteChanged;
        try
        {
            command.Execute(null);
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            command.CanExecuteChanged -= OnCanExecuteChanged;
        }
    }
}
