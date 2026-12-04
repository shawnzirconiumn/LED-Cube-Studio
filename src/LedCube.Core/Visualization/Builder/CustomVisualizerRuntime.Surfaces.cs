using LedCube.Core.Audio;
using LedCube.Core.Scene;

namespace LedCube.Core.Visualization.Builder;

public sealed partial class CustomVisualizerRuntime
{
    private sealed class WaveLayer(LayerDefinition definition) : CompiledLayer(definition)
    {
        private readonly WaveParameters _parameters = definition.Wave ?? new();

        public override void Render(VoxelScene scene, AudioAnalysisSnapshot audio, VisualizationFrame frame)
        {
            var target = new OrientedScene(scene, Definition.Spatial.Axis);
            var input = Definition.Color.AudioDrivenIntensity ? Source(audio, frame) : AnimatedGeometrySource(audio, frame);
            var amplitude = _parameters.Amplitude * (Definition.Color.AudioDrivenIntensity ? 1 : input);
            var travel = Definition.Spatial.Direction * Definition.Timing.Speed * frame.Elapsed.TotalSeconds;
            var phase = Wrap(Definition.Timing.Phase - travel / _parameters.Wavelength);

            for (var slice = 0; slice < target.Length; slice++)
            {
                var position = VisualizerMath.Unit(slice, target.Length);
                var angle = Math.Tau * (position / _parameters.Wavelength + phase);
                var first = VoxelScene.ScaleCoordinate(.5 + amplitude * Math.Sin(angle), target.FirstSize);
                var color = Color(position, input, frame);
                for (var second = 0; second < target.SecondSize; second++)
                    target[first, second, slice] = color;
            }
        }
    }

    private sealed class HelixLayer(LayerDefinition definition) : CompiledLayer(definition)
    {
        private readonly HelixParameters _parameters = definition.Helix ?? new();

        public override void Render(VoxelScene scene, AudioAnalysisSnapshot audio, VisualizationFrame frame)
        {
            var target = new OrientedScene(scene, Definition.Spatial.Axis);
            var input = Definition.Color.AudioDrivenIntensity ? Source(audio, frame) : AnimatedGeometrySource(audio, frame);
            var radius = _parameters.Radius * (Math.Min(target.FirstSize, target.SecondSize) - 1);
            if (!Definition.Color.AudioDrivenIntensity) radius *= input;
            var phase = Wrap(Definition.Timing.Phase +
                Definition.Spatial.Direction * Definition.Timing.Speed * frame.Elapsed.TotalSeconds);

            // Sample along both the axial and circular travel to avoid holes between turns.
            var arcLength = Math.Tau * _parameters.Turns * radius;
            var segments = target.Length == 1 ? 0 : (int)Math.Ceiling(2 * (target.Length - 1 + arcLength));
            var firstCenter = (target.FirstSize - 1) * .5;
            var secondCenter = (target.SecondSize - 1) * .5;
            for (var step = 0; step <= segments; step++)
            {
                var position = VisualizerMath.Unit(step, segments + 1);
                var angle = Math.Tau * (_parameters.Turns * position + phase);
                var (sine, cosine) = Math.SinCos(angle);
                var first = (int)Math.Round(firstCenter + radius * cosine);
                var second = (int)Math.Round(secondCenter + radius * sine);
                var slice = VoxelScene.ScaleCoordinate(position, target.Length);
                target[first, second, slice] = Color(position, input, frame);
            }
        }
    }

    private sealed class SphereLayer(LayerDefinition definition) : CompiledLayer(definition)
    {
        private readonly SphereParameters _parameters = definition.Sphere ?? new();

        public override void Render(VoxelScene scene, AudioAnalysisSnapshot audio, VisualizationFrame frame)
        {
            var target = new OrientedScene(scene, Definition.Spatial.Axis);
            var input = Definition.Color.AudioDrivenIntensity ? Source(audio, frame) : AnimatedGeometrySource(audio, frame);
            var phase = Wrap(Definition.Timing.Phase +
                Definition.Spatial.Direction * Definition.Timing.Speed * frame.Elapsed.TotalSeconds);
            var radius = Math.Clamp(_parameters.Radius + _parameters.Expansion * Math.Sin(Math.Tau * phase), 0, .5);
            if (!Definition.Color.AudioDrivenIntensity) radius *= input;
            var span = Math.Min(target.Length, Math.Min(target.FirstSize, target.SecondSize)) - 1;
            var halfWidth = Definition.Spatial.Thickness * .5;
            var inner = Math.Max(0, radius - halfWidth) * span;
            var outer = (radius + halfWidth) * span;
            var innerSquared = inner * inner;
            var outerSquared = outer * outer;

            for (var slice = 0; slice < target.Length; slice++)
            {
                var color = Color(VisualizerMath.Unit(slice, target.Length), input, frame);
                if (!color.IsLit) continue;
                var (sliceNear, sliceFar) = CellDistanceSquared(slice, target.Length);
                for (var second = 0; second < target.SecondSize; second++)
                {
                    var (secondNear, secondFar) = CellDistanceSquared(second, target.SecondSize);
                    for (var first = 0; first < target.FirstSize; first++)
                    {
                        var (firstNear, firstFar) = CellDistanceSquared(first, target.FirstSize);
                        if (firstNear + secondNear + sliceNear <= outerSquared &&
                            firstFar + secondFar + sliceFar >= innerSquared)
                            target[first, second, slice] = color;
                    }
                }
            }
        }

