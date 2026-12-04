using LedCube.Core.Audio;
using LedCube.Core.Devices;
using LedCube.Core.Scene;
using LedCube.Core.Visualization;
using LedCube.Core.Visualization.Builder;
using LedCube.Hardware.Encoding;

namespace LedCube.Tests;

public sealed class VisualizerBuilderParticleTests
{
    private static readonly Rgb8x8x8FrameEncoder Encoder = new();
    private static readonly TimeSpan Cadence = DeviceProfiles.Rgb8x8x8FrameSchedulerInterval;

    [Fact]
    public void ContinuousParticlesDoNotReplayTheSameFramesOneLifetimeLater()
    {
        var layer = CreateLayer();
        var runtime = Runtime(layer);
        var scene = new VoxelScene(8, 8, 8);
        var frames = new string[120];
        var repeats = 0;
        for (var index = 0; index < frames.Length; index++)
        {
            var elapsed = Cadence * index;
            Render(runtime, scene, elapsed);
            frames[index] = Encode(scene);
            Render(runtime, scene, elapsed + TimeSpan.FromSeconds(layer.Timing.Lifetime));
            if (Encode(scene) == frames[index]) repeats++;
        }

        Assert.True(repeats <= 6, $"{repeats} of {frames.Length} hardware frames repeated one lifetime later.");
        Assert.True(frames.Distinct().Count() >= 108, "The output should keep producing visibly different frames across several lifetimes.");
        for (var lag = 2; lag <= 36; lag++)
        {
            var matchingFrames = frames.Zip(frames.Skip(lag)).Count(pair => pair.First == pair.Second);
            Assert.True(matchingFrames <= 6, $"The hardware output repeated {matchingFrames} frames at a lag of {lag} frames.");
        }
    }

    [Fact]
    public void BeatBurstsRemainDifferentAfterReusingTheParticlePool()
    {
        var layer = CreateLayer();
        layer.Source.Kind = ControlSourceKind.BeatTrigger;
        layer.Spatial.Density = .5;
        layer.Particles!.Spread = 1;
        var runtime = Runtime(layer);
        var scene = new VoxelScene(8, 8, 8);
        var seen = new HashSet<string>();

        for (var index = 0; index < 9; index++)
        {
            var hitTime = TimeSpan.FromSeconds(2 * index);
            Render(runtime, scene, hitTime, Beat(index));
            Render(runtime, scene, hitTime + Cadence * 6);
            Assert.True(seen.Add(Encode(scene)), $"Burst {index + 1} replayed a previous hardware pattern.");
        }
    }

    [Fact]
    public void ContinuousParticlesInDifferentColumnsTravelAtDifferentSpeeds()
    {
        var layer = SolidParticles();
        layer.Spatial.Density = 2d / 128;
        layer.Particles!.Spread = 0;
        var runtime = Runtime(layer);
        var scene = new VoxelScene(8, 8, 8);
        Render(runtime, scene, Cadence * 4);
        var before = Columns(scene);
        Render(runtime, scene, Cadence * 14);
        var after = Columns(scene);

        Assert.Equal(2, before.Count);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        var distances = before.Select(entry => after[entry.Key] - entry.Value).ToArray();
        Assert.All(distances, distance => Assert.InRange(distance, 1, 4));
        Assert.True(Math.Abs(distances[0] - distances[1]) > .25, "The two paths should advance independently.");
    }

    [Fact]
    public void ContinuousBirthsReplaceIndividualParticlesEvenWithZeroSpeed()
    {
        var layer = SolidParticles();
        layer.Spatial.Density = 4d / 128;
        layer.Timing.Speed = 0;
        var runtime = Runtime(layer);
        var scene = new VoxelScene(8, 8, 8);
        Render(runtime, scene, TimeSpan.Zero);
        var previous = LitCells(scene).Select(cell => (cell.X, cell.Y, cell.Z)).ToHashSet();
        var replacements = 0;
        for (var index = 1; index <= 90; index++)
        {
            Render(runtime, scene, Cadence * index);
            var current = LitCells(scene).Select(cell => (cell.X, cell.Y, cell.Z)).ToHashSet();
            Assert.InRange(current.Count, 3, 4);
            if (!previous.SetEquals(current))
            {
                Assert.True(current.Overlaps(previous), "A birth should leave other particles intact.");
                replacements++;
            }
            previous = current;
        }

        Assert.True(replacements >= 12, $"Only {replacements} individual replacements occurred over five seconds.");
    }

