using LedCube.Core.Audio;
using LedCube.Core.Devices;
using LedCube.Core.Scene;
using LedCube.Core.Visualization;
using LedCube.Core.Visualization.Builder;

namespace LedCube.Tests;

public sealed class VisualizerBuilderNewEffectsTests
{
    [Fact]
    public void WaveDrawsASineSheetAndUsesWavelengthAndPhase()
    {
        var layer = Layer(EffectKind.Wave);
        layer.Wave = new WaveParameters { Amplitude = .375, Wavelength = 1 };
        var scene = Render(layer);

        Assert.Equal(81, scene.CountLitVoxels());
        Assert.Equal(VoxelColor.White, scene[4, 0, 0]);
        Assert.Equal(VoxelColor.White, scene[7, 8, 2]);
        Assert.Equal(VoxelColor.White, scene[1, 4, 6]);

        layer.Wave.Wavelength = .5;
        Assert.True(Render(layer)[4, 8, 2].IsLit);
        layer.Timing.Phase = .25;
        Assert.True(Render(layer)[7, 0, 0].IsLit);
    }

    [Fact]
    public void WaveTravelsAlongTheSelectedAxisAndReversesDirection()
    {
        var layer = Layer(EffectKind.Wave);
        layer.Wave = new WaveParameters { Amplitude = .375 };
        Assert.True(Render(layer, .25)[1, 0, 0].IsLit);

        layer.Spatial.Direction = -1;
        Assert.True(Render(layer, .25)[7, 0, 0].IsLit);
        layer.Spatial.Axis = Axis.Y;
        Assert.True(Render(layer, .25)[8, 0, 7].IsLit);

        layer.Timing.Speed = 0;
        Assert.Equal(Cells(Render(layer)), Cells(Render(layer, 5)));
        layer.Wave.Amplitude = 0;
        Assert.All(LitCells(Render(layer)), cell => Assert.Equal(4, cell.Z));
    }

    [Fact]
    public void HelixCoilsAroundTheSelectedAxisAndRotatesInEitherDirection()
    {
        var layer = Layer(EffectKind.Helix);
        layer.Helix = new HelixParameters { Radius = .375, Turns = 1 };
        var scene = Render(layer);

        Assert.True(scene[7, 4, 0].IsLit);
        Assert.True(scene[4, 7, 2].IsLit);
        Assert.True(scene[7, 4, 8].IsLit);
        Assert.False(scene[4, 4, 4].IsLit);

        Assert.True(Render(layer, .25)[4, 7, 0].IsLit);
        layer.Spatial.Direction = -1;
        Assert.True(Render(layer, .25)[4, 1, 0].IsLit);
        layer.Spatial.Axis = Axis.X;
        Assert.True(Render(layer, .25)[0, 4, 1].IsLit);

        layer.Helix.Turns = 0;
        layer.Timing.Speed = 0;
        var line = LitCells(Render(layer, .25)).ToArray();
        Assert.Equal(9, line.Length);
        Assert.All(line, cell => Assert.Equal((7, 4), (cell.Y, cell.Z)));
        layer.Helix.Radius = 0;
        Assert.All(LitCells(Render(layer)), cell => Assert.Equal((4, 4), (cell.Y, cell.Z)));
    }

    [Fact]
    public void SphereMakesACenteredShellAndThicknessChangesItsCoverage()
    {
        var layer = Layer(EffectKind.Sphere);
        layer.Sphere = new SphereParameters { Radius = .375, Expansion = 0 };
        layer.Spatial.Thickness = 0;
        var thin = Render(layer);

        Assert.True(thin[1, 4, 4].IsLit);
        Assert.True(thin[7, 4, 4].IsLit);
        Assert.False(thin[4, 4, 4].IsLit);
        Assert.False(thin[8, 4, 4].IsLit);
        Assert.False(thin[0, 0, 0].IsLit);

        layer.Spatial.Thickness = .5;
        var thick = Render(layer);
        Assert.True(thick[8, 4, 4].IsLit);
        Assert.True(thick.CountLitVoxels() > thin.CountLitVoxels());
    }

