namespace LedCube.Core.Visualization.Builder;

public sealed class WaveParameters
{
    public double Wavelength { get; set; } = 1;
    public double Amplitude { get; set; } = .35;
}

public sealed class HelixParameters
{
    public double Radius { get; set; } = .35;
    public double Turns { get; set; } = 1.25;
}

public sealed class ParticleParameters
{
    public double Spread { get; set; } = .4;
    public double TrailSeconds { get; set; } = .2;
}

public sealed class SphereParameters
{
    public double Radius { get; set; } = .33;
    public double Expansion { get; set; } = .08;
}

public sealed class ScannerParameters
{
    public double TrailSeconds { get; set; } = .25;
}