    [Fact]
    public void DensityChangesVisiblePopulationAtCubeQuantization()
    {
        var sparse = CreateLayer();
        var dense = CreateLayer();
        sparse.Spatial.Density = .05;
        dense.Spatial.Density = .5;
        var sparseRuntime = Runtime(sparse);
        var denseRuntime = Runtime(dense);
        var scene = new VoxelScene(8, 8, 8);
        for (var index = 0; index < 20; index++)
        {
            Render(sparseRuntime, scene, Cadence * index);
            var sparseCount = EncodedLitCount(scene);
            Render(denseRuntime, scene, Cadence * index);
            Assert.True(sparseCount > 0 && EncodedLitCount(scene) > 3 * sparseCount);
        }
    }

    [Fact]
    public void SpeedChangesTravelDistanceFromTheSameBirth()
    {
        var layer = BurstLayer();
        layer.Spatial.Density = 1d / 128;
        layer.Particles!.Spread = 0;
        layer.Timing.Speed = 0;
        var stationary = Assert.Single(Columns(RenderBeat(layer, Cadence * 5))).Value;
        layer.Timing.Speed = .2;
        var slow = Assert.Single(Columns(RenderBeat(layer, Cadence * 5))).Value;
        layer.Timing.Speed = .9;
        var fast = Assert.Single(Columns(RenderBeat(layer, Cadence * 5))).Value;

        Assert.InRange(slow, 3.5, 4.1);
        Assert.True(fast > slow + 1);
        Assert.Equal(4, stationary);
    }

    [Fact]
    public void SpreadWidensTheDistributionOfTheSameBurst()
    {
        var layer = BurstLayer();
        layer.Particles!.Spread = 0;
        var narrow = LitCells(RenderBeat(layer, Cadence * 6)).ToArray();
        Assert.NotEmpty(narrow);
        Assert.All(narrow, cell => Assert.Equal((4, 4), (cell.X, cell.Y)));

        layer.Particles.Spread = 1;
        var wide = LitCells(RenderBeat(layer, Cadence * 6)).ToArray();
        Assert.Contains(wide, cell => cell.X < 4);
        Assert.Contains(wide, cell => cell.X > 4);
        Assert.Contains(wide, cell => cell.Z < 3);
        Assert.Contains(wide, cell => cell.Z > 4);
    }

    [Fact]
    public void TrailFollowsTheParticleAndGetsDimmerBehindItsHead()
    {
        var layer = BurstLayer();
        layer.Spatial.Density = 1d / 128;
        layer.Particles!.Spread = 0;
        layer.Timing.Speed = 1;
        var time = Cadence * 6;
        var head = RenderBeat(layer, time);
        var headPosition = LitCells(head).MaxBy(cell => cell.Color.R);

        layer.Particles.TrailSeconds = .45;
        var trail = RenderBeat(layer, time);
        Assert.True(EncodedLitCount(trail) > EncodedLitCount(head));
        Assert.All(LitCells(trail), cell => Assert.Equal((headPosition.X, headPosition.Y), (cell.X, cell.Y)));
        Assert.Equal((byte)255, trail[4, 4, headPosition.Z].R);
        Assert.InRange(trail[4, 4, 3].R, 1, 254);
        Assert.True(trail[4, 4, 3].R < trail[4, 4, 4].R);
    }

    [Fact]
    public void SubVoxelMotionChangesBrightnessBeforeTheHeadChangesVoxels()
    {
        var layer = BurstLayer();
        layer.Spatial.Density = 1d / 128;
        layer.Particles!.Spread = 0;
        var earlier = RenderBeat(layer, Cadence);
        var later = RenderBeat(layer, Cadence * 2);

        Assert.Equal((byte)255, earlier[4, 4, 4].R);
        Assert.Equal((byte)255, later[4, 4, 4].R);
        Assert.True(earlier[4, 4, 3].R > later[4, 4, 3].R);
        Assert.NotEqual(Encode(earlier), Encode(later));
    }

    [Fact]
    public void SeededContinuousOutputIsIdenticalWhenRenderingOrSeekingToTheSameTime()
    {
        var layer = CreateLayer();
        var sequential = Runtime(layer);
        var seek = Runtime(layer);
        var expected = new VoxelScene(8, 8, 8);
        var actual = new VoxelScene(8, 8, 8);
        var sampleTime = Cadence * 79;
        for (var index = 0; index <= 79; index++) Render(sequential, expected, Cadence * index);

        seek.Render(actual, AudioAnalysisSnapshot.Silence,
            new VisualizationFrame(sampleTime, TimeSpan.Zero, 0, DeviceCapabilities.Rgb));
        Assert.Equal(LitCells(expected), LitCells(actual));

        Render(seek, actual, TimeSpan.FromDays(30));
        Render(seek, actual, sampleTime);
        Assert.Equal(LitCells(expected), LitCells(actual));
    }

