using LedCube.App.ViewModels;
using LedCube.App.VisualizerBuilder;
using LedCube.Core.Visualization.Builder;

namespace LedCube.Tests;

public sealed class BuilderDocumentHistoryTests : IDisposable
{
    private readonly DirectoryInfo _scratch = Directory.CreateTempSubdirectory("studio-documents-");
    private readonly JsonVisualizerDefinitionStore _store;
    private readonly VisualizerBuilderViewModel _builder;

    public BuilderDocumentHistoryTests()
    {
        _store = new(Path.Combine(_scratch.FullName, "visualizers"));
        _builder = new(_store);
    }

    public void Dispose() => _scratch.Delete(true);

    [Fact]
    public async Task ContentDeterminesDirtyAndSuccessfulSaveAloneMovesBaseline()
    {
        var layer = _builder.SelectedLayer!;
        var name = layer.Name;
        layer.Name = "changed";
        layer.Name = name;
        _builder.EffectDetailsOpen = true;
        await _builder.InitializeAsync();
        Assert.False(_builder.IsDirty);
        layer.Brightness = .7;
        Assert.True(await _builder.SaveAsCurrentAsync("saved"));
        _builder.Undo();
        Assert.Equal("saved", _builder.Name);
        Assert.True(_builder.IsDirty);
        _builder.Redo();
        Assert.False(_builder.IsDirty);
        _builder.Description = "retain me";
        Assert.False(await _builder.SaveAsCurrentAsync("saved"));
        Assert.True(_builder.IsDirty);
        File.Move(_store.PathForName("saved"), Path.Combine(_scratch.FullName, "moved.json"));
        await _builder.SaveCurrentAsync();
        Assert.True(_builder.IsDirty);
        Assert.False(File.Exists(_store.PathForName("saved")));
    }

    [Fact]
    public void UndoRedoRestoreStructureSelectionAndSettings()
    {
        string Json() => VisualizerDefinitionSerializer.Serialize(_builder.GetDefinitionSnapshot());
        var revisions = new List<string> { Json() };
        void Change(Action action) { action(); revisions.Add(Json()); }
        Change(() => _builder.AddLayerCommand.Execute(null));
        Change(() => _builder.PickerEffect = "Rain");
        Change(() => _builder.SelectedLayer!.Enabled = false);
        Change(() => _builder.MoveLayerUpCommand.Execute(null));
        Change(() => _builder.SelectedLayer!.IntensityPercent = 15);
        Change(() => _builder.RemoveLayerCommand.Execute(null));
        for (int i = revisions.Count - 2; i >= 0; i--)
        {
            _builder.Undo();
            Assert.Equal(revisions[i], Json());
            if (i == 5) Assert.Equal("Editing layer 1 · Rain", _builder.EditingTarget);
        }
        Assert.False(_builder.CanUndo);
        Assert.False(_builder.IsDirty);
        foreach (var expected in revisions.Skip(1)) { _builder.Redo(); Assert.Equal(expected, Json()); }
        _builder.Undo();
        _builder.Description = "a new branch";
        Assert.False(_builder.CanRedo);
        _builder.SelectedPreset = _builder.Presets.First();
        _builder.UsePresetCommand.Execute(null);
        _builder.ContinueDiscardCommand.Execute(null);
        Assert.False(_builder.CanUndo);
        Assert.False(_builder.IsDirty);
    }

    [Fact]
    public void HistoryCoalescesGesturesAndBoundsSeparateEdits()
    {
        _builder.BeginEditGroup();
        _builder.Description = "one";
        _builder.Description = "one edit";
        _builder.EndEditGroup();
        _builder.BeginEditGroup();
        _builder.Description = "two";
        _builder.EndEditGroup();
        _builder.Undo();
        Assert.Equal("one edit", _builder.Description);
        _builder.Undo();
        Assert.Equal("", _builder.Description);
        for (int i = 0; i < 120; i++) _builder.Description = i.ToString();
        for (int i = 0; i < 100; i++) _builder.Undo();
        Assert.False(_builder.CanUndo);
        Assert.Equal("19", _builder.Description);
    }

    [Fact]
    public async Task DeleteIsConfirmedAndKeepsCurrentDocumentRecoverable()
    {
        await _builder.SaveAsCurrentAsync("first");
        await _builder.SaveAsCurrentAsync("second");
        _builder.Description = "in progress";
        var first = _builder.SavedVisualizers.Single(x => x.Name == "first");
        _builder.RequestDelete(first);
        Assert.Contains("first", _builder.DiscardPrompt);
        _builder.CancelDiscardCommand.Execute(null);
        Assert.True(File.Exists(first.Path));
        async Task Confirm(SavedVisualizerInfo saved)
        {
            _builder.RequestDelete(saved);
            _builder.ContinueDiscardCommand.Execute(null);
            for (int i = 0; i < 100 && !_builder.ContinueDiscardCommand.CanExecute(null); i++) await Task.Delay(10);
            Assert.False(File.Exists(saved.Path));
        }
        await Confirm(first);
        Assert.Equal("in progress", _builder.Description);
        await Confirm(Assert.Single(_builder.SavedVisualizers));
        Assert.True(_builder.IsDirty);
        Assert.Empty(_builder.SavedVisualizers);
        _builder.SaveAsRequested += _ => Task.FromResult<string?>(null);
        await _builder.SaveCurrentAsync();
        Assert.False(File.Exists(_store.PathForName("second")));
        Assert.Equal("in progress", _builder.Description);
    }

    [Fact]
    public async Task DeleteRejectsOutsideNestedLinkedReplacedAndUnrelatedFiles()
    {
        await _builder.SaveAsCurrentAsync("fixture");
        var saved = Assert.Single(_builder.SavedVisualizers);
        var outside = Path.Combine(_scratch.FullName, "outside.json");
        File.Copy(saved.Path, outside);
        var nested = Directory.CreateDirectory(Path.Combine(_store.DirectoryPath, "sub")).FullName;
        File.Copy(saved.Path, Path.Combine(nested, "inside.json"));
        foreach (var path in new[] { outside, nested, Path.Combine(nested, "inside.json") })
            await Assert.ThrowsAnyAsync<Exception>(() => _store.DeleteAsync(saved with { Path = path }));
        if (!OperatingSystem.IsWindows())
        {
            var link = Path.Combine(_store.DirectoryPath, "linked.json");
            File.CreateSymbolicLink(link, outside);
            await Assert.ThrowsAnyAsync<Exception>(() => _store.DeleteAsync(saved with { Path = link }));
        }
        await _store.SaveAsAsync(new VisualizerDefinition { Name = "replacement", Layers = [new()] }, "fixture", true);
        await Assert.ThrowsAnyAsync<Exception>(() => _store.DeleteAsync(saved));
        await File.WriteAllTextAsync(saved.Path, "{}");
        await Assert.ThrowsAnyAsync<Exception>(() => _store.DeleteAsync(saved));
        Assert.True(File.Exists(outside));
        Assert.True(File.Exists(saved.Path));
    }
}
