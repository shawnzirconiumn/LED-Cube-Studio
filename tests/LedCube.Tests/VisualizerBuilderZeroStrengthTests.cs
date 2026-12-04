using LedCube.Core.Audio;
using LedCube.Core.Devices;
using LedCube.Core.Scene;
using LedCube.Core.Visualization;
using LedCube.Core.Visualization.Builder;

namespace LedCube.Tests;

public sealed class VisualizerBuilderZeroStrengthTests
{
    private const double NearZero = .000001;
    private static readonly ControlSourceKind[] AudioSources =
        [ControlSourceKind.OverallLevel, ControlSourceKind.AudioBand, ControlSourceKind.BeatTrigger];
    private static readonly AudioAnalysisSnapshot ActiveAudio = AudioAnalysisSnapshot.Silence with
    {
        RawLevel = .28,
        Spectrum = [.84, .98, .91, .85, .82, .92, .83, .87],
        BuilderSpectrum = [.16, .28, .19, .18, .13, .24, .14, .2],
        IsBeat = true,
        BeatEnvelope = .86
    };

    [Theory]
    [InlineData(EffectKind.FullVolume)]
    [InlineData(EffectKind.Plane)]
    [InlineData(EffectKind.Wave)]
    [InlineData(EffectKind.Helix)]
    [InlineData(EffectKind.Sphere)]
    [InlineData(EffectKind.Scanner)]
    public void AudioBrightnessIsDarkAtZeroAndDoesNotFlashNearZero(EffectKind effect)
    {
        var layer = MakeLayer(effect, audioDrivenIntensity: true);
        foreach (var kind in AudioSources)
        {
            layer.Source.Kind = kind;
            layer.Source.ReactionStrength = 0;
            Assert.Equal(0, Render(layer, ActiveAudio).CountLitVoxels());
            layer.Source.ReactionStrength = NearZero;
            Assert.Equal(0, Render(layer, ActiveAudio).CountLitVoxels());
            layer.Source.ReactionStrength = 1;
            Assert.True(Render(layer, ActiveAudio).CountLitVoxels() > 0, $"{effect} should respond to {kind} at 100%.");
        }
    }

    [Theory]
    [InlineData(EffectKind.Wave)]
    [InlineData(EffectKind.Helix)]
    [InlineData(EffectKind.Sphere)]
    public void ZeroAndNearZeroKeepIndependentMovementWithoutAudioModulation(EffectKind effect)
    {
        var layer = MakeLayer(effect, audioDrivenIntensity: false);
        var constant = Cells(Render(layer, ActiveAudio));
        var laterConstant = Cells(Render(layer, ActiveAudio, elapsed: .90));
        Assert.NotEqual(constant, laterConstant);

        foreach (var kind in AudioSources)
        {
            layer.Source.Kind = kind;
            layer.Source.ReactionStrength = 0;
            Assert.Equal(constant, Cells(Render(layer, ActiveAudio)));
            Assert.Equal(constant, Cells(Render(layer, AudioAnalysisSnapshot.Silence)));
            Assert.Equal(laterConstant, Cells(Render(layer, ActiveAudio, elapsed: .90)));
            layer.Source.ReactionStrength = NearZero;
            Assert.Equal(constant, Cells(Render(layer, ActiveAudio)));
        }
    }

    [Fact]
    public void GeometryAtQuarterStrengthMixesQuarterOfTheCalibratedResponse()
    {
        var wave = MakeLayer(EffectKind.Wave, audioDrivenIntensity: false);
        wave.Source.Kind = ControlSourceKind.OverallLevel;
        wave.Source.ReactionStrength = .25;
        var expected = MakeLayer(EffectKind.Wave, audioDrivenIntensity: false);
        expected.Wave!.Amplitude *= .75 + .25 * ControlSourceEvaluator.Evaluate(new() { Kind = ControlSourceKind.OverallLevel }, ActiveAudio, Frame(.15).Elapsed);

        Assert.Equal(Cells(Render(expected, ActiveAudio)), Cells(Render(wave, ActiveAudio)));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(-1, 7)]
    public void SpectrumColumnsKeepOnlyTheirBaseSliceAtZeroAndNearZero(int direction, int baseSlice)
    {
        var layer = MakeLayer(EffectKind.SpectrumColumns, audioDrivenIntensity: false);
        layer.Spatial.Direction = direction;
        foreach (var kind in AudioSources)
        {
            layer.Source.Kind = kind;
            layer.Source.ReactionStrength = 0;
            var scene = Render(layer, ActiveAudio);
            Assert.Equal(64, scene.CountLitVoxels());
            Assert.Equal(VoxelColor.White, scene[0, 0, baseSlice]);
            Assert.Equal(Cells(scene), Cells(Render(layer, AudioAnalysisSnapshot.Silence)));
            layer.Source.ReactionStrength = NearZero;
            Assert.Equal(Cells(scene), Cells(Render(layer, ActiveAudio)));
            layer.Source.ReactionStrength = 1;
            Assert.True(Render(layer, ActiveAudio).CountLitVoxels() > scene.CountLitVoxels());
        }
    }