        // A voxel covers a cell. Test the cell's radial interval so that a thin shell
        // remains visible even when the center falls between voxels on an even-sized cube.
        private static (double Near, double Far) CellDistanceSquared(int coordinate, int size)
        {
            if (size == 1) return (0, 0);
            var distance = Math.Abs(coordinate - (size - 1) * .5);
            var near = Math.Max(0, distance - .5);
            var far = distance + .5;
            return (near * near, far * far);
        }
    }

    private sealed class ScannerLayer(LayerDefinition definition) : CompiledLayer(definition)
    {
        private readonly ScannerParameters _parameters = definition.Scanner ?? new();

        public override void Render(VoxelScene scene, AudioAnalysisSnapshot audio, VisualizationFrame frame)
        {
            var target = new OrientedScene(scene, Definition.Spatial.Axis);
            var input = Source(audio, frame);
            var speed = Definition.Timing.Speed;
            var elapsed = Math.Max(0, frame.Elapsed.TotalSeconds);
            var cycle = 2 * Wrap(Definition.Timing.Phase + speed * elapsed * .5);
            var head = 1 - Math.Abs(cycle - 1);
            var forward = Definition.Spatial.Direction > 0;
            var nearestSlice = VoxelScene.ScaleCoordinate(forward ? head : 1 - head, target.Length);
            var halfWidth = .5 * Math.Max(Definition.Spatial.Thickness, 1d / Math.Max(1, target.Length - 1));

            for (var slice = 0; slice < target.Length; slice++)
            {
                var position = VisualizerMath.Unit(slice, target.Length);
                var oriented = forward ? position : 1 - position;
                var opacity = slice == nearestSlice || Math.Abs(oriented - head) <= halfWidth ? 1 :
                    TrailOpacity(cycle, oriented, halfWidth, speed, elapsed);
                if (opacity <= 0) continue;

                var color = Color(position, input, frame, opacity);
                for (var second = 0; second < target.SecondSize; second++)
                for (var first = 0; first < target.FirstSize; first++)
                    target[first, second, slice] = color;
            }
        }

        private double TrailOpacity(double cycle, double position, double halfWidth, double speed, double elapsed)
        {
            if (_parameters.TrailSeconds == 0 || speed == 0) return 0;
            // In each round trip a slice can be left going forward or backward.
            // Use the nearer exit in time, including crossings before a bounce.
            var forwardExit = Math.Min(1, position + halfWidth);
            var returnExit = 2 - Math.Max(0, position - halfWidth);
            var age = 2 * Math.Min(Wrap((cycle - forwardExit) * .5), Wrap((cycle - returnExit) * .5)) / speed;
            return age <= elapsed ? Math.Max(0, 1 - age / _parameters.TrailSeconds) : 0;
        }
    }

    // The two transverse axes, followed by the selected axis, use cyclic XYZ order.
    private readonly struct OrientedScene
    {
        private readonly VoxelScene _scene;
        private readonly Axis _axis;

        public OrientedScene(VoxelScene scene, Axis axis)
        {
            _scene = scene;
            _axis = axis;
            (FirstSize, SecondSize, Length) = axis switch
            {
                Axis.X => (scene.Depth, scene.Height, scene.Width),
                Axis.Y => (scene.Height, scene.Width, scene.Depth),
                _ => (scene.Width, scene.Depth, scene.Height)
            };
        }

        public int FirstSize { get; }
        public int SecondSize { get; }
        public int Length { get; }

        public VoxelColor this[int first, int second, int slice]
        {
            get
            {
                var (x, y, z) = Coordinates(first, second, slice);
                return _scene[x, y, z];
            }
            set
            {
                var (x, y, z) = Coordinates(first, second, slice);
                _scene[x, y, z] = value;
            }
        }

        private (int X, int Y, int Z) Coordinates(int first, int second, int slice) => _axis switch
        {
            Axis.X => (slice, first, second),
            Axis.Y => (second, slice, first),
            _ => (first, second, slice)
        };
    }
}