    [Fact]
    public void SphereExpandsOrContractsAndItsSmallestShellSurvivesAnEvenGrid()
    {
        var layer = Layer(EffectKind.Sphere);
        layer.Sphere = new SphereParameters { Radius = .25, Expansion = .25 };
        layer.Spatial.Thickness = 0;

        Assert.False(Render(layer)[8, 4, 4].IsLit);
        Assert.True(Render(layer, .25)[8, 4, 4].IsLit);
        layer.Spatial.Direction = -1;
        var contracted = Assert.Single(LitCells(Render(layer, .25)));
        Assert.Equal((4, 4, 4), (contracted.X, contracted.Y, contracted.Z));

        var even = Render(layer, new VoxelScene(8, 8, 8), .25);
        Assert.Equal(8, even.CountLitVoxels());
        Assert.All(LitCells(even), cell =>
        {
            Assert.InRange(cell.X, 3, 4);
            Assert.InRange(cell.Y, 3, 4);
            Assert.InRange(cell.Z, 3, 4);
        });
    }

    [Fact]
    public void SphereKeepsEqualRadiiAndCenterOnATallCube()
    {
        var layer = Layer(EffectKind.Sphere);
        layer.Sphere = new SphereParameters { Radius = .45 };
        layer.Spatial.Thickness = 0;
        var cells = LitCells(Render(layer, new VoxelScene(8, 8, 32))).ToArray();

        Assert.Equal((0, 7), (cells.Min(cell => cell.X), cells.Max(cell => cell.X)));
        Assert.Equal((0, 7), (cells.Min(cell => cell.Y), cells.Max(cell => cell.Y)));
        Assert.Equal((12, 19), (cells.Min(cell => cell.Z), cells.Max(cell => cell.Z)));
    }

    [Fact]
    public void ScannerBouncesWithoutWrappingAndSupportsAxisDirectionAndWidth()
    {
        var layer = Layer(EffectKind.Scanner);
        layer.Scanner = new ScannerParameters { TrailSeconds = 0 };
        layer.Spatial.Thickness = 0;

        Assert.Equal([2], LitSliceIndices(Render(layer, .25)));
        Assert.Equal([8], LitSliceIndices(Render(layer, 1)));
        Assert.Equal([6], LitSliceIndices(Render(layer, 1.25)));
        Assert.Equal([0], LitSliceIndices(Render(layer, 2)));
        layer.Spatial.Direction = -1;
        Assert.Equal([6], LitSliceIndices(Render(layer, .25)));
        layer.Spatial.Axis = Axis.Y;
        var horizontal = Render(layer, .25);
        Assert.Equal(81, horizontal.CountLitVoxels());
        Assert.All(LitCells(horizontal), cell => Assert.Equal(6, cell.Y));

        layer.Spatial.Axis = Axis.Z;
        layer.Spatial.Thickness = .5;
        Assert.Equal([2, 3, 4, 5, 6], LitSliceIndices(Render(layer, .5)));
    }

    [Fact]
    public void ScannerTrailFollowsTheBounceAndFadesByTimeSinceCrossing()
    {
        var layer = Layer(EffectKind.Scanner);
        layer.Scanner = new ScannerParameters { TrailSeconds = .5 };
        layer.Spatial.Thickness = 0;
        var scene = Render(layer, 1.25);

        Assert.Equal((byte)255, scene[0, 0, 6].R);
        Assert.Equal((byte)223, scene[0, 0, 7].R);
        Assert.Equal((byte)159, scene[0, 0, 8].R);
        Assert.False(scene[0, 0, 5].IsLit);

        layer.Scanner.TrailSeconds = 5;
        Assert.Equal([0], LitSliceIndices(Render(layer)));
        layer.Timing.Speed = 0;
        layer.Timing.Phase = .25;
        Assert.Equal([4], LitSliceIndices(Render(layer, 5)));
    }

