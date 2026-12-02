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
    [InlineData(EffectKind.Rain)]
    [InlineData(EffectKind.Particles)]
    public void ZeroAndNearZeroKeepIndependentMovementWithoutAudioModulation(EffectKind effect)
    {
        var layer = MakeLayer(effect, audioDrivenIntensity: false);
        var constant = Cells(Render(layer, ActiveAudio));
        var laterConstant = Cells(Render(layer, ActiveAudio, elapsed: .90));
        Assert.NotEqual(constant, laterConstant);

        foreach (var kind in AudioSources)
        {
            if (effect == EffectKind.Particles && kind == ControlSourceKind.BeatTrigger) continue;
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
    public void GeometryAtTheFormerMinimumStillUsesTheCalibratedResponse()
    {
        var wave = MakeLayer(EffectKind.Wave, audioDrivenIntensity: false);
        wave.Source.Kind = ControlSourceKind.OverallLevel;
        wave.Source.ReactionStrength = .25;
        var expected = MakeLayer(EffectKind.Wave, audioDrivenIntensity: false);
        expected.Wave!.Amplitude *= ControlSourceEvaluator.Evaluate(wave.Source, ActiveAudio, Frame(.15).Elapsed);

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