    [Fact]
    public void SeededBurstsReproduceTheSameOutputForTheSameBeatSequence()
    {
        var layer = BurstLayer();
        var first = Runtime(layer);
        var second = Runtime(layer);
        var expected = new VoxelScene(8, 8, 8);
        var actual = new VoxelScene(8, 8, 8);

        for (var index = 0; index < 10; index++)
        {
            var time = Cadence * (index * 7);
            var hit = Beat(index);
            Render(first, expected, time, hit);
            Render(second, actual, time, hit);
            Render(first, expected, time + Cadence);
            Render(first, expected, time + Cadence * 4);
            Render(second, actual, time + Cadence * 4);
            Assert.Equal(LitCells(expected), LitCells(actual));
        }
    }

    private static LayerDefinition CreateLayer() => new()
    {
        Effect = EffectKind.Particles,
        Source = new ControlSourceDefinition { Kind = ControlSourceKind.Constant },
        Spatial = new SpatialDefinition { Density = .2 },
        Timing = new TimingDefinition { Speed = .6, Decay = .5, Lifetime = 1 },
        Color = new ColorMappingDefinition { Kind = ColorMappingKind.Gradient },
        Particles = new ParticleParameters()
    };

    private static LayerDefinition SolidParticles()
    {
        var layer = CreateLayer();
        layer.Timing.Decay = 0;
        layer.Particles!.TrailSeconds = 0;
        layer.Color.Kind = ColorMappingKind.Fixed;
        layer.Color.Primary = new RgbColorDefinition(255, 255, 255);
        return layer;
    }

    private static LayerDefinition BurstLayer()
    {
        var layer = SolidParticles();
        layer.Source.Kind = ControlSourceKind.BeatTrigger;
        layer.Spatial.Density = .5;
        layer.Particles!.Spread = 1;
        return layer;
    }

    private static VoxelScene RenderBeat(LayerDefinition layer, TimeSpan time)
    {
        var runtime = Runtime(layer);
        var scene = new VoxelScene(8, 8, 8);
        Render(runtime, scene, TimeSpan.Zero, Beat(0));
        Render(runtime, scene, time);
        return scene;
    }

    private static CustomVisualizerRuntime Runtime(LayerDefinition layer) => new(new VisualizerDefinition { Layers = [layer] });

    private static void Render(CustomVisualizerRuntime runtime, VoxelScene scene, TimeSpan elapsed,
        AudioAnalysisSnapshot? audio = null) => runtime.Render(scene, audio ?? AudioAnalysisSnapshot.Silence,
        new VisualizationFrame(elapsed, Cadence, elapsed.Ticks / Cadence.Ticks, DeviceCapabilities.Rgb));

    private static AudioAnalysisSnapshot Beat(int index) => AudioAnalysisSnapshot.Silence with
    {
        IsBeat = true, BeatEnvelope = 1, Timestamp = DateTimeOffset.UnixEpoch.AddSeconds(index)
    };

    private static string Encode(VoxelScene scene) => string.Concat(Encoder.Encode(scene, DeviceProfiles.All[0]).Packets
        .Select(packet => Convert.ToHexString(packet.Span)));

    // The hardware lights a voxel when any channel reaches its first brightness level.
    private static int EncodedLitCount(VoxelScene scene) => LitCells(scene)
        .Count(cell => Math.Max(cell.Color.R, Math.Max(cell.Color.G, cell.Color.B)) >= 64);

    private static Dictionary<(int X, int Y), double> Columns(VoxelScene scene) => LitCells(scene)
        .GroupBy(cell => (cell.X, cell.Y))
        .ToDictionary(column => column.Key, column => column.Sum(cell => cell.Z * cell.Color.R) /
            (double)column.Sum(cell => cell.Color.R));

    private static IEnumerable<(int X, int Y, int Z, VoxelColor Color)> LitCells(VoxelScene scene)
    {
        for (var z = 0; z < scene.Height; z++)
        for (var y = 0; y < scene.Depth; y++)
        for (var x = 0; x < scene.Width; x++)
        {
            var color = scene[x, y, z];
            if (color.IsLit) yield return (x, y, z, color);
        }
    }
}
