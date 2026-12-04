using LedCube.Core.Audio;
using LedCube.Core.Devices;
using LedCube.Core.Diagnostics;
using LedCube.Core.Scene;
using LedCube.Core.Visualization;
using LedCube.Core.Visualization.Builder;

namespace LedCube.Tests;

public sealed class VisualizerBuilderAudioCalibrationTests
{
    private const int SampleRate = 48_000;

    [Fact]
    public void ALayeredMusicPassageDistinguishesSilenceQuietModerateAndLoudPlayback()
    {
        double[] gains = [0, .04, .30, 1];
        var response = gains.Select(gain => Evaluate(ControlSourceKind.OverallLevel,
            Analyze(Music(.34 * gain, .26 * gain, .18 * gain)))).ToArray();

        Assert.Equal(0, response[0]);
        Assert.InRange(response[1], .02, .20);
        Assert.True(response[2] - response[1] > .15);
        Assert.True(response[3] - response[2] > .18);
        // A full-brightness channel crosses the cube's middle and high thresholds, near .25 and .75.
        Assert.InRange(response[2], .27, .73);
        Assert.InRange(response[3], .77, .90);
    }

    [Fact]
    public void WindowLoudnessIsIndependentOfHowCapturePartitionsThePcm()
    {
        var loud = Music(.32, .25, .18);
        var quiet = Music(.02, .01, .02);
        double Passage(double time, double phase) => time < .108 ? quiet(time, phase) : loud(time, phase);

        var oneCallback = new PcmFeed(new SpectrumAnalyzer()).Play(Passage, blocks: 1, blockSize: 6 * SpectrumAnalyzer.HopSize);
        var multipleCallbacks = new PcmFeed(new SpectrumAnalyzer()).Play(Passage, blocks: 6);

        Assert.Equal(oneCallback.RawLevel, multipleCallbacks.RawLevel, 10);
        Assert.Equal(Evaluate(ControlSourceKind.OverallLevel, oneCallback),
            Evaluate(ControlSourceKind.OverallLevel, multipleCallbacks), 10);
    }

    [Theory]
    [InlineData(1, .28, .009, .014)]
    [InlineData(3, .012, .28, .011)]
    [InlineData(6, .011, .013, .28)]
    public void BandReactionTracksTheDominantInstrumentInAMixedPassage(int expectedBand,
        double bass, double keys, double treble)
    {
        var response = BandResponses(Analyze(Music(bass, keys, treble)));

        Assert.Equal(expectedBand, Array.IndexOf(response, response.Max()));
        Assert.True(response[expectedBand] - new[] { 1, 3, 6 }.Where(band => band != expectedBand)
            .Max(band => response[band]) > .25);
    }

    [Fact]
    public void AscendingSweepStillIdentifiesAllEightBands()
    {
        double[] frequencies = [70.3125, 140.625, 281.25, 562.5, 1125, 2250, 4500, 9000];
        var input = new PcmFeed(new SpectrumAnalyzer());
        for (var band = 0; band < frequencies.Length; band++)
        {
            var frequency = frequencies[band];
            var snapshot = input.Play((time, shift) => .16 * Tone(time, frequency, shift), blocks: 28);
            var response = BandResponses(snapshot);

            Assert.Equal(band, Array.IndexOf(response, response.Max()));
            Assert.True(response[band] - response.Where((_, other) => other != band).Max() > .06);
        }
    }

    [Fact]
    public void BandReleaseLetsAQuieterIncomingPartTakeOver()
    {
        var input = new PcmFeed(new SpectrumAnalyzer());
        var bassPassage = input.Play(Music(.28, .009, .007), blocks: 24);
        Assert.True(Evaluate(ControlSourceKind.AudioBand, bassPassage, band: 1) > .50);

        var keysPassage = input.Play(Music(.008, .16, .01), blocks: 24);
        var bassTail = Evaluate(ControlSourceKind.AudioBand, keysPassage, band: 1);
        var keys = Evaluate(ControlSourceKind.AudioBand, keysPassage, band: 3);

        Assert.True(keys - bassTail > .10);
        Assert.True(bassTail > 0);
    }

    [Theory]
    [InlineData(ControlSourceKind.OverallLevel)]
    [InlineData(ControlSourceKind.AudioBand)]
    public void GlobalSensitivityAppliesOnceWithoutFlatteningAMixedSignal(ControlSourceKind kind)
    {
        var music = Music(.13, .11, .07);
        double[] responses = [.. new[] { 0, 50, 100, 200 }.Select(sensitivity =>
            Evaluate(kind, Analyze(music, sensitivity), band: 1))];

        Assert.Equal(0, responses[0]);
        Assert.True(responses[1] > .05);
        Assert.True(responses[2] - responses[1] > .05);
        Assert.True(responses[3] - responses[2] > .05);
        Assert.True(responses[3] < .95);

        // Doubling gain should double the ratio to the remaining headroom, not apply it twice.
        static double Ratio(double response) => response / (1 - response);
        Assert.Equal(2, Ratio(responses[2]) / Ratio(responses[1]), 6);
        Assert.Equal(2, Ratio(responses[3]) / Ratio(responses[2]), 6);
    }

