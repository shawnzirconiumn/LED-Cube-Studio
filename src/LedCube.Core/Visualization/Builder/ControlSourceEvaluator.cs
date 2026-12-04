using LedCube.Core.Audio;

namespace LedCube.Core.Visualization.Builder;

public static class ControlSourceEvaluator
{
    private const double LoudnessReference = .05;
    private const double BandReference = .10;

    public static double Evaluate(ControlSourceDefinition source, AudioAnalysisSnapshot audio, TimeSpan elapsed) =>
        Evaluate(source, audio, elapsed, source?.ReactionStrength ?? 0);

    internal static double Evaluate(ControlSourceDefinition source, AudioAnalysisSnapshot audio, TimeSpan elapsed, double strength)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(audio);
        var value = source.Kind switch
        {
            ControlSourceKind.Constant => 1,
            ControlSourceKind.OverallLevel => audio.RawLevel,
            ControlSourceKind.AudioBand => source.BandLayout == FrequencyBandLayout.ThreeBands
                ? ReadBand(audio.BuilderThreeBandSpectrum, source.ThreeBand)
                : ReadBand(audio.BuilderSpectrum ?? audio.Spectrum, source.Band),
            ControlSourceKind.BeatTrigger => audio.IsBeat ? 1 : audio.BeatEnvelope,
            ControlSourceKind.Oscillator => .5 + .5 * Math.Sin(
                elapsed.TotalSeconds * Math.Tau * source.Frequency + source.Phase * Math.Tau),
            _ => 0
        };
        value = double.IsFinite(value) ? Math.Max(0, value) : 0;
        if (source.Kind is ControlSourceKind.OverallLevel or ControlSourceKind.AudioBand)
        {
            // Fixed references keep the contrast between passages and across bands.
            // Apply both gains before the soft knee so higher strengths retain headroom.
            var gain = strength * Math.Clamp(audio.SensitivityPercent, 0, 200) / 100;
            var reference = source.Kind == ControlSourceKind.OverallLevel ? LoudnessReference : BandReference;
            value = gain > 0 ? value / (value + reference / gain) : 0;
        }
        else if (source.Kind == ControlSourceKind.BeatTrigger)
        {
            // Beat hits already peak at 1. A hard gain-and-clamp therefore made every strength at
            // or above 100% identical. A soft knee keeps the hit discrete, preserves its envelope,
            // and leaves useful headroom across the full strength range.
            var amplified = Math.Pow(Math.Min(1, value), .65) * strength;
            value = amplified / (1 + amplified);
        }
        return Math.Clamp(double.IsFinite(value) ? value : 0, 0, 1);
    }

    private static double ReadBand(IReadOnlyList<double>? bands, int band) =>
        bands is not null && band >= 0 && band < bands.Count ? bands[band] : 0;
}
