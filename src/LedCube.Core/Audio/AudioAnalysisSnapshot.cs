namespace LedCube.Core.Audio;

public sealed record AudioAnalysisSnapshot(
    double RawLevel,
    double LeftLevel,
    double RightLevel,
    IReadOnlyList<double> Spectrum,
    IReadOnlyList<double> LeftSpectrum,
    IReadOnlyList<double> RightSpectrum,
    double Bass,
    double Mid,
    double Treble,
    bool IsBeat,
    double BeatEnvelope,
    DateTimeOffset Timestamp)
{
    private static readonly double[] EmptyBands = new double[8];

    public static AudioAnalysisSnapshot Silence { get; } = new(
        0, 0, 0, EmptyBands, EmptyBands, EmptyBands, 0, 0, 0, false, 0, DateTimeOffset.MinValue);

    public AudioPipelineTiming PipelineTiming { get; init; }
    public int SensitivityPercent { get; init; } = 100;
    // Band amplitudes before display normalization or the Studio sensitivity gain.
    public IReadOnlyList<double>? BuilderSpectrum { get; init; }
    // Bass (50–200 Hz), Mids (200–3200 Hz), and Treble (3200–12800 Hz), in the same amplitude units.
    public IReadOnlyList<double>? BuilderThreeBandSpectrum { get; init; }
}
