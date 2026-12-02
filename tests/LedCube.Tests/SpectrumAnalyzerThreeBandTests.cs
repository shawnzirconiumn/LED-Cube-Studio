using LedCube.Core.Audio;

namespace LedCube.Tests;

public sealed class SpectrumAnalyzerThreeBandTests
{
    [Fact]
    public void BroadBandsSumThePowerOfMixedTonesOnOneAbsoluteScale()
    {
        var sample = Mixture(48000,
            (4, .12), (7, .16),
            (23, .03), (45, .04),
            (170, .06), (350, .08));
        var analyzer = new SpectrumAnalyzer { SensitivityPercent = 200 };
        analyzer.Process(sample);

        var broad = analyzer.Latest.BuilderThreeBandSpectrum!;
        Assert.Equal(SpectrumAnalyzer.BuilderThreeBandCount, broad.Count);
        Assert.InRange(broad[0], .199, .201);
        Assert.InRange(broad[1], .049, .051);
        Assert.InRange(broad[2], .099, .101);
        Assert.Equal(SpectrumAnalyzer.BandCount, analyzer.Latest.Spectrum.Count);
        Assert.Equal(SpectrumAnalyzer.BandCount, analyzer.Latest.BuilderSpectrum!.Count);

        var mutedDisplay = new SpectrumAnalyzer { SensitivityPercent = 0 };
        mutedDisplay.Process(sample);
        Assert.Equal(broad, mutedDisplay.Latest.BuilderThreeBandSpectrum!);
        Assert.All(mutedDisplay.Latest.Spectrum, level => Assert.Equal(0, level));
    }

    [Fact]
    public void BroadBandAboveNyquistStaysEmpty()
    {
        // At a 4 kHz sample rate the 125 Hz and 750 Hz tones are in Bass and Mids.
        var analyzer = new SpectrumAnalyzer();
        analyzer.Process(Mixture(4000, (64, .05), (384, .14)));

        var broad = analyzer.Latest.BuilderThreeBandSpectrum!;
        Assert.InRange(broad[0], .049, .051);
        Assert.InRange(broad[1], .139, .141);
        Assert.Equal(0, broad[2]);
    }

    [Fact]
    public void BroadBassCountsAResolvedBinOnceWhenFineBandsShareTheirFallback()
    {
        // At 384 kHz the FFT's first non-DC bin is 187.5 Hz. The legacy fine bands
        // at 50–100 and 100–200 Hz both report this bin, but broad Bass uses it once.
        var analyzer = new SpectrumAnalyzer();
        analyzer.Process(Mixture(384000, (1, .2), (20, .05)));

        var broad = analyzer.Latest.BuilderThreeBandSpectrum!;
        var fine = analyzer.Latest.BuilderSpectrum!;
        Assert.True(broad[0] > .07);
        Assert.Equal(fine[0], fine[1], 9);
        Assert.Equal(fine[1], broad[0], 9);
    }

    private static AudioBuffer Mixture(int sampleRate, params (int Bin, double Amplitude)[] tones)
    {
        var samples = new float[SpectrumAnalyzer.FftSize * 8];
        for (var i = 0; i < samples.Length; i++)
        {
            double sum = 0;
            foreach (var (bin, amplitude) in tones)
                sum += amplitude * Math.Sin(Math.Tau * bin * i / SpectrumAnalyzer.FftSize);
            samples[i] = (float)sum;
        }
        return new AudioBuffer(samples, samples, sampleRate);
    }
}
