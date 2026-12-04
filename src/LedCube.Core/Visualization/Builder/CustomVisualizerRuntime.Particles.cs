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
        private const double BirthJitter = .18;
        private const long ScheduleSeed = 0x197A_3C69;
        private const long ContinuousSeed = 0x259A_20A0;
        private const long BurstSeed = 0x4E1B_5E91;
        private readonly StreamSlot[]? _stream;
        private readonly BurstParticle[]? _burst;
        private readonly double _trailSeconds;
        private readonly double _cone;
        private readonly double _speed;
        private readonly double _lifetime;
        private DateTimeOffset? _lastBeatSnapshot;
        private double _previousBeatEnvelope;
        private double _lastElapsed = double.NegativeInfinity;
        private long _burstNumber;
        private int _nextParticle;

        public ParticleLayer(LayerDefinition definition) : base(definition)
        {
            var parameters = definition.Particles ?? new();
            _trailSeconds = parameters.TrailSeconds;
            _cone = 1 - Math.Cos(Math.PI * parameters.Spread);
            _speed = definition.Timing.Speed;
            _lifetime = definition.Timing.Lifetime;
            if (definition.Source.Kind == ControlSourceKind.BeatTrigger)
            {
                _burst = new BurstParticle[Capacity];
                return;
            }

            _stream = new StreamSlot[Capacity];
            for (var index = 0; index < _stream.Length; index++)
            {
                var seed = ScheduleSeed + index * 2;
                // Adjacent birth windows can be up to (1 + BirthJitter) apart.
                // The longest such lifetime still fits within the configured maximum.
                var period = _lifetime * (.72 + .12 * VisualizerMath.Noise(seed));
                var phase = definition.Timing.Phase + VisualizerMath.Noise(seed + 1);
                _stream[index] = new StreamSlot(period, phase);
            }
        }

        public override void Render(VoxelScene scene, AudioAnalysisSnapshot audio, VisualizationFrame frame)
        {
            var target = new OrientedScene(scene, Definition.Spatial.Axis);
            var elapsed = frame.Elapsed.TotalSeconds;
            var input = Source(audio, frame);
            var desiredCount = Capacity * Definition.Spatial.Density * input;
            // Continuous audio density starts at zero. Round to the nearest slot
            // so an arbitrarily small input does not create a persistent particle.
            var count = Definition.Source.Kind is ControlSourceKind.OverallLevel or ControlSourceKind.AudioBand
                ? (int)Math.Round(desiredCount) : (int)Math.Ceiling(desiredCount);
            if (_burst is { } burst)
            {
                UpdateBursts(burst, audio, elapsed, count);
                for (var index = 0; index < burst.Length; index++)
                {
                    ref var particle = ref burst[index];
                    if (particle.Path.Lifetime == 0) continue;
                    var age = elapsed - particle.Birth;
                    if (age >= particle.Path.Lifetime) particle = default;
                    else if (age >= 0) DrawParticle(target, particle.Path, age, frame, wrap: false);
                }
                return;
            }

            for (var index = 0; index < count; index++)
            {
                ref var slot = ref _stream![index];
                var clock = elapsed / slot.Period + slot.Phase;
                if (clock < slot.Birth || clock >= slot.Death) StartContinuousLife(ref slot, index, clock);
                DrawParticle(target, slot.Path, (clock - slot.Birth) * slot.Period, frame, wrap: true);
            }
        }

        private void StartContinuousLife(ref StreamSlot slot, int index, double clock)
        {
            // Births are jittered within separate windows. The current life is either in this
            // window or the previous one, so seeking does not replay any intervening frames.
            var window = (long)Math.Floor(clock);
            var seed = PathSeed(ContinuousSeed, window, index);
            var birth = window + BirthJitter * VisualizerMath.Noise(seed);
            if (clock < birth)
            {
                window--;
                seed = PathSeed(ContinuousSeed, window, index);
                birth = window + BirthJitter * VisualizerMath.Noise(seed);
            }

            var death = window + 1 + BirthJitter * VisualizerMath.Noise(PathSeed(ContinuousSeed, window + 1, index));
            var origin = new Point(VisualizerMath.Noise(seed + 1), VisualizerMath.Noise(seed + 2), VisualizerMath.Noise(seed + 3));
            slot.Birth = birth;
            slot.Death = death;
            slot.Path = CreatePath(seed, origin, (death - birth) * slot.Period);
        }

        private void UpdateBursts(BurstParticle[] burst, AudioAnalysisSnapshot audio, double elapsed, int count)
        {
            if (elapsed < _lastElapsed)
            {
                Array.Clear(burst);
                _nextParticle = 0;
                _burstNumber = 0;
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
            var burstNumber = _burstNumber++;
            for (var index = 0; index < count; index++)
            {
                var seed = PathSeed(BurstSeed, burstNumber, index);
                var delay = index == 0 ? 0 : Math.Min(.06, _lifetime * .1) * VisualizerMath.Noise(seed + 1);
                var lifetime = _lifetime * (.65 + .35 * VisualizerMath.Noise(seed + 2));
                var path = CreatePath(seed, new Point(.5, .5, .5), lifetime);
                burst[_nextParticle] = new BurstParticle(elapsed + delay, path);
                _nextParticle = (_nextParticle + 1) % Capacity;
            }
        }

        private static long PathSeed(long seed, long birthNumber, int index) =>
            unchecked(seed + (birthNumber * Capacity + index) * 16);

        private ParticlePath CreatePath(long seed, Point origin, double lifetime)
        {
            var along = 1 - _cone * VisualizerMath.Noise(seed + 4);
            var across = Math.Sqrt(Math.Max(0, 1 - along * along));
            var (sine, cosine) = Math.SinCos(Math.Tau * VisualizerMath.Noise(seed + 5));
            var speed = _speed * (.8 + .4 * VisualizerMath.Noise(seed + 6));
            var velocity = new Point(speed * across * cosine, speed * across * sine, speed * along);
            return new ParticlePath(origin, velocity, lifetime);
        }

        private void DrawParticle(OrientedScene target, ParticlePath path, double age, VisualizationFrame frame, bool wrap)
        {
            var opacity = 1 - Definition.Timing.Decay * age / path.Lifetime;
            var firstSpeed = Math.Abs(path.Velocity.First) * (target.FirstSize - 1);
            var secondSpeed = Math.Abs(path.Velocity.Second) * (target.SecondSize - 1);
            var alongSpeed = Math.Abs(path.Velocity.Along) * (target.Length - 1);
            var voxelSpeed = Math.Max(alongSpeed, Math.Max(firstSpeed, secondSpeed));
            var motionAxis = voxelSpeed == alongSpeed ? Axis.Z : voxelSpeed == firstSpeed ? Axis.X : Axis.Y;
            PlotSample(target, path, age, opacity, frame, wrap, voxelSpeed > 0 ? motionAxis : null);

            var duration = Math.Min(age, _trailSeconds);
            var sampleCount = (int)Math.Min(MaxTrailSamples, Math.Ceiling(2 * duration * voxelSpeed));
            for (var sample = 1; sample <= sampleCount; sample++)
            {
                var lag = duration * sample / sampleCount;
                PlotSample(target, path, age - lag, opacity * (1 - lag / _trailSeconds), frame, wrap, motionAxis);
            }
        }

        private void PlotSample(OrientedScene target, ParticlePath path, double age, double opacity,
            VisualizationFrame frame, bool wrap, Axis? motionAxis)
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
            var progress = age / path.Lifetime;
            Put(target, x, y, slice, Color(progress, 1, frame, opacity));

            // Crossfade towards an adjacent voxel on the fastest grid axis. The nearest
            // voxel keeps its brightness so a dim particle does not blink out halfway over.
            var offset = motionAxis switch
            {
                Axis.X => first * (target.FirstSize - 1) - x,
                Axis.Y => second * (target.SecondSize - 1) - y,
                Axis.Z => along * (target.Length - 1) - slice,
                _ => 0
            };
            if (offset == 0) return;

            var step = Math.Sign(offset);
            if (motionAxis == Axis.X) x += step;
            else if (motionAxis == Axis.Y) y += step;
            else slice += step;
            Put(target, x, y, slice, Color(progress, 1, frame, opacity * 2 * Math.Abs(offset)));
        }

        private static void Put(OrientedScene target, int x, int y, int slice, VoxelColor color)
        {
            if (!color.IsLit) return;
            var previous = target[x, y, slice];
            if (!previous.IsLit || color.Intensity > previous.Intensity)
                target[x, y, slice] = color;
        }

        private struct StreamSlot(double period, double phase)
        {
            public readonly double Period = period;
            public readonly double Phase = phase;
            public double Birth;
            public double Death;
            public ParticlePath Path;
        }

        private readonly record struct BurstParticle(double Birth, ParticlePath Path);
        private readonly record struct Point(double First, double Second, double Along);
        private readonly record struct ParticlePath(Point Origin, Point Velocity, double Lifetime);
    }
}
