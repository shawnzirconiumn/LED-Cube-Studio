using LedCube.Core.Audio;
using LedCube.Core.Devices;
using LedCube.Core.Scene;
using LedCube.Core.Visualization;
using LedCube.Core.Visualization.Builder;
using Xunit.Abstractions;

namespace LedCube.Tests;

public sealed class BuilderPulseResponseTests(ITestOutputHelper output)
{
    // Mean shell radius in LED spacings, weighted by the encoder's two lit planes.
    private static double Radius(VoxelScene scene)
    {
        double sum = 0;
        int weight = 0;
        for (int z = 0; z < 8; z++)
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            var red = scene[x,y,z].R;
            var planes = red >= 192 ? 2 : red >= 64 ? 1 : 0;
            var distance = Math.Sqrt(Math.Pow(x-3.5, 2) + Math.Pow(y-3.5, 2) + Math.Pow(z-3.5, 2));
            sum += distance * planes;
            weight += planes;
        }
        return weight == 0 ? 0 : sum / weight;
    }

    [Fact]
    public void BeatHitsRetainDynamicContrastAndDecayToBlack()
    {
        var layer = new LayerDefinition { Effect = EffectKind.Pulse };
        layer.Source.Kind = ControlSourceKind.BeatTrigger;
        layer.Spatial.Thickness = .2;
        layer.Timing.Decay = .35;
        layer.Color.Primary = new(255,255,255);
        double previous = 0;
        foreach (var level in new[] { .02, .08, .24 })
        {
            var runtime = new CustomVisualizerRuntime(new() { Layers = [layer] });
            var scene = new VoxelScene(8,8,8);
            var frame = new VisualizationFrame(TimeSpan.Zero, TimeSpan.FromMilliseconds(55), 0, DeviceCapabilities.Rgb);
            runtime.Render(scene, AudioAnalysisSnapshot.Silence with { RawLevel = level, IsBeat = true }, frame);
            var peak = Radius(scene);
            Assert.True(peak > previous);
            previous = peak;
            for (var i = 1; i <= 120; i++)
                runtime.Render(scene, AudioAnalysisSnapshot.Silence, frame with { FrameNumber = i, Elapsed = frame.Delta * i });
            Assert.Equal(0, scene.CountLitVoxels());
        }
    }

    [Theory]
    [InlineData(ControlSourceKind.OverallLevel)]
    [InlineData(ControlSourceKind.AudioBand)]
    public void MatchedAudioPassagesAcrossStrengths(ControlSourceKind kind)
    {
        double previousPeak = 0;
        foreach (double amplitude in new[] { .04, .08, .16 })
        {
            var peaks = new List<double>();
            foreach (double strength in new[] { 0, .5, 1, 2, 3 })
            {
                var layer = new LayerDefinition { Effect = EffectKind.Pulse };
                layer.Source.Kind = kind;
                layer.Source.ReactionStrength = strength;
                layer.Spatial.Thickness = .2;
                layer.Timing.Decay = .35;
                layer.Color.Primary = new(255,255,255);
                var runtime = new CustomVisualizerRuntime(new() { Layers = [layer] });
                var radii = new List<double>();
                var scene = new VoxelScene(8,8,8);
                foreach (double fraction in new[] { 0, .25, .5, 1, .5, .25, 0 })
                {
                    double level = amplitude * fraction;
                    var input = AudioAnalysisSnapshot.Silence with { RawLevel = level, BuilderSpectrum = [level] };
                    runtime.Render(scene, input, new VisualizationFrame(TimeSpan.FromMilliseconds(radii.Count*55),
                        TimeSpan.FromMilliseconds(55), radii.Count, DeviceCapabilities.Rgb));
                    radii.Add(Radius(scene));
                }
                Assert.Equal(0, radii[0]);
                if (strength == 0) Assert.All(radii, r => Assert.Equal(0, r));
                peaks.Add(radii.Max());
                output.WriteLine($"{amplitude}/{strength}: {string.Join(" ",radii.Select(r => r.ToString("F2")))}");
            }
            for (int i = 1; i < peaks.Count; i++)
                Assert.True(peaks[i] > peaks[i - 1], $"Peak plateau at {amplitude}: {string.Join(", ", peaks)}");
            Assert.True(peaks[2] > previousPeak + .4);
            previousPeak = peaks[2];
            if (kind == ControlSourceKind.OverallLevel && amplitude == .16)
                Assert.True(peaks[4] - peaks[3] >= .20, "Louder passages need headroom above 200%");
        }
    }
}