    [Theory]
    [InlineData(1, 0, 1, 2)]
    [InlineData(-1, 7, 6, 5)]
    public void SpectrumLowBandLightsOnlyAFractionOfTheNextRow(int direction, int baseRow, int tip, int beyond)
    {
        var layer = MakeLayer(EffectKind.SpectrumColumns, false);
        layer.Spatial.Direction = direction;
        layer.Source.Kind = ControlSourceKind.OverallLevel;
        var audio = AudioAnalysisSnapshot.Silence with { RawLevel = .05, Spectrum = [1d / 7] };
        var scene = Render(layer, audio);
        Assert.Equal(VoxelColor.White, scene[0, 0, baseRow]);
        Assert.InRange((int)scene[0, 0, tip].R, 127, 128);
        Assert.False(scene[0, 0, beyond].IsLit);
    }

    [Fact]
    public void ZeroStrengthClearsAPulseAndStopsBeatParticlesFromLaunching()
    {
        foreach (var effect in new[] { EffectKind.Pulse, EffectKind.Particles })
        {
            var layer = MakeLayer(effect, audioDrivenIntensity: false);
            layer.Source.Kind = ControlSourceKind.BeatTrigger;
            var definition = new VisualizerDefinition { Layers = [layer] };
            var runtime = new CustomVisualizerRuntime(definition);
            var scene = new VoxelScene(8, 8, 8);
            runtime.Render(scene, ActiveAudio, Frame(.15));
            Assert.True(scene.CountLitVoxels() > 0);

            layer.Source.ReactionStrength = 0;
            Assert.True(runtime.TryUpdate(definition));
            runtime.Render(scene, ActiveAudio, Frame(.24));
            Assert.Equal(0, scene.CountLitVoxels());
            runtime.Render(scene, AudioAnalysisSnapshot.Silence, Frame(.295));
            Assert.Equal(0, scene.CountLitVoxels());
        }
    }

    [Theory]
    [InlineData(EffectKind.Pulse)]
    [InlineData(EffectKind.Particles)]
    public void EditingAnotherLayerPreservesTheActiveTail(EffectKind effect)
    {
        var active = MakeLayer(effect, false);
        active.Source.Kind = ControlSourceKind.BeatTrigger;
        var other = new LayerDefinition { Enabled = false };
        var definition = new VisualizerDefinition { Layers = [other, active] };
        var control = new CustomVisualizerRuntime(definition);
        var edited = new CustomVisualizerRuntime(definition);
        var expected = new VoxelScene(8, 8, 8);
        var actual = new VoxelScene(8, 8, 8);
        control.Render(expected, ActiveAudio, Frame(.15));
        edited.Render(actual, ActiveAudio, Frame(.15));
        other.Color.Brightness = .27;
        Assert.True(edited.TryUpdate(definition));
        control.Render(expected, AudioAnalysisSnapshot.Silence, Frame(.205));
        edited.Render(actual, AudioAnalysisSnapshot.Silence, Frame(.205));
        Assert.True(expected.CountLitVoxels() > 0);
        Assert.Equal(Cells(expected), Cells(actual));
    }

    [Fact]
    public void PulseHasNoAudioGeneratedShellAtZeroAndNearZero()
    {
        var layer = MakeLayer(EffectKind.Pulse, audioDrivenIntensity: false);
        foreach (var kind in AudioSources)
        {
            layer.Source.Kind = kind;
            layer.Source.ReactionStrength = 0;
            Assert.Equal(0, Render(layer, ActiveAudio).CountLitVoxels());
            layer.Source.ReactionStrength = NearZero;
            Assert.Equal(0, Render(layer, ActiveAudio).CountLitVoxels());
            layer.Source.ReactionStrength = 1;
            Assert.True(Render(layer, ActiveAudio).CountLitVoxels() > 0);
        }
    }

    [Theory]
    [InlineData(ControlSourceKind.Constant)]
    [InlineData(ControlSourceKind.Oscillator)]
    public void ReactionStrengthDoesNotAffectNonAudioSources(ControlSourceKind kind)
    {
        var layer = MakeLayer(EffectKind.FullVolume, audioDrivenIntensity: true);
        layer.Source.Kind = kind;
        var original = Render(layer, ActiveAudio);
        Assert.True(original.CountLitVoxels() > 0);
        layer.Source.ReactionStrength = 0;
        Assert.Equal(Cells(original), Cells(Render(layer, ActiveAudio)));
    }