    [Fact]
    public void ZeroWidthScannerStaysVisibleBetweenSlices()
    {
        var layer = Layer(EffectKind.Scanner);
        layer.Spatial.Thickness = 0;
        layer.Scanner = new ScannerParameters { TrailSeconds = 0 };
        var scene = Render(layer, new VoxelScene(1, 1, 7), .75);

        Assert.Equal([4], LitSliceIndices(scene));
    }

    [Fact]
    public void ContinuousParticlesMoveWithVelocityAndRepeatAfterTheirLifetime()
    {
        var layer = Layer(EffectKind.Particles);
        layer.Particles = new ParticleParameters { Spread = 0, TrailSeconds = 0 };
        layer.Spatial.Density = 1d / 128;
        layer.Timing.Speed = .5;
        layer.Timing.Decay = 0;
        var first = Assert.Single(LitCells(Render(layer, .1)));
        var moved = Assert.Single(LitCells(Render(layer, .35)));

        Assert.Equal((first.X, first.Y), (moved.X, moved.Y));
        Assert.NotEqual(first.Z, moved.Z);
        Assert.Equal(moved, Assert.Single(LitCells(Render(layer, 1.35))));

        layer.Spatial.Direction = -1;
        var reverse = Assert.Single(LitCells(Render(layer, .35)));
        Assert.Equal((moved.X, moved.Y, 8 - moved.Z), (reverse.X, reverse.Y, reverse.Z));
        layer.Spatial.Axis = Axis.X;
        var alongX = Assert.Single(LitCells(Render(layer, .35)));
        Assert.Equal((reverse.Z, reverse.X, reverse.Y), (alongX.X, alongX.Y, alongX.Z));

        layer.Spatial.Density = 0;
        Assert.Empty(LitCells(Render(layer, .35)));
    }

    [Fact]
    public void BeatParticlesSpreadFromTheCenterOncePerSnapshotAndExpire()
    {
        var layer = BeatParticles(spread: 1);
        layer.Timing.Lifetime = .6;
        var runtime = Runtime(layer);
        var scene = new VoxelScene(9, 9, 9);
        var hit = Beat(1);

        runtime.Render(scene, hit, Frame(0));
        Assert.True(scene[4, 4, 4].IsLit);
        Assert.Equal(1, scene.CountLitVoxels());

        runtime.Render(scene, hit, Frame(.35));
        var spread = LitCells(scene).ToArray();
        Assert.Contains(spread, cell => cell.X < 4);
        Assert.Contains(spread, cell => cell.X > 4);
        Assert.Contains(spread, cell => cell.Z < 4);
        Assert.Contains(spread, cell => cell.Z > 4);
        runtime.Render(scene, hit, Frame(.35));
        Assert.Equal(spread, LitCells(scene));

        runtime.Render(scene, hit, Frame(.75));
        Assert.Equal(0, scene.CountLitVoxels());
        runtime.Render(scene, Beat(2), Frame(.8));
        Assert.Equal(1, scene.CountLitVoxels());
        runtime.Render(scene, AudioAnalysisSnapshot.Silence, Frame(.1));
        Assert.Equal(0, scene.CountLitVoxels());
    }

    [Fact]
    public void ParticleBurstCanCatchAMissedBeatFromTheRisingEnvelope()
    {
        var runtime = Runtime(BeatParticles(spread: 0));
        var scene = new VoxelScene(9, 9, 9);
        var audio = AudioAnalysisSnapshot.Silence;
        runtime.Render(scene, audio with { BeatEnvelope = .05 }, Frame(0));
        Assert.Equal(0, scene.CountLitVoxels());

        runtime.Render(scene, audio with { BeatEnvelope = .45 }, Frame(.05));
        Assert.True(scene[4, 4, 4].IsLit);
        runtime.Render(scene, audio with { BeatEnvelope = .3 }, Frame(.3));
        Assert.False(scene[4, 4, 4].IsLit);
        Assert.True(scene[4, 4, 6].IsLit);
    }

