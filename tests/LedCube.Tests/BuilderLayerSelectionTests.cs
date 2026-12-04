using LedCube.App.ViewModels;
using LedCube.App.VisualizerBuilder;
using LedCube.Core.Visualization.Builder;

namespace LedCube.Tests;

public sealed class BuilderLayerSelectionTests
{
    [Fact]
    public async Task ReopeningDocumentKeepsInitialEditorAndPreservesLaterEnabledLayers()
    {
        var directory = Directory.CreateTempSubdirectory("studio-builder-test");
        try
        {
            var store = new JsonVisualizerDefinitionStore(directory.FullName);
            var original = new VisualizerDefinition
            {
                Name = "Fixture",
                Layers = [
                    new() { Name = "bass plane", Enabled = false }, new() { Name = "trebble plane" },
                    new() { Name = "beat pulse" }, new() { Name = "Rain 5", Effect = EffectKind.Rain },
                    new() { Name = "Scanner 5", Effect = EffectKind.Scanner }
                ]
            };
            original.Layers[1].Source.Phase = .27;
            var path = await store.SaveAsync(original);
            var builder = new VisualizerBuilderViewModel(store);
            await builder.InitializeAsync();
            var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            builder.OpenCommand.CanExecuteChanged += (_, _) =>
            {
                if (builder.OpenCommand.CanExecute(null)) finished.TrySetResult();
            };
            builder.OpenCommand.Execute(null);
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Same(builder.Layers.First(), builder.SelectedLayer);
            Assert.True(builder.Layers[1].Enabled);
            Assert.Equal(2, builder.Layers[1].Position);
            Assert.Equal(new[] { "bass plane", "trebble plane", "beat pulse", "Rain", "Scanner" },
                builder.Layers.Select(l => l.Name));
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, builder.Layers.Select(l => l.Position));
            builder.SelectedLayer = builder.Layers[3];
            Assert.Equal("Editing layer 4 · Rain", builder.EditingTarget);
            builder.EffectDetailsOpen = true;
            builder.EffectDetailsOpen = false;
            await builder.SaveCurrentAsync();
            var reopened = await store.LoadAsync(path);
            Assert.Equal("Rain 5", reopened.Layers[3].Name);
            Assert.Equal("Scanner 5", reopened.Layers[4].Name);
            Assert.Equal(.27, reopened.Layers[1].Source.Phase);
            Assert.False(reopened.Layers[0].Enabled);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void OnlyUserEnablingAnExistingRowChangesTheEditingTarget()
    {
        var builder = new VisualizerBuilderViewModel();
        var first = builder.SelectedLayer!;
        builder.AddLayerCommand.Execute(null);
        var second = builder.SelectedLayer!;
        first.Name = second.Name = "Duplicate name";
        first.Enabled = false;
        first.Enabled = true;
        builder.LayerToggledByUser(first, false);
        Assert.Same(second, builder.SelectedLayer);
        builder.LayerToggledByUser(first, true);
        Assert.Same(first, builder.SelectedLayer);
        Assert.Equal("Editing layer 1 · Duplicate name", builder.EditingTarget);
        builder.LayerToggledByUser(first, false);
        Assert.Same(first, builder.SelectedLayer);
        builder.LayerToggledByUser(new LayerEditorViewModel(new(), () => {}), true);
        Assert.Same(first, builder.SelectedLayer);
    }

    [Fact]
    public void PickerEditsOrAddsAndPositionsFollowListOrder()
    {
        var builder = new VisualizerBuilderViewModel();
        var first = builder.SelectedLayer!;
        first.Name = "bass plane";
        first.Brightness = .42;
        builder.PickerEffect = "Plane";
        builder.EffectToAdd = "Scanner";
        Assert.Single(builder.Layers);
        Assert.Equal("Plane", builder.PickerEffect);
        Assert.Equal(.42, first.Brightness);
        builder.AddLayerCommand.Execute(null);
        var second = builder.SelectedLayer!;
        Assert.Equal("Scanner", second.Name);
        builder.MoveLayerUpCommand.Execute(null);
        Assert.Equal("Editing layer 1 · Scanner", builder.EditingTarget);
        Assert.Equal(2, first.Position);
        builder.RemoveLayerCommand.Execute(null);
        Assert.Equal("Editing layer 1 · bass plane", builder.EditingTarget);
        Assert.Equal("Plane", builder.PickerEffect);
        first.Name = "Plane 7";
        var reopened = new LayerEditorViewModel(first.ToDefinition(), () => {});
        reopened.EffectChoice = "Rain";
        Assert.Equal("Plane 7", reopened.Name);
    }

    [Fact]
    public void HiddenAdjustmentsSurviveEditingUntilExplicitlyReset()
    {
        var definition = new LayerDefinition { Effect = EffectKind.Particles };
        definition.Source.Phase = .2;
        definition.Timing.Phase = .3;
        definition.Timing.Decay = .7;
        definition.Color.CycleOffset = .4;
        var layer = new LayerEditorViewModel(definition, () => {});
        layer.Name = "Renamed";
        Assert.True(layer.HasSavedAdjustments);
        Assert.Equal(.7, layer.ToDefinition().Timing.Decay);
        Assert.Equal(.4, layer.ToDefinition().Color.CycleOffset);
        Assert.Equal(.2, layer.ToDefinition().Source.Phase);
        Assert.Equal(.3, layer.ToDefinition().Timing.Phase);
        layer.ResetSavedAdjustments.Execute(null);
        Assert.False(layer.HasSavedAdjustments);
        Assert.Equal(.5, layer.ToDefinition().Timing.Decay);
        Assert.Equal("Renamed", layer.Name);
    }
}
