using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using LedCube.Core.Audio;
using LedCube.Core.Devices;
using LedCube.Core.Scene;
using LedCube.Core.Visualization;
using LedCube.Core.Visualization.Builder;

namespace LedCube.App.Views;

internal sealed class BuilderScreenPreview : Control
{
    private readonly VoxelScene _scene;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(55) };

    public BuilderScreenPreview(VisualizerDefinition definition, CubeDeviceProfile profile)
    {
        var runtime = new CustomVisualizerRuntime(definition);
        _scene = new VoxelScene(profile.Width, profile.Depth, profile.Height);
        long frame = 0;
        _timer.Tick += (_, _) =>
        {
            var elapsed = _timer.Interval * frame;
            var t = elapsed.TotalSeconds;
            var beat = Math.Exp(-6 * (t % 0.6));
            var bands = Enumerable.Range(0, 8)
                .Select(i => 0.08 * (1 + Math.Sin(t * (2 + i * 0.2) + i))).ToArray();
            var level = 0.04 + 0.08 * beat;
            var audio = new AudioAnalysisSnapshot(level, level, level, bands, bands, bands,
                bands[0], bands[3], bands[7], beat > 0.75, beat, DateTimeOffset.UtcNow)
            {
                BuilderSpectrum = bands, BuilderThreeBandSpectrum = [bands[0], bands[3], bands[7]]
            };
            runtime.Render(_scene, audio, new VisualizationFrame(elapsed, _timer.Interval, frame++, profile.Capabilities));
            InvalidateVisual();
        };
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Brushes.Black, new Rect(Bounds.Size));
        var span = _scene.Width + _scene.Depth;
        var scale = Math.Min(Bounds.Width / (span + 2), Bounds.Height / (_scene.Height + span * 0.32 + 2));
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        for (var z = 0; z < _scene.Height; z++)
        for (var y = 0; y < _scene.Depth; y++)
        for (var x = 0; x < _scene.Width; x++)
        {
            var voxel = _scene[x, y, z];
            var point = new Point(center.X + (x - y) * scale,
                center.Y + ((x + y - (span - 2) / 2.0) * 0.32 - z + (_scene.Height - 1) / 2.0) * scale);
            var color = voxel.IsLit ? Color.FromRgb(voxel.R, voxel.G, voxel.B) : Color.FromRgb(35, 40, 45);
            var radius = scale * (voxel.IsLit ? 0.28 : 0.08);
            context.DrawEllipse(new Avalonia.Media.Immutable.ImmutableSolidColorBrush(color), null, point, radius, radius);
        }
    }
}