    [Fact]
    public void ParticleTrailsFadeWithLagAndDecayFadesTheHeadWithAge()
    {
        var layer = BeatParticles(spread: 0);
        layer.Timing.Speed = .5;
        var heads = RenderBurst(layer, .5);
        Assert.Equal(1, heads.CountLitVoxels());
        Assert.Equal((byte)255, heads[4, 4, 6].R);

        layer.Particles!.TrailSeconds = .5;
        var trails = RenderBurst(layer, .5);
        Assert.Equal((byte)255, trails[4, 4, 6].R);
        Assert.InRange(trails[4, 4, 5].R, 1, 254);
        Assert.True(trails[4, 4, 4].R < trails[4, 4, 5].R);

        layer.Timing.Decay = 1;
        Assert.Equal((byte)128, RenderBurst(layer, .5)[4, 4, 6].R);
        layer.Timing.Speed = 0;
        var stationary = Assert.Single(LitCells(RenderBurst(layer, .5)));
        Assert.Equal((4, 4, 4), (stationary.X, stationary.Y, stationary.Z));
    }

    [Theory]
    [InlineData(ControlSourceKind.OverallLevel)]
    [InlineData(ControlSourceKind.BeatTrigger)]
    public void ParticleReactionStrengthChangesPopulationWithoutChangingBrightness(ControlSourceKind source)
    {
        var layer = BeatParticles(spread: 1);
        layer.Source.Kind = source;
        layer.Source.ReactionStrength = .5;
        var weak = RenderParticleInput(layer);
        layer.Source.ReactionStrength = 2;
        var strong = RenderParticleInput(layer);

        Assert.Equal(0, Render(layer, .35).CountLitVoxels());
        Assert.True(weak.CountLitVoxels() > 0);
        Assert.True(strong.CountLitVoxels() > weak.CountLitVoxels());
        Assert.Equal((byte)255, weak.GetStatistics().MaxRed);
        Assert.Equal((byte)255, strong.GetStatistics().MaxRed);
    }

    [Fact]
    public void ShapeReactionCanChangeDisplacementOrRadiusInsteadOfBrightness()
    {
        var fullLevel = AudioAnalysisSnapshot.Silence with { RawLevel = 1 };
        var wave = GeometryReactionLayer(EffectKind.Wave);
        wave.Wave = new WaveParameters { Amplitude = .375 };
        Assert.True(Render(wave)[4, 8, 2].IsLit);
        Assert.Equal(VoxelColor.White, Render(wave, audio: fullLevel)[7, 8, 2]);

        var helix = GeometryReactionLayer(EffectKind.Helix);
        helix.Helix = new HelixParameters { Radius = .375, Turns = 0 };
        Assert.True(Render(helix)[4, 4, 0].IsLit);
        Assert.Equal(VoxelColor.White, Render(helix, audio: fullLevel)[7, 4, 0]);

        var sphere = GeometryReactionLayer(EffectKind.Sphere);
        sphere.Sphere = new SphereParameters { Radius = .375 };
        sphere.Spatial.Thickness = 0;
        Assert.Single(LitCells(Render(sphere)));
        Assert.Equal(VoxelColor.White, Render(sphere, audio: fullLevel)[7, 4, 4]);
    }

    [Theory]
    [InlineData(EffectKind.Wave)]
    [InlineData(EffectKind.Helix)]
    [InlineData(EffectKind.Sphere)]
    [InlineData(EffectKind.Scanner)]
    public void BrightnessReactionReusesTheSelectedAnalyzerBandAndAppliesStrengthOnce(EffectKind effect)
    {
        var layer = Layer(effect);
        layer.Source.Kind = ControlSourceKind.AudioBand;
        layer.Source.Band = 7;
        var audio = AudioAnalysisSnapshot.Silence with { Spectrum = [.9, 0, 0, 0, 0, 0, 0, .1] };
        Assert.Equal(0, Render(layer, .37).CountLitVoxels());

        layer.Source.ReactionStrength = .5;
        var weak = Render(layer, .37, audio);
        layer.Source.ReactionStrength = 2;
        var strong = Render(layer, .37, audio);

        Assert.Equal(LitCells(weak).Select(Coordinates), LitCells(strong).Select(Coordinates));
        Assert.Equal((byte)Math.Round(255 * Math.Pow(.1, .65) * .5), weak.GetStatistics().MaxRed);
        Assert.Equal((byte)Math.Round(255 * Math.Pow(.1, .65) * 2), strong.GetStatistics().MaxRed);
    }

