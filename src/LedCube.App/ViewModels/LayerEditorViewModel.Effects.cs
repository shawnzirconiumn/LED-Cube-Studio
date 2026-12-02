using System.Runtime.CompilerServices;
using LedCube.Core.Visualization.Builder;

namespace LedCube.App.ViewModels;

public sealed partial class LayerEditorViewModel
{
    private static readonly WaveParameters DefaultWave = new();
    private static readonly HelixParameters DefaultHelix = new();
    private static readonly ParticleParameters DefaultParticles = new();
    private static readonly SphereParameters DefaultSphere = new();
    private static readonly ScannerParameters DefaultScanner = new();
    private static readonly IReadOnlyList<string> ForwardReverse = ["Forward", "Reverse"];
    private static readonly IReadOnlyList<string> SphereDirections = ["Expand First", "Contract First"];
    private static readonly IReadOnlyList<string> ScannerDirections = ["Low End", "High End"];
    private static readonly IReadOnlyList<string> WaveReactionTargets = ["Amplitude", "Brightness"];
    private static readonly IReadOnlyList<string> RadiusReactionTargets = ["Radius", "Brightness"];
    private static readonly IReadOnlyList<string> ScannerReactionTargets = ["Off", "Brightness"];
    private BuilderMode _mode;

    private bool IsNewEffect => Effect is EffectKind.Wave or EffectKind.Helix or EffectKind.Particles or EffectKind.Sphere or EffectKind.Scanner;
    private bool ShowAdvanced => _mode != BuilderMode.Simple;
    private bool ShowFullRanges => _mode == BuilderMode.Expert && IsNewEffect;
    private bool ReactsToSource => Effect != EffectKind.Scanner || AudioDrivenIntensity;

    internal void SetMode(BuilderMode mode)
    {
        if (_mode == mode) return;
        _mode = mode;
        NotifyModeControls();
    }

    public bool ShowWaveShape => Effect == EffectKind.Wave;
    public bool ShowRadius => Effect is EffectKind.Helix or EffectKind.Sphere;
    public bool ShowHelixTurns => Effect == EffectKind.Helix;
    public bool ShowParticleSpread => Effect == EffectKind.Particles;
    public bool ShowSphereExpansion => Effect == EffectKind.Sphere;
    public bool ShowTrailTime => Effect == EffectKind.Scanner || (Effect == EffectKind.Particles && ShowAdvanced);
    public bool ShowParticleFade => Effect == EffectKind.Particles;

    public IReadOnlyList<string> DirectionChoices => Effect switch
    {
        EffectKind.Sphere => SphereDirections,
        EffectKind.Scanner => ScannerDirections,
        EffectKind.Wave or EffectKind.Helix or EffectKind.Particles => ForwardReverse,
        _ => BuilderLabels.DirectionChoices
    };

    public string DirectionLabel => Effect switch
    {
        EffectKind.Helix => "Rotation Direction",
        EffectKind.Sphere => "Start Motion",
        EffectKind.Scanner => "Start From",
        _ => "Direction"
    };

    public string? DirectionHelp => Effect switch
    {
        EffectKind.Helix => "Reverses rotation around the Helix Axis.",
        EffectKind.Sphere => "Sets whether the shell expands or contracts first when Motion Offset is zero.",
        EffectKind.Scanner => "Chooses the starting end of the Travel Axis when Motion Offset is zero.",
        EffectKind.Wave or EffectKind.Particles => "Reverses motion along the selected axis.",
        _ => null
    };

    public IReadOnlyList<string> ReactionTargetChoices => Effect switch
    {
        EffectKind.Wave => WaveReactionTargets,
        EffectKind.Helix or EffectKind.Sphere => RadiusReactionTargets,
        EffectKind.Scanner => ScannerReactionTargets,
        _ => []
    };

    public string? ReactionTargetChoice
    {
        get
        {
            var choices = ReactionTargetChoices;
            return choices.Count == 0 ? null : choices[AudioDrivenIntensity ? 1 : 0];
        }
        set
        {
            var choices = ReactionTargetChoices;
            if (choices.Count == 0) return;
            if (value == choices[0]) AudioDrivenIntensity = false;
            else if (value == choices[1]) AudioDrivenIntensity = true;
        }
    }