    [Fact]
    public void ARealAnalyzerBeatStillStartsCenteredParticlesAndZeroStrengthPreventsTheBurst()
    {
        var analyzer = new SpectrumAnalyzer();
        var input = new PcmFeed(analyzer);
        input.Play(Music(.02, .10, .07), blocks: 18);
        AudioAnalysisSnapshot? beat = null;
        analyzer.SnapshotAvailable += (_, snapshot) =>
        {
            if (snapshot.IsBeat) beat ??= snapshot;
        };

        input.Play(Music(.65, .10, .07), blocks: 6);
        Assert.NotNull(beat);
        Assert.InRange(beat.BeatEnvelope, .35, 1);
        Assert.Equal(.5, Evaluate(ControlSourceKind.BeatTrigger, beat));
        Assert.Equal(0, Evaluate(ControlSourceKind.BeatTrigger, beat, strength: 0));

        var scene = new VoxelScene(8, 8, 8);
        var frame = new VisualizationFrame(TimeSpan.Zero, TimeSpan.Zero, 0, DeviceCapabilities.Rgb);
        Particles(strength: 1).Render(scene, beat, frame);
        Assert.True(scene[4, 4, 4].IsLit);
        Particles(strength: 0).Render(scene, beat, frame);
        Assert.Equal(0, scene.CountLitVoxels());
        Assert.True(beat.IsBeat);
    }

    [Theory]
    [InlineData(ControlSourceKind.OverallLevel)]
    [InlineData(ControlSourceKind.AudioBand)]
    [InlineData(ControlSourceKind.BeatTrigger)]
    public void RainGoesDarkAfterPcmFallsSilent(ControlSourceKind kind)
    {
        var analyzer = new SpectrumAnalyzer();
        var input = new PcmFeed(analyzer);
        var rain = new LayerDefinition { Effect = EffectKind.Rain };
        rain.Source.Kind = kind;
        rain.Source.Band = 1;
        rain.Source.ReactionStrength = 3;
        var runtime = new CustomVisualizerRuntime(new() { Layers = [rain] });
        var scene = new VoxelScene(8, 8, 8);
        var frame = new VisualizationFrame(TimeSpan.Zero, TimeSpan.Zero, 0, DeviceCapabilities.Rgb);
        int lit = 0;
        analyzer.SnapshotAvailable += (_, snapshot) =>
        {
            runtime.Render(scene, snapshot, frame);
            lit = Math.Max(lit, scene.CountLitVoxels());
        };
        input.Play(Music(.02, .10, .07), blocks: 18);
        input.Play(Music(.65, .10, .07), blocks: 8);
        Assert.True(lit > 0);
        input.Play((_, _) => 0, blocks: 180);
        Assert.Equal(0, scene.CountLitVoxels());
        lit = 0;
        input.Play((_, _) => 0, blocks: 20);
        Assert.Equal(0, lit);
    }

    private static AudioAnalysisSnapshot Analyze(Func<double, double, double> signal, int sensitivity = 100) =>
        new PcmFeed(new SpectrumAnalyzer { SensitivityPercent = sensitivity }).Play(signal, blocks: 24);

    private static double[] BandResponses(AudioAnalysisSnapshot audio) => Enumerable.Range(0, SpectrumAnalyzer.BandCount)
        .Select(band => Evaluate(ControlSourceKind.AudioBand, audio, band)).ToArray();

    private static double Evaluate(ControlSourceKind kind, AudioAnalysisSnapshot audio, int band = 0, double strength = 1) =>
        ControlSourceEvaluator.Evaluate(new ControlSourceDefinition { Kind = kind, Band = band, ReactionStrength = strength },
            audio, TimeSpan.Zero);

    private static Func<double, double, double> Music(double bass, double keys, double treble) => (time, stereoPhase) =>
        bass * (.85 + .15 * Tone(time, 3.8)) * (.76 * Tone(time, 143, stereoPhase) + .24 * Tone(time, 173)) +
        keys * (.81 + .19 * Tone(time, 2.3)) * (.61 * Tone(time, 483, stereoPhase) + .26 * Tone(time, 617) + .13 * Tone(time, 731)) +
        treble * (.80 + .20 * Tone(time, 6.2)) * (.59 * Tone(time, 3521, stereoPhase) + .27 * Tone(time, 4513) + .14 * Tone(time, 5309));

    private static double Tone(double time, double frequency, double phase = 0) => Math.Sin(Math.Tau * frequency * time + phase);

    private static CustomVisualizerRuntime Particles(double strength) => new(new VisualizerDefinition
    {
        Layers =
        [
            new LayerDefinition
            {
                Effect = EffectKind.Particles,
                Spatial = new SpatialDefinition { Density = .5 },
                Particles = new ParticleParameters { TrailSeconds = 0 },
                Source = new ControlSourceDefinition { Kind = ControlSourceKind.BeatTrigger, ReactionStrength = strength }
            }
        ]
    });

    private sealed class PcmFeed(SpectrumAnalyzer analyzer)
    {
        private readonly long _origin = PipelineClock.GetTimestamp();
        private long _position;

        public AudioAnalysisSnapshot Play(Func<double, double, double> signal, int blocks, int blockSize = SpectrumAnalyzer.HopSize)
        {
            for (var block = 0; block < blocks; block++)
            {
                var left = new float[blockSize];
                var right = new float[left.Length];
                for (var index = 0; index < left.Length; index++)
                {
                    var time = _position++ / (double)SampleRate;
                    left[index] = (float)signal(time, 0);
                    right[index] = (float)(.94 * signal(time, .23));
                }

                analyzer.Process(new AudioBuffer(left, right, SampleRate)
                {
                    AudioDataTimestamp = PipelineClock.Add(_origin, TimeSpan.FromSeconds(_position / (double)SampleRate))
                });
            }
            return analyzer.Latest;
        }
    }
}
