using LedCube.App.VisualizerBuilder;
using LedCube.Core.Audio;
using LedCube.Core.Devices;
using LedCube.Core.Scene;
using LedCube.Core.Visualization;
using LedCube.Core.Visualization.Builder;

namespace LedCube.Tests;

public sealed class VisualizerBuilderTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ExistingDefinitionsKeepTheirEightBandSelection(int version)
    {
        var definition = VisualizerDefinitionSerializer.Deserialize($$"""
            { "schemaVersion": {{version}}, "layers": [{ "source": { "kind": "audioBand", "band": 7 } }] }
            """);
        var source = Assert.Single(definition.Layers).Source;

        Assert.Equal(2, definition.SchemaVersion);
        Assert.Equal(FrequencyBandLayout.EightBands, source.BandLayout);
        Assert.Equal(7, source.Band);
        Assert.Equal(0, source.ThreeBand);
        Assert.DoesNotContain("bandLayout", VisualizerDefinitionSerializer.Serialize(definition), StringComparison.Ordinal);
        Assert.True(VisualizerDefinitionValidator.Validate(definition).IsValid);
    }

    [Fact]
    public void LayoutSelectsItsOwnAnalyzerSignalWithoutChangingCalibration()
    {
        var audio = AudioAnalysisSnapshot.Silence with
        {
            BuilderSpectrum = [.02, .03, 0, 0, 0, 0, 0, .04],
            BuilderThreeBandSpectrum = [.08, .1, .2]
        };
        var source = new ControlSourceDefinition { Kind = ControlSourceKind.AudioBand, Band = 7, ThreeBand = 1 };

        var eight = ControlSourceEvaluator.Evaluate(source, audio, TimeSpan.Zero);
        source.BandLayout = FrequencyBandLayout.ThreeBands;
        Assert.Equal(.5, ControlSourceEvaluator.Evaluate(source, audio, TimeSpan.Zero), 6);
        source.BandLayout = FrequencyBandLayout.EightBands;
        Assert.Equal(.04 / .14, eight, 6);
        Assert.Equal(eight, ControlSourceEvaluator.Evaluate(source, audio, TimeSpan.Zero));
    }

    [Fact]
    public void DefinitionJsonRoundTripsAndIgnoresUnknownOptionalFields()
    {
        var definition = VisualizerPresets.CreateRain();
        var json = VisualizerDefinitionSerializer.Serialize(definition);
        json = json.Replace("\"description\":", "\"futureEditorHint\": { \"snap\": true }, \"description\":");

        var copy = VisualizerDefinitionSerializer.Deserialize(json);

        Assert.Equal(VisualizerDefinition.CurrentSchemaVersion, copy.SchemaVersion);
        Assert.Equal(definition.Name, copy.Name);
        Assert.Equal(EffectKind.Rain, copy.Layers.Single().Effect);
        Assert.Equal(ControlSourceKind.OverallLevel, copy.Layers.Single().Source.Kind);
    }

    [Fact]
    public void NewerSchemaVersionIsRejectedWithoutCrashingDeserializer()
    {
        var definition = VisualizerPresets.CreateBeatPulse();
        definition.SchemaVersion = VisualizerDefinition.CurrentSchemaVersion + 1;

        var parsed = VisualizerDefinitionSerializer.Deserialize(VisualizerDefinitionSerializer.Serialize(definition));
        var validation = VisualizerDefinitionValidator.Validate(parsed);

        Assert.False(validation.IsValid);
        Assert.Contains(validation.Errors, error => error.Contains("newer than supported", StringComparison.Ordinal));
    }

    [Fact]
    public void VersionOneDefinitionsMigrateWithoutLosingFixedOrGradientColors()
    {
        const string json = """
        {
          "schemaVersion": 1,
          "id": "legacy",
          "name": "Legacy Gradient",
          "layers": [{
            "name": "Legacy Layer",
            "effect": "fullVolume",
            "source": { "kind": "overallLevel" },
            "spatial": {},
            "color": {
              "kind": "gradient",
              "primary": { "red": 1, "green": 2, "blue": 3 },
              "secondary": { "red": 4, "green": 5, "blue": 6 }
            },
            "timing": {}
          }]
        }
        """;

        var migrated = VisualizerDefinitionSerializer.Deserialize(json);

        Assert.Equal(VisualizerDefinition.CurrentSchemaVersion, migrated.SchemaVersion);
        Assert.Equal(ColorMappingKind.Gradient, migrated.Layers[0].Color.Kind);
        Assert.Equal(new RgbColorDefinition(1, 2, 3), migrated.Layers[0].Color.Primary);
        Assert.Equal(new RgbColorDefinition(4, 5, 6), migrated.Layers[0].Color.Secondary);
        Assert.Equal(1, migrated.Layers[0].Source.ReactionStrength);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void LegacyDefinitionsKeepTheirRenderingAndOmitNewParameterSections(int version)
    {
        var legacy = $$"""
        {
          "schemaVersion": {{version}},
          "id": "legacy-plane",
          "name": "Legacy Plane",
          "layers": [{
            "effect": "plane",
            "source": { "kind": "constant" },
            "spatial": { "axis": "x", "offset": 0.5 },
            "color": { "primary": { "red": 37, "green": 51, "blue": 100 } },
            "timing": { "speed": 0 }
          }]
        }
        """;

        var definition = VisualizerDefinitionSerializer.Deserialize(legacy);
        Assert.Equal(2, definition.SchemaVersion);
        Assert.Equal("legacy-plane", definition.Id);
        var serialized = VisualizerDefinitionSerializer.Serialize(definition);
        foreach (var section in new[] { "wave", "helix", "particles", "sphere", "scanner" })
            Assert.DoesNotContain($"\"{section}\":", serialized, StringComparison.Ordinal);

        var scene = new VoxelScene(9, 5, 7);
        new CustomVisualizerRuntime(VisualizerDefinitionSerializer.Deserialize(serialized))
            .Render(scene, AudioAnalysisSnapshot.Silence, Frame());
        Assert.Equal(35, scene.CountLitVoxels());
        Assert.Equal(VoxelColor.FromRgb(37, 51, 100), scene[4, 2, 3]);
        Assert.False(scene[3, 2, 3].IsLit);
    }

    [Fact]
    public async Task NewEffectParametersRoundTripThroughTheDefinitionStore()
    {
        var definition = new VisualizerDefinition
        {
            Id = "new-effects",
            Name = "New Effects",
            Layers =
            [
                new() { Effect = EffectKind.Wave, Wave = new WaveParameters { Amplitude = .2, Wavelength = .75 } },
                new() { Effect = EffectKind.Helix, Helix = new HelixParameters { Radius = .25, Turns = 3.5 } },
                new() { Effect = EffectKind.Particles, Particles = new ParticleParameters { Spread = .75, TrailSeconds = .4 } },
                new() { Effect = EffectKind.Sphere, Sphere = new SphereParameters { Radius = .4, Expansion = .1 } },
                new() { Effect = EffectKind.Scanner, Scanner = new ScannerParameters { TrailSeconds = .6 } }
            ]
        };
        foreach (var layer in definition.Layers)
        {
            layer.Source.Kind = ControlSourceKind.AudioBand;
            layer.Source.Band = 6;
            layer.Source.ReactionStrength = 1.5;
            layer.Color.Kind = ColorMappingKind.Rainbow;
            layer.Spatial.Axis = Axis.Y;
            layer.Spatial.Direction = -1;
            layer.Timing.Speed = .75;
            layer.Blend = BlendMode.Additive;
        }

        var directory = Directory.CreateTempSubdirectory("ledcube-effects-");
        try
        {
            var store = new JsonVisualizerDefinitionStore(directory.FullName);
            var path = await store.SaveAsync(definition);
            var loaded = await store.LoadAsync(path);

            Assert.Equal(2, loaded.SchemaVersion);
            Assert.Equal(definition.Id, loaded.Id);
            Assert.Equal(definition.Layers.Select(layer => layer.Effect), loaded.Layers.Select(layer => layer.Effect));
            Assert.Equal((.2, .75), (loaded.Layers[0].Wave!.Amplitude, loaded.Layers[0].Wave!.Wavelength));
            Assert.Equal((.25, 3.5), (loaded.Layers[1].Helix!.Radius, loaded.Layers[1].Helix!.Turns));
            Assert.Equal((.75, .4), (loaded.Layers[2].Particles!.Spread, loaded.Layers[2].Particles!.TrailSeconds));
            Assert.Equal((.4, .1), (loaded.Layers[3].Sphere!.Radius, loaded.Layers[3].Sphere!.Expansion));
            Assert.Equal(.6, loaded.Layers[4].Scanner!.TrailSeconds);
            Assert.Equal(VisualizerDefinitionSerializer.Serialize(definition), VisualizerDefinitionSerializer.Serialize(loaded));
            Assert.Single(await store.ListAsync());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void NewEffectValidationRejectsInvalidParameters()
    {
        var definition = new VisualizerDefinition
        {
            Layers =
            [
                new() { Effect = EffectKind.Wave, Wave = new WaveParameters { Wavelength = 0, Amplitude = double.NaN } },
                new() { Effect = EffectKind.Helix, Helix = new HelixParameters { Radius = .51, Turns = -1 } },
                new() { Effect = EffectKind.Particles, Particles = new ParticleParameters { Spread = 1.1, TrailSeconds = -1 } },
                new() { Effect = EffectKind.Sphere, Sphere = new SphereParameters { Radius = -.1, Expansion = .51 } },
                new() { Effect = EffectKind.Scanner, Scanner = new ScannerParameters { TrailSeconds = double.PositiveInfinity } }
            ]
        };
        definition.Layers[4].Spatial.Axis = (Axis)99;
        definition.Layers[4].Timing.Phase = 2;

        var result = VisualizerDefinitionValidator.Validate(definition);

        Assert.False(result.IsValid);
        Assert.Equal(11, result.Errors.Count);
        Assert.Contains(result.Errors, error => error.StartsWith("Layer 1 wave wavelength", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.StartsWith("Layer 2 helix radius", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.StartsWith("Layer 3 particle spread", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.StartsWith("Layer 4 sphere expansion", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.StartsWith("Layer 5 scanner trail time", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidationReportsMalformedLayerParameters()
    {
        var definition = VisualizerPresets.CreateRain();
        definition.Name = "";
        definition.Layers[0].Spatial.Direction = 0;
        definition.Layers[0].Color.Brightness = double.NaN;

        var result = VisualizerDefinitionValidator.Validate(definition);

        Assert.False(result.IsValid);
        Assert.Equal(3, result.Errors.Count);
    }

    [Fact]
    public void EnabledLayerOrderControlsOverwriteComposition()
    {
        var red = SolidLayer("red", new RgbColorDefinition(255, 0, 0));
        var blue = SolidLayer("blue", new RgbColorDefinition(0, 0, 255));
        var definition = new VisualizerDefinition { Name = "Order", Layers = [red, blue] };
        var runtime = new CustomVisualizerRuntime(definition);
        var scene = new VoxelScene(3, 4, 5);

        runtime.Render(scene, AudioAnalysisSnapshot.Silence, Frame());
        Assert.Equal(VoxelColor.Blue, scene[1, 2, 3]);

        definition.Layers = [blue, red];
        Assert.True(runtime.TryUpdate(definition));
        runtime.Render(scene, AudioAnalysisSnapshot.Silence, Frame());
        Assert.Equal(VoxelColor.Red, scene[1, 2, 3]);
    }

    [Fact]
    public void InvalidLiveEditPreservesLastCompiledOutput()
    {
        var definition = new VisualizerDefinition { Name = "Stable", Layers = [SolidLayer("red", new RgbColorDefinition(255, 0, 0))] };
        var runtime = new CustomVisualizerRuntime(definition);
        var scene = new VoxelScene(2, 2, 2);
        definition.Layers[0].Color.Primary = new RgbColorDefinition(0, 0, 255);
        definition.Layers[0].Spatial.Thickness = 0;

        Assert.False(runtime.TryUpdate(definition));
        runtime.Render(scene, AudioAnalysisSnapshot.Silence, Frame());
        Assert.Equal(VoxelColor.Red, scene[0, 0, 0]);
    }

    [Fact]
    public void ControlSourcesEvaluateExpectedAudioAndTimeValues()
    {
        var audio = Snapshot(level: .4, bands: [.1, .7], beat: false, beatEnvelope: .8);

        Assert.Equal(1, ControlSourceEvaluator.Evaluate(new ControlSourceDefinition
            { Kind = ControlSourceKind.Constant, Constant = .25 }, audio, TimeSpan.Zero), 6);
        Assert.Equal(.4 / (.4 + .05), ControlSourceEvaluator.Evaluate(new ControlSourceDefinition
            { Kind = ControlSourceKind.OverallLevel }, audio, TimeSpan.Zero), 6);
        Assert.Equal(.7 / (.7 + .10), ControlSourceEvaluator.Evaluate(new ControlSourceDefinition
            { Kind = ControlSourceKind.AudioBand, Band = 1 }, audio, TimeSpan.Zero), 6);
        var shapedBeat = Math.Pow(.8, .65);
        Assert.Equal(shapedBeat / (1 + shapedBeat), ControlSourceEvaluator.Evaluate(new ControlSourceDefinition
            { Kind = ControlSourceKind.BeatTrigger }, audio, TimeSpan.Zero), 6);
        Assert.Equal(1, ControlSourceEvaluator.Evaluate(new ControlSourceDefinition
            { Kind = ControlSourceKind.Oscillator, Frequency = 1, Phase = .25 }, audio, TimeSpan.Zero), 6);
    }

    [Fact]
    public void GradientColorMappingInterpolatesAndAdaptsToMonochrome()
    {
        var mapping = new ColorMappingDefinition
        {
            Kind = ColorMappingKind.Gradient, AudioDrivenIntensity = false,
            Primary = new RgbColorDefinition(255, 0, 0), Secondary = new RgbColorDefinition(0, 0, 255)
        };

        var rgb = ColorMapper.Map(mapping, .5, 0, DeviceCapabilities.Rgb);
        var mono = ColorMapper.Map(mapping, .5, 0, DeviceCapabilities.MonochromeIntensity);

        Assert.Equal(new VoxelColor(128, 0, 128, 36), rgb);
        Assert.Equal(mono.R, mono.G);
        Assert.Equal(mono.G, mono.B);
        Assert.Equal(mono.B, mono.Intensity);
    }

    [Theory]
    [InlineData(3, 5, 7)]
    [InlineData(8, 8, 32)]
    [InlineData(16, 16, 16)]
    public void PresetsRenderAcrossArbitraryDimensions(int width, int depth, int height)
    {
        foreach (var definition in VisualizerPresets.CreateAll())
        {
            var runtime = new CustomVisualizerRuntime(definition);
            var scene = new VoxelScene(width, depth, height);
            runtime.Render(scene, Snapshot(.7, [.2, .4, .6, .8, .9, .5, .3, .1], true, 1), Frame());
            Assert.True(scene.CountLitVoxels() > 0, definition.Name);
        }
    }

    private static LayerDefinition SolidLayer(string name, RgbColorDefinition color) => new()
    {
        Name = name, Effect = EffectKind.FullVolume, Blend = BlendMode.Overwrite,
        Source = new ControlSourceDefinition { Kind = ControlSourceKind.Constant, Constant = 1 },
        Color = new ColorMappingDefinition { Primary = color, AudioDrivenIntensity = false }
    };

    private static VisualizationFrame Frame() => new(TimeSpan.FromSeconds(.25), TimeSpan.FromMilliseconds(50), 1, DeviceCapabilities.Rgb);

    private static AudioAnalysisSnapshot Snapshot(double level, IReadOnlyList<double> bands, bool beat, double beatEnvelope) =>
        new(level, level, level, bands, bands, bands, bands.FirstOrDefault(), 0, 0, beat, beatEnvelope, DateTimeOffset.UtcNow);
}
