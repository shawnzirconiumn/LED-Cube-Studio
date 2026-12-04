using LedCube.App.ViewModels;
using LedCube.Core.Scene;

namespace LedCube.Tests;

public class RgbLayerSweepTests
{
    [Theory]
    [InlineData(8)]
    [InlineData(32)]
    public void VisitsEveryLayerAndWrapsWithoutLeavingPixelsBehind(int height)
    {
        var scene = new VoxelScene(8, 8, height);
        scene.Clear(VoxelColor.White);
        for (var i = 0; i <= height; i++)
        {
            RgbLayerSweep.Draw(scene, TimeSpan.FromMilliseconds(500 * i));
            var z = i % height;
            Assert.Equal(3, scene.CountLitVoxels());
            Assert.Equal(VoxelColor.Red, scene[0, 0, z]);
            Assert.Equal(VoxelColor.Green, scene[7, 0, z]);
            Assert.Equal(VoxelColor.Blue, scene[0, 7, z]);
        }
    }

    [Fact]
    public void SweepOutputDoesNotRequireAudio()
    {
        Assert.False(new StreamModeOption("RGB layer sweep", null, IsLayerSweep: true).UsesAudio);
        Assert.True(new StreamModeOption("Audio visualizer", null).UsesAudio);
    }
}
