using LedCube.Core.Audio;
using LedCube.Core.Scene;

namespace LedCube.Core.Visualization.Builder;

public sealed partial class CustomVisualizerRuntime
{
    private sealed class ParticleLayer : CompiledLayer
    {
        private const int Capacity = 128;
        private const int MaxTrailSamples = 64;
        private const double MinimumBeatEnvelope = .2;
        private readonly ParticlePath[] _paths = new ParticlePath[Capacity];
        private readonly double[]? _birthTimes;
        private readonly double _trailSeconds;
        private DateTimeOffset? _lastBeatSnapshot;
        private double _previousBeatEnvelope;
        private double _lastElapsed = double.NegativeInfinity;
        private int _nextParticle;

        public ParticleLayer(LayerDefinition definition) : base(definition)
        {
            var parameters = definition.Particles ?? new();
            _trailSeconds = parameters.TrailSeconds;
            var beatDriven = definition.Source.Kind == ControlSourceKind.BeatTrigger;
            if (beatDriven)
            {
                _birthTimes = new double[Capacity];
                Array.Fill(_birthTimes, double.NegativeInfinity);
            }

            var cone = 1 - Math.Cos(Math.PI * parameters.Spread);
            var speed = definition.Timing.Speed;
            for (var index = 0; index < _paths.Length; index++)
            {
                var seed = index * 7 + 1;
                var origin = beatDriven ? new Point(.5, .5, .5) : new Point(
                    VisualizerMath.Noise(seed), VisualizerMath.Noise(seed + 1), VisualizerMath.Noise(seed + 2));
                var along = 1 - cone * VisualizerMath.Noise(seed + 3);
                var across = Math.Sqrt(Math.Max(0, 1 - along * along));
                var (sine, cosine) = Math.SinCos(Math.Tau * VisualizerMath.Noise(seed + 4));
                var velocity = new Point(speed * across * cosine, speed * across * sine, speed * along);
                _paths[index] = new ParticlePath(origin, velocity, VisualizerMath.Noise(seed + 5));
            }
        }

        public override void Render(VoxelScene scene, AudioAnalysisSnapshot audio, VisualizationFrame frame)
        {
            var target = new OrientedScene(scene, Definition.Spatial.Axis);
            var elapsed = frame.Elapsed.TotalSeconds;
            var count = (int)Math.Ceiling(Capacity * Definition.Spatial.Density * Source(audio, frame));
            var lifetime = Definition.Timing.Lifetime;

            if (_birthTimes is { } births)
            {
                UpdateBursts(births, audio, elapsed, count);
                for (var index = 0; index < births.Length; index++)
                {
                    var age = elapsed - births[index];
                    if (age < lifetime) DrawParticle(target, _paths[index], age, frame, wrap: false);
                }
                return;
            }

            var cycle = elapsed / lifetime + Definition.Timing.Phase;
            for (var index = 0; index < count; index++)
            {
                var path = _paths[index];
                var age = Wrap(cycle + path.Phase) * lifetime;
                DrawParticle(target, path, age, frame, wrap: true);
            }
        }

        private void UpdateBursts(double[] births, AudioAnalysisSnapshot audio, double elapsed, int count)
        {
            if (elapsed < _lastElapsed)
            {
                Array.Fill(births, double.NegativeInfinity);
                _nextParticle = 0;
                _lastBeatSnapshot = null;
                _previousBeatEnvelope = 0;
            }
            _lastElapsed = elapsed;

            // The renderer may see the same hit twice, or skip it and see only the rise in its envelope.
            var hit = audio.IsBeat && audio.Timestamp != _lastBeatSnapshot;
            var envelopeRose = !audio.IsBeat && audio.BeatEnvelope >= MinimumBeatEnvelope &&
                audio.BeatEnvelope > _previousBeatEnvelope;
            _previousBeatEnvelope = audio.BeatEnvelope;
            if (!hit && !envelopeRose) return;

            _lastBeatSnapshot = audio.Timestamp;
            for (var particle = 0; particle < count; particle++)
            {
                births[_nextParticle] = elapsed;
                _nextParticle = (_nextParticle + 1) % Capacity;
            }
        }

        private void DrawParticle(OrientedScene target, ParticlePath path, double age, VisualizationFrame frame, bool wrap)
        {
            var lifetime = Definition.Timing.Lifetime;
            var opacity = 1 - Definition.Timing.Decay * age / lifetime;
            PlotSample(target, path, age, opacity, frame, wrap);

            var duration = Math.Min(age, _trailSeconds);
            var span = Math.Max(target.Length, Math.Max(target.FirstSize, target.SecondSize)) - 1;
            var sampleCount = (int)Math.Min(MaxTrailSamples, Math.Ceiling(2 * duration * Definition.Timing.Speed * span));
            for (var sample = 1; sample <= sampleCount; sample++)
            {
                var lag = duration * sample / sampleCount;
                PlotSample(target, path, age - lag, opacity * (1 - lag / _trailSeconds), frame, wrap);
            }
        }

        private void PlotSample(OrientedScene target, ParticlePath path, double age, double opacity,
            VisualizationFrame frame, bool wrap)
        {
            if (opacity <= 0) return;
            var first = path.Origin.First + path.Velocity.First * age;
            var second = path.Origin.Second + path.Velocity.Second * age;
            var along = path.Origin.Along + path.Velocity.Along * age;
            if (wrap)
            {
                first = Wrap(first);
                second = Wrap(second);
                along = Wrap(along);
            }
            else if (first is < 0 or > 1 || second is < 0 or > 1 || along is < 0 or > 1)
            {
                return;
            }

            if (Definition.Spatial.Direction < 0) along = 1 - along;
            var x = VoxelScene.ScaleCoordinate(first, target.FirstSize);
            var y = VoxelScene.ScaleCoordinate(second, target.SecondSize);
            var slice = VoxelScene.ScaleCoordinate(along, target.Length);
            var color = Color(age / Definition.Timing.Lifetime, 1, frame, opacity);
            var previous = target[x, y, slice];
            if (!previous.IsLit || color.Intensity > previous.Intensity)
                target[x, y, slice] = color;
        }

        private readonly record struct Point(double First, double Second, double Along);
        private readonly record struct ParticlePath(Point Origin, Point Velocity, double Phase);
    }
}