    [Theory]
    [InlineData(EffectKind.Wave)]
    [InlineData(EffectKind.Helix)]
    [InlineData(EffectKind.Particles)]
    [InlineData(EffectKind.Sphere)]
    [InlineData(EffectKind.Scanner)]
    public void DefaultGeometryRendersRepeatablyAtDifferentDimensionsAndRespectsSensitivityMute(EffectKind effect)
    {
        var runtime = Runtime(Layer(effect));
        var frame = Frame(.37);
        var audio = AudioAnalysisSnapshot.Silence;
        foreach (var (width, depth, height) in new[] { (8, 8, 8), (8, 8, 32), (16, 16, 16), (1, 1, 1), (1, 5, 8) })
        {
            var scene = new VoxelScene(width, depth, height);
            VisualizerRenderer.Render(runtime, scene, audio, frame);
            var expected = LitCells(scene).ToArray();
            Assert.NotEmpty(expected);

            VisualizerRenderer.Render(runtime, scene, audio, frame, sensitivityPercent: 0);
            Assert.Empty(LitCells(scene));
            VisualizerRenderer.Render(runtime, scene, audio, frame with { Delta = TimeSpan.Zero });
            Assert.Equal(expected, LitCells(scene));
        }
    }

    [Fact]
    public void HelixAndSphereUseTheSharedColorModesAndSphereAxisOrientsItsGradient()
    {
        var helix = Layer(EffectKind.Helix);
        helix.Helix = new HelixParameters { Radius = 0 };
        helix.Color.Kind = ColorMappingKind.Rainbow;
        helix.Color.CycleSpeed = .25;
        var start = Render(helix);
        Assert.NotEqual(start[4, 4, 0], start[4, 4, 4]);
        Assert.NotEqual(start[4, 4, 0], Render(helix, 1)[4, 4, 0]);

        var sphere = Layer(EffectKind.Sphere);
        sphere.Sphere = new SphereParameters { Radius = .5 };
        sphere.Color.Kind = ColorMappingKind.Gradient;
        sphere.Color.Primary = new RgbColorDefinition(255, 0, 0);
        sphere.Color.Secondary = new RgbColorDefinition(0, 0, 255);
        var vertical = Render(sphere);
        Assert.Equal(VoxelColor.Red, vertical[4, 4, 0]);
        Assert.Equal(VoxelColor.Blue, vertical[4, 4, 8]);
        sphere.Spatial.Axis = Axis.X;
        Assert.Equal(VoxelColor.Red, Render(sphere)[0, 4, 4]);
    }

    [Theory]
    [InlineData(BlendMode.Max, 100, 40)]
    [InlineData(BlendMode.Additive, 160, 40)]
    [InlineData(BlendMode.Overwrite, 60, 40)]
    public void ScannerUsesExistingCompositionAndPreservesUnlitVoxels(BlendMode blend, byte red, byte blue)
    {
        var background = Layer(EffectKind.FullVolume);
        background.Color.Primary = new RgbColorDefinition(100, 0, 0);
        var sweep = Layer(EffectKind.Scanner);
        sweep.Blend = blend;
        sweep.Color.Primary = new RgbColorDefinition(60, 0, 40);
        var scene = new VoxelScene(1, 1, 9);
        Runtime(background, sweep).Render(scene, AudioAnalysisSnapshot.Silence, Frame(0));

        Assert.Equal((red, blue), (scene[0, 0, 0].R, scene[0, 0, 0].B));
        Assert.Equal(VoxelColor.FromRgb(100, 0, 0), scene[0, 0, 8]);
        sweep.Enabled = false;
        Runtime(background, sweep).Render(scene, AudioAnalysisSnapshot.Silence, Frame(0));
        Assert.All(Cells(scene), cell => Assert.Equal(VoxelColor.FromRgb(100, 0, 0), cell.Color));
    }

