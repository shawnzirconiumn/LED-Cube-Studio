using LedCube.App.ViewModels;
using LedCube.Core.Visualization.Builder;

namespace LedCube.Tests;

public sealed class VisualizerBuilderReactionStrengthSettingsTests
{
    [Theory]
    [InlineData(-10, 0)]
    [InlineData(0, 0)]
    [InlineData(25, .25)]
    [InlineData(100, 1)]
    [InlineData(200, 2)]
    [InlineData(300, 3)]
    [InlineData(350, 3)]
    public void EditorClampsStrengthToTheFullRange(double percent, double strength)
    {
        var layer = new LayerEditorViewModel(new LayerDefinition(), () => { });

        layer.ReactionStrengthPercent = percent;

        Assert.Equal(strength, layer.ToDefinition().Source.ReactionStrength);
        Assert.Equal($"{strength * 100:0}%", layer.ReactionStrengthDisplay);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(.25)]
    [InlineData(1.37)]
    [InlineData(3)]
    public void SchemaTwoPreservesSavedStrengthWithoutSnapping(double strength)
    {
        var definition = new VisualizerDefinition
        {
            SchemaVersion = 2,
            Layers = [new LayerDefinition { Source = new ControlSourceDefinition { ReactionStrength = strength } }]
        };

        var loaded = VisualizerDefinitionSerializer.Deserialize(VisualizerDefinitionSerializer.Serialize(definition));
        var editor = new LayerEditorViewModel(Assert.Single(loaded.Layers), () => { });

        Assert.True(VisualizerDefinitionValidator.Validate(loaded).IsValid);
        Assert.Equal(2, loaded.SchemaVersion);
        Assert.Equal(strength, editor.ToDefinition().Source.ReactionStrength);
    }
}
