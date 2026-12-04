using LedCube.App.ViewModels;
using LedCube.App.VisualizerBuilder;
using LedCube.Core.Audio;
using LedCube.Core.Devices;
using LedCube.Core.Scene;
using LedCube.Core.Visualization;
using LedCube.Core.Visualization.Builder;

namespace LedCube.Tests;

public sealed class VisualizerBuilderBandLayoutTests
{
    [Fact]
    public void ChangingLayoutAndBandUpdatesTheRunningPreview()
    {
        var builder = new VisualizerBuilderViewModel();
        var layer = builder.SelectedLayer!;
        layer.SourceChoice = "Frequency Band";
        CustomVisualizerRuntime? preview = null;
        builder.PreviewRequested += runtime => preview = runtime;
        builder.TryNowCommand.Execute(null);
        Assert.NotNull(preview);

        var scene = new VoxelScene(1, 1, 1);
        var frame = new VisualizationFrame(TimeSpan.Zero, TimeSpan.Zero, 0, DeviceCapabilities.Rgb);
        var audio = AudioAnalysisSnapshot.Silence with
        {
            BuilderSpectrum = [.02],
            BuilderThreeBandSpectrum = [.10, .20, .40]
        };

        preview.Render(scene, audio, frame);
        var eightBand = scene[0, 0, 0].B;
        layer.BandLayoutChoice = "3 Bands";
        preview.Render(scene, audio, frame);
        var bass = scene[0, 0, 0].B;
        layer.FrequencyBandChoice = "Treble (3.2–12.8 kHz)";
        preview.Render(scene, audio, frame);

        Assert.True(eightBand < bass && bass < scene[0, 0, 0].B);
    }

    [Fact]
    public void SwitchingLayoutsKeepsEachLayoutsSelectedBand()
    {
        var definition = new LayerDefinition { Source = new ControlSourceDefinition { Kind = ControlSourceKind.AudioBand } };
        var layer = new LayerEditorViewModel(definition, () => { });
        Assert.Equal("8 Bands", layer.BandLayoutChoice);
        Assert.Equal(8, layer.FrequencyBandChoices.Count);
        layer.FrequencyBandChoice = "Air (6.4–12.8 kHz)";

        var changed = new List<string?>();
        layer.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        layer.BandLayoutChoice = "3 Bands";
        Assert.Contains(nameof(LayerEditorViewModel.FrequencyBandChoices), changed);
        Assert.Contains(nameof(LayerEditorViewModel.FrequencyBandChoice), changed);
        Assert.Equal(["Bass (50–200 Hz)", "Midrange (200 Hz–3.2 kHz)", "Treble (3.2–12.8 kHz)"], layer.FrequencyBandChoices);
        layer.FrequencyBandChoice = "Treble (3.2–12.8 kHz)";
        Assert.EndsWith("Frequency Band (Treble)", layer.Summary, StringComparison.Ordinal);

        layer.FrequencyBandChoice = null!;
        layer.FrequencyBandChoice = "Air (6.4–12.8 kHz)";
        Assert.Equal("Treble (3.2–12.8 kHz)", layer.FrequencyBandChoice);

        layer.BandLayoutChoice = "8 Bands";
        Assert.Equal("Air (6.4–12.8 kHz)", layer.FrequencyBandChoice);
        layer.BandLayoutChoice = "3 Bands";
        Assert.Equal("Treble (3.2–12.8 kHz)", layer.FrequencyBandChoice);
    }

    [Fact]
    public async Task SaveAndOpenPreserveBothSelectionsAndTheActiveLayoutPerLayer()
    {
        var directory = Directory.CreateTempSubdirectory("ledcube-band-layouts-");
        try
        {
            var store = new JsonVisualizerDefinitionStore(directory.FullName);
            var builder = new VisualizerBuilderViewModel(store);
            var volume = builder.SelectedLayer!;
            volume.SourceChoice = "Frequency Band";
            volume.FrequencyBandChoice = "Brilliance (3.2–6.4 kHz)";
            volume.BandLayoutChoice = "3 Bands";
            volume.FrequencyBandChoice = "Midrange (200 Hz–3.2 kHz)";

            builder.EffectToAdd = "Wave";
            builder.AddLayerCommand.Execute(null);
            var wave = builder.SelectedLayer!;
            wave.SourceChoice = "Frequency Band";
            wave.FrequencyBandChoice = "Sub Bass (50–100 Hz)";

            Assert.True(await builder.SaveAsCurrentAsync("Band Layout Test"));
            var reopened = new VisualizerBuilderViewModel(store);
            await reopened.InitializeAsync();
            Assert.Single(reopened.SavedVisualizers);
            await ExecuteAsync(reopened.OpenCommand);

            var loadedVolume = reopened.Layers[0];
            Assert.Equal("3 Bands", loadedVolume.BandLayoutChoice);
            Assert.Equal("Midrange (200 Hz–3.2 kHz)", loadedVolume.FrequencyBandChoice);
            var loadedWave = reopened.Layers[1];
            Assert.Equal("8 Bands", loadedWave.BandLayoutChoice);
            Assert.Equal("Sub Bass (50–100 Hz)", loadedWave.FrequencyBandChoice);
            loadedVolume.BandLayoutChoice = "8 Bands";
            Assert.Equal("Brilliance (3.2–6.4 kHz)", loadedVolume.FrequencyBandChoice);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void LegacyJsonUsesTheSameEightBandSelection(int schemaVersion)
    {
        var json = $$"""
        {
          "schemaVersion": {{schemaVersion}},
          "layers": [ { "source": { "kind": "audioBand", "band": 7 } } ]
        }
        """;

        var definition = VisualizerDefinitionSerializer.Deserialize(json);
        var layer = new LayerEditorViewModel(Assert.Single(definition.Layers), () => { });

        Assert.Equal("8 Bands", layer.BandLayoutChoice);
        Assert.Equal("Air (6.4–12.8 kHz)", layer.FrequencyBandChoice);
    }

    private static async Task ExecuteAsync(AsyncCommand command)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnCanExecuteChanged(object? sender, EventArgs args)
        {
            if (command.CanExecute(null)) completed.TrySetResult();
        }

        command.CanExecuteChanged += OnCanExecuteChanged;
        try
        {
            command.Execute(null);
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            command.CanExecuteChanged -= OnCanExecuteChanged;
        }
    }
}