    public string LifetimeLabel => Effect == EffectKind.Rain ? "Trail Time" : "Lifetime";
    public string? LifetimeHelp => Effect == EffectKind.Particles ? "Time before particles expire or respawn." : null;
    public string ThicknessLabel => Effect == EffectKind.Scanner ? "Width" : "Thickness";
    public string ThicknessHelp => Effect switch
    {
        EffectKind.Sphere => "Shell thickness as a percentage of the shortest cube dimension. Zero draws just the surface.",
        EffectKind.Scanner => "Sweep width as a percentage of the Travel Axis. Zero keeps at least one slice visible.",
        _ => "Thickness as a percentage of the cube size."
    };

    public string MotionPhaseLabel => Effect == EffectKind.Rain ? "Drop Pattern Offset (%)" : "Motion Offset (%)";
    public string MotionPhaseHelp => Effect switch
    {
        EffectKind.Rain => "Offsets every drop along its repeating path.",
        EffectKind.Particles => "Offsets continuous particles within their lifetime cycle.",
        EffectKind.Scanner => "Offsets the starting position within a full out-and-back sweep.",
        _ => "Offsets the starting point within one motion cycle."
    };

    private string SpeedUnits => Effect switch
    {
        EffectKind.Helix => "rev/s",
        EffectKind.Sphere => "cycle/s",
        _ => "cube/s"
    };

    // Smaller slider ranges make ordinary adjustments easier. Keep a saved value in range
    // when switching modes, and expose the full schema range for new effects in Expert.
    public double SpeedMaximum => Math.Max(Speed, ShowFullRanges ? 100 : 2);
    public double FrequencyMaximum => Math.Max(Frequency, ShowFullRanges ? 100 : 10);
    public double RainbowSpeedMaximum => Math.Max(Math.Abs(RainbowSpeed), ShowFullRanges ? 5 : 2);
    public double RainbowSpeedMinimum => -RainbowSpeedMaximum;
    public double LifetimeMaximum => Math.Max(Lifetime, ShowFullRanges ? 120 : 5);
    public double LifetimeMinimum => Effect == EffectKind.Particles ? .001 : Math.Min(.1, Lifetime);
    public double ThicknessMinimumPercent => Effect is EffectKind.Sphere or EffectKind.Scanner ? 0 : .1;

    public double WavelengthPercent
    {
        get => (_definition.Wave ?? DefaultWave).Wavelength * 100;
        set => SetParameter(WavelengthPercent, Math.Clamp(value, 5, 200),
            percent => (_definition.Wave ??= new()).Wavelength = percent / 100, nameof(WavelengthDisplay));
    }

    public double WaveAmplitudePercent
    {
        get => (_definition.Wave ?? DefaultWave).Amplitude * 100;
        set => SetParameter(WaveAmplitudePercent, Math.Clamp(value, 0, 50),
            percent => (_definition.Wave ??= new()).Amplitude = percent / 100, nameof(WaveAmplitudeDisplay));
    }

    public double RadiusPercent
    {
        get => (Effect == EffectKind.Sphere ? (_definition.Sphere ?? DefaultSphere).Radius :
            (_definition.Helix ?? DefaultHelix).Radius) * 100;
        set
        {
            var percent = Math.Clamp(value, 0, 50);
            if (Effect == EffectKind.Sphere)
                SetParameter(RadiusPercent, percent, next => (_definition.Sphere ??= new()).Radius = next / 100, nameof(RadiusDisplay));
            else if (Effect == EffectKind.Helix)
                SetParameter(RadiusPercent, percent, next => (_definition.Helix ??= new()).Radius = next / 100, nameof(RadiusDisplay));
        }
    }

    public double HelixTurns
    {
        get => (_definition.Helix ?? DefaultHelix).Turns;
        set => SetParameter(HelixTurns, Math.Clamp(value, 0, 8),
            turns => (_definition.Helix ??= new()).Turns = turns, nameof(HelixTurnsDisplay));
    }

