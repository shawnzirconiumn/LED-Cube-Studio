namespace LedCube.Core.Scene;

/// <summary>A sparse wiring diagnostic, independent of audio and frame rate.</summary>
public static class RgbLayerSweep
{
    public static TimeSpan LayerDuration { get; } = TimeSpan.FromMilliseconds(500);

    public static void Draw(VoxelScene scene, TimeSpan elapsed)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var z = (int)(Math.Max(0, elapsed.Ticks) / LayerDuration.Ticks % scene.Height);
        scene.Clear();
        scene[0, 0, z] = VoxelColor.Red;
        if (scene.Width > 1)
            scene[scene.Width - 1, 0, z] = VoxelColor.Green;
        if (scene.Depth > 1)
            scene[0, scene.Depth - 1, z] = VoxelColor.Blue;
    }
}
