using LedCube.Core.Scene;

namespace LedCube.App.ViewModels;

public sealed record StreamModeOption(string Name, VoxelColor? StaticColor, bool IsLayerSweep = false)
{
    public bool UsesAudio => StaticColor is null && !IsLayerSweep;

    public override string ToString() => Name;
}
