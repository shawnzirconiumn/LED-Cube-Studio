using LedCube.App.VisualizerBuilder;
using LedCube.Core.Visualization.Builder;

namespace LedCube.App.ViewModels;

public sealed partial class VisualizerBuilderViewModel
{
    private sealed record Revision(string Json, int Selection);
    private readonly List<Revision> _undo = [];
    private readonly List<Revision> _redo = [];
    private Revision? _current;
    private string? _baseline;
    private bool _restoring, _positionsChanged, _grouping, _groupStarted;
    private long _generation;
    private SavedVisualizerInfo? _pendingDelete;

    public event Action? CloseApproved;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void BeginEditGroup() { _grouping = true; _groupStarted = false; }
    public void EndEditGroup()
    {
        if (_groupStarted && _undo.Count != 0 && _undo[^1].Json == _current?.Json)
            _undo.RemoveAt(_undo.Count - 1);
        _grouping = false;
        _groupStarted = false;
    }

    private Revision Capture() => new(VisualizerDefinitionSerializer.Serialize(BuildDefinition()), Layers.IndexOf(SelectedLayer!));

    private void ResetHistory()
    {
        EndEditGroup();
        _undo.Clear();
        _redo.Clear();
        _current = Capture();
        _positionsChanged = false;
        _baseline = _current.Json;
        IsDirty = false;
    }

    // Save As renames the file and editor together. An undo of an unrelated
    // earlier edit should still refer to the newly named document.
    private static void RenameHistory(List<Revision> revisions, string oldName, string newName)
    {
        for (var i = 0; i < revisions.Count; i++)
        {
            var document = VisualizerDefinitionSerializer.Deserialize(revisions[i].Json);
            if (document.Name != oldName) continue;
            document.Name = newName;
            revisions[i] = revisions[i] with { Json = VisualizerDefinitionSerializer.Serialize(document) };
        }
    }

    private void SavedBaseline(VisualizerDefinition written)
    {
        EndEditGroup();
        _baseline = VisualizerDefinitionSerializer.Serialize(written);
        _current = Capture();
        IsDirty = _current.Json != _baseline;
    }

    private void RecordEdit()
    {
        var next = Capture();
        if (_current is { } prior && prior.Json != next.Json)
        {
            if (!_grouping || !_groupStarted)
            {
                _undo.Add(prior);
                if (_undo.Count > 100) _undo.RemoveAt(0);
            }
            _groupStarted = _grouping;
            _redo.Clear();
        }
        _current = next;
        _positionsChanged = false;
        IsDirty = next.Json != _baseline;
    }

    public void Undo() => Restore(_undo, _redo);
    public void Redo() => Restore(_redo, _undo);

    private void Restore(List<Revision> from, List<Revision> to)
    {
        EndEditGroup();
        if (from.Count == 0 || _current is null) return;
        var target = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(_current);
        ApplyDocument(VisualizerDefinitionSerializer.Deserialize(target.Json), target.Selection);
        _current = target;
        IsDirty = target.Json != _baseline;
    }

    public bool RequestClose()
    {
        if (!IsDirty) return true;
        SetPendingAction(PendingDocumentAction.Close);
        return false;
    }

    public void RequestDelete(SavedVisualizerInfo saved)
    {
        if (!SavedVisualizers.Contains(saved)) return;
        _pendingDelete = saved;
        SetPendingAction(PendingDocumentAction.Delete);
    }

    private async Task DeleteAsync(SavedVisualizerInfo saved)
    {
        try
        {
            await _store.DeleteAsync(saved);
            if (_currentPath == saved.Path)
            {
                _generation++;
                _currentPath = null;
                _baseline = null;
                IsDirty = true;
            }
            await RefreshSavedAsync();
            Status = $"Deleted {saved.Name}.";
        }
        catch (Exception) { Status = $"Could not delete {saved.Name}. The saved file may have changed."; }
    }
}