    public double ParticleSpreadDegrees
    {
        get => (_definition.Particles ?? DefaultParticles).Spread * 180;
        set => SetParameter(ParticleSpreadDegrees, Math.Clamp(value, 0, 180),
            degrees => (_definition.Particles ??= new()).Spread = degrees / 180, nameof(ParticleSpreadDisplay));
    }

    public double ParticleFadePercent { get => Decay * 100; set => Decay = Math.Clamp(value, 0, 100) / 100; }

    public double SphereExpansionPercent
    {
        get => (_definition.Sphere ?? DefaultSphere).Expansion * 100;
        set => SetParameter(SphereExpansionPercent, Math.Clamp(value, 0, 50),
            percent => (_definition.Sphere ??= new()).Expansion = percent / 100, nameof(SphereExpansionDisplay));
    }

    public double TrailSeconds
    {
        get => Effect == EffectKind.Scanner ? (_definition.Scanner ?? DefaultScanner).TrailSeconds :
            (_definition.Particles ?? DefaultParticles).TrailSeconds;
        set
        {
            var seconds = Math.Clamp(value, 0, 5);
            if (Effect == EffectKind.Scanner)
                SetParameter(TrailSeconds, seconds, next => (_definition.Scanner ??= new()).TrailSeconds = next, nameof(TrailTimeDisplay));
            else if (Effect == EffectKind.Particles)
                SetParameter(TrailSeconds, seconds, next => (_definition.Particles ??= new()).TrailSeconds = next, nameof(TrailTimeDisplay));
        }
    }

    public string WavelengthDisplay => $"{WavelengthPercent:0.#}%";
    public string WaveAmplitudeDisplay => $"{WaveAmplitudePercent:0.#}%";
    public string RadiusDisplay => $"{RadiusPercent:0.#}%";
    public string HelixTurnsDisplay => $"{HelixTurns:0.0#} turns";
    public string ParticleSpreadDisplay => $"{ParticleSpreadDegrees:0.#}°";
    public string ParticleFadeDisplay => $"{ParticleFadePercent:0}%";
    public string SphereExpansionDisplay => $"{SphereExpansionPercent:0.#}%";
    public string TrailTimeDisplay => $"{TrailSeconds:0.0#} s";

    private void SetParameter(double current, double value, Action<double> assign, string displayProperty,
        [CallerMemberName] string? propertyName = null)
    {
        if (double.IsFinite(value) && Set(current, value, assign, propertyName)) OnPropertyChanged(displayProperty);
    }

    private void NotifyModeControls()
    {
        foreach (var property in new[]
        {
            nameof(ShowDirection), nameof(ShowAxis), nameof(ShowThickness), nameof(ShowLifetime), nameof(ShowTrailTime),
            nameof(ShowAudioIntensity), nameof(SpeedMaximum), nameof(FrequencyMaximum), nameof(RainbowSpeedMinimum),
            nameof(RainbowSpeedMaximum), nameof(LifetimeMaximum)
        }) OnPropertyChanged(property);
    }

    private void NotifyEffectControls()
    {
        foreach (var property in new[]
        {
            nameof(DirectionChoices), nameof(DirectionChoice), nameof(DirectionLabel), nameof(DirectionHelp),
            nameof(ReactionTargetChoices), nameof(ReactionTargetChoice), nameof(SpeedDisplay), nameof(ThicknessLabel),
            nameof(ThicknessHelp), nameof(ThicknessMinimumPercent), nameof(LifetimeLabel), nameof(LifetimeHelp), nameof(LifetimeMinimum),
            nameof(MotionPhaseLabel), nameof(MotionPhaseHelp), nameof(ShowWaveShape), nameof(ShowRadius), nameof(ShowHelixTurns),
            nameof(ShowParticleSpread), nameof(ShowSphereExpansion), nameof(ShowParticleFade), nameof(RadiusPercent),
            nameof(RadiusDisplay), nameof(TrailSeconds), nameof(TrailTimeDisplay)
        }) OnPropertyChanged(property);
    }
}