    private static LayerDefinition Layer(EffectKind effect) => new()
    {
        Effect = effect,
        Source = new ControlSourceDefinition { Kind = ControlSourceKind.Constant },
        Color = new ColorMappingDefinition { Primary = new RgbColorDefinition(255, 255, 255) }
    };

    private static LayerDefinition GeometryReactionLayer(EffectKind effect)
    {
        var layer = Layer(effect);
        layer.Source.Kind = ControlSourceKind.OverallLevel;
        layer.Color.AudioDrivenIntensity = false;
        layer.Timing.Speed = 0;
        return layer;
    }

    private static LayerDefinition BeatParticles(double spread)
    {
        var layer = Layer(EffectKind.Particles);
        layer.Source.Kind = ControlSourceKind.BeatTrigger;
        layer.Spatial.Density = .5;
        layer.Particles = new ParticleParameters { Spread = spread, TrailSeconds = 0 };
        layer.Timing.Decay = 0;
        return layer;
    }

    private static VoxelScene RenderParticleInput(LayerDefinition layer) => layer.Source.Kind == ControlSourceKind.BeatTrigger
        ? RenderBurst(layer, .35)
        : Render(layer, .35, AudioAnalysisSnapshot.Silence with { RawLevel = .1 });

    private static VoxelScene RenderBurst(LayerDefinition layer, double elapsed)
    {
        var runtime = Runtime(layer);
        var scene = new VoxelScene(9, 9, 9);
        runtime.Render(scene, Beat(1), Frame(0));
        runtime.Render(scene, AudioAnalysisSnapshot.Silence, Frame(elapsed));
        return scene;
    }

    private static AudioAnalysisSnapshot Beat(int index) => AudioAnalysisSnapshot.Silence with
    {
        IsBeat = true, BeatEnvelope = 1, Timestamp = DateTimeOffset.UnixEpoch.AddSeconds(index)
    };

    private static VoxelScene Render(LayerDefinition layer, double seconds = 0, AudioAnalysisSnapshot? audio = null) =>
        Render(layer, new VoxelScene(9, 9, 9), seconds, audio);

    private static VoxelScene Render(LayerDefinition layer, VoxelScene scene, double seconds = 0,
        AudioAnalysisSnapshot? audio = null)
    {
        Runtime(layer).Render(scene, audio ?? AudioAnalysisSnapshot.Silence, Frame(seconds));
        return scene;
    }

    private static CustomVisualizerRuntime Runtime(params LayerDefinition[] layers) =>
        new(new VisualizerDefinition { Layers = [.. layers] });

    private static VisualizationFrame Frame(double seconds) =>
        new(TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(.05), 0, DeviceCapabilities.Rgb);

    private static int[] LitSliceIndices(VoxelScene scene) =>
        Enumerable.Range(0, scene.Height).Where(z => scene[0, 0, z].IsLit).ToArray();

    private static (int X, int Y, int Z) Coordinates((int X, int Y, int Z, VoxelColor Color) cell) =>
        (cell.X, cell.Y, cell.Z);

    private static IEnumerable<(int X, int Y, int Z, VoxelColor Color)> LitCells(VoxelScene scene) =>
        Cells(scene).Where(cell => cell.Color.IsLit);

    private static IEnumerable<(int X, int Y, int Z, VoxelColor Color)> Cells(VoxelScene scene)
    {
        for (var z = 0; z < scene.Height; z++)
        for (var y = 0; y < scene.Depth; y++)
        for (var x = 0; x < scene.Width; x++)
            yield return (x, y, z, scene[x, y, z]);
    }
}