    [Theory]
    [InlineData(EffectKind.Particles, 0)]
    [InlineData(EffectKind.Particles, 3)]
    [InlineData(EffectKind.Particles, 8)]
    [InlineData(EffectKind.Rain, 0)]
    [InlineData(EffectKind.Rain, 3)]
    [InlineData(EffectKind.Rain, 8)]
    public void ContinuousDensityFollowsOnlySelectedAudio(EffectKind effect, int bands)
    {
        var layer = MakeLayer(effect, false);
        layer.Spatial.Density = 1;
        layer.Source.Kind = bands == 0 ? ControlSourceKind.OverallLevel : ControlSourceKind.AudioBand;
        layer.Source.BandLayout = bands == 3 ? FrequencyBandLayout.ThreeBands : FrequencyBandLayout.EightBands;
        for (int index = 0; index < Math.Max(1, bands); index++)
        {
            if (bands == 3) layer.Source.ThreeBand = index;
            else layer.Source.Band = index;
            var spectrum = new double[Math.Max(1, bands)];
            spectrum[index] = .05;
            var audio = AudioAnalysisSnapshot.Silence with
            {
                RawLevel = bands == 0 ? .05 : 0, BuilderSpectrum = spectrum, BuilderThreeBandSpectrum = spectrum
            };
            int previous = -1;
            foreach (var strength in new[] { 0, .1, .5, 1, 3 })
            {
                layer.Source.ReactionStrength = strength;
                Assert.Equal(0, Render(layer, AudioAnalysisSnapshot.Silence).CountLitVoxels());
                var count = Render(layer, audio).CountLitVoxels();
                if (strength == 0) Assert.Equal(0, count);
                Assert.True(count > previous);
                previous = count;
            }
        }
    }

    [Theory]
    [InlineData(ControlSourceKind.OverallLevel)]
    [InlineData(ControlSourceKind.AudioBand)]
    [InlineData(ControlSourceKind.BeatTrigger)]
    public void RainAtMatchedTimesRetainsVisibleDropsAsInputRises(ControlSourceKind kind)
    {
        var rain = MakeLayer(EffectKind.Rain, false);
        rain.Spatial.Density = 1;
        rain.Timing.Lifetime = 1;
        rain.Source.Kind = kind;
        rain.Source.Band = 0;
        foreach (var time in new[] { .15, .9, 2.1 })
        {
            var previous = new VoxelColor[512];
            foreach (var level in new[] { 0, .000001, .02, .05, .15, .5, 1 })
            {
                var audio = AudioAnalysisSnapshot.Silence with
                {
                    RawLevel = level, BuilderSpectrum = [level], BeatEnvelope = level
                };
                var cells = Cells(Render(rain, audio, time));
                if (level <= .000001) Assert.All(cells, c => Assert.False(c.IsLit));
                for (var i = 0; i < cells.Length; i++)
                    Assert.True(cells[i].R >= previous[i].R);
                previous = cells;
            }
            Assert.Contains(previous, c => c.R >= 64);
        }
    }

    private static LayerDefinition MakeLayer(EffectKind effect, bool audioDrivenIntensity) => new()
    {
        Effect = effect,
        Source = new ControlSourceDefinition { Kind = ControlSourceKind.Constant, Band = 1 },
        Spatial = new SpatialDefinition { Axis = Axis.Z, Density = .3, Thickness = .2 },
        Timing = new TimingDefinition { Speed = .65 },
        Wave = new WaveParameters { Amplitude = .365 },
        Helix = new HelixParameters { Radius = .38 },
        Sphere = new SphereParameters { Radius = .29, Expansion = .13 },
        Color = new ColorMappingDefinition
        {
            Primary = new RgbColorDefinition(255, 255, 255),
            AudioDrivenIntensity = audioDrivenIntensity
        }
    };

    private static VisualizationFrame Frame(double elapsed) =>
        new(TimeSpan.FromSeconds(elapsed), TimeSpan.FromSeconds(.055), 1, DeviceCapabilities.Rgb);

    private static VoxelScene Render(LayerDefinition layer, AudioAnalysisSnapshot audio, double elapsed = .15)
    {
        var scene = new VoxelScene(8, 8, 8);
        new CustomVisualizerRuntime(new VisualizerDefinition { Layers = [layer] }).Render(scene, audio, Frame(elapsed));
        return scene;
    }

    private static VoxelColor[] Cells(VoxelScene scene) => Enumerable.Range(0, 512)
        .Select(index => scene[index % 8, index / 8 % 8, index / 64]).ToArray();
}
