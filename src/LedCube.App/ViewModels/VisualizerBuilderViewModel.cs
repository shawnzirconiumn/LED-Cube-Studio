using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using LedCube.App.VisualizerBuilder;
using LedCube.Core.Visualization.Builder;

namespace LedCube.App.ViewModels;

public enum BuilderMode { Simple, Advanced, Expert }
public sealed record SaveAsDialogRequest(string SuggestedName, bool ConfirmOverwrite);

public sealed partial class VisualizerBuilderViewModel : INotifyPropertyChanged
{
    private enum PendingDocumentAction { None, New, Open, Preset, Close, Delete }

    private readonly JsonVisualizerDefinitionStore _store;
    private string _id = Guid.NewGuid().ToString("N");
    private string _name = "My Visualizer";
    private string _description = string.Empty;
    private string? _currentPath;
    private LayerEditorViewModel? _selectedLayer;
    private SavedVisualizerInfo? _selectedSavedVisualizer;
    private SavedVisualizerInfo? _pendingOpen;
    private VisualizerDefinition? _selectedPreset;
    private VisualizerDefinition? _pendingPreset;
    private BuilderMode _selectedMode;
    private EffectKind _effectToAdd = EffectKind.FullVolume;
    private string _status = "Screen preview uses simulated audio.";
    private string _validationMessage = string.Empty;
    private bool _isDirty;
    private PendingDocumentAction _pendingAction;

    public VisualizerBuilderViewModel(JsonVisualizerDefinitionStore? store = null)
    {
        Layers.CollectionChanged += (_, _) =>
        {
            _positionsChanged = true;
            for (var i = 0; i < Layers.Count; i++) Layers[i].Position = i + 1;
            OnPropertyChanged(nameof(EditingTarget));
            OnPropertyChanged(nameof(HasLayerOverlap));
            NotifyLayerOrderActions();
        };
        _store = store ?? new JsonVisualizerDefinitionStore();
        var starter = CreateLayer(EffectKind.FullVolume);
        starter.Color.Brightness = .5;
        var editor = new LayerEditorViewModel(starter, DefinitionChanged);
        Layers.Add(editor);
        SelectedLayer = editor;
        Runtime = new CustomVisualizerRuntime(BuildDefinition());
        ResetHistory();
        Presets = VisualizerPresets.CreateAll();
        SelectedPreset = Presets[0];
        NewCommand = new RelayCommand(RequestNew);
        AddLayerCommand = new RelayCommand(AddLayer);
        RemoveLayerCommand = new RelayCommand(RemoveLayer);
        MoveLayerUpCommand = new RelayCommand(() => MoveLayer(-1));
        MoveLayerDownCommand = new RelayCommand(() => MoveLayer(1));
        UsePresetCommand = new RelayCommand(RequestUsePreset);
        TryNowCommand = new RelayCommand(StartPreview);
        StopPreviewCommand = new RelayCommand(() => PreviewStopped?.Invoke());
        SaveCommand = new AsyncCommand(SaveCurrentAsync);
        SaveAsCommand = new AsyncCommand(RequestSaveAsAsync);
        OpenCommand = new AsyncCommand(RequestOpenAsync);
        ContinueDiscardCommand = new AsyncCommand(ContinueDiscardAsync);
        CancelDiscardCommand = new RelayCommand(ClearPendingAction);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<CustomVisualizerRuntime>? PreviewRequested;
    public event Action? PreviewStopped;
    public event Func<SaveAsDialogRequest, Task<string?>>? SaveAsRequested;

    public CustomVisualizerRuntime Runtime { get; }
    public ObservableCollection<LayerEditorViewModel> Layers { get; } = [];
    public ObservableCollection<SavedVisualizerInfo> SavedVisualizers { get; } = [];
    public IReadOnlyList<VisualizerDefinition> Presets { get; }
    public IReadOnlyList<string> EffectChoices => BuilderLabels.EffectChoices;
    public IReadOnlyList<string> SourceChoices => BuilderLabels.SourceChoices;
    public IReadOnlyList<string> ColorMappingChoices => BuilderLabels.ColorMappingChoices;
    public IReadOnlyList<string> BlendChoices => BuilderLabels.BlendChoices;
    public IReadOnlyList<string> AxisChoices => BuilderLabels.AxisChoices;
    public IReadOnlyList<string> BandLayoutChoices => BuilderLabels.BandLayoutChoices;
    public RelayCommand NewCommand { get; }
    public RelayCommand AddLayerCommand { get; }
    public RelayCommand RemoveLayerCommand { get; }
    public RelayCommand MoveLayerUpCommand { get; }
    public RelayCommand MoveLayerDownCommand { get; }
    public RelayCommand UsePresetCommand { get; }
    public RelayCommand TryNowCommand { get; }
    public RelayCommand StopPreviewCommand { get; }
    public RelayCommand CancelDiscardCommand { get; }
    public AsyncCommand SaveCommand { get; }
    public AsyncCommand SaveAsCommand { get; }
    public AsyncCommand OpenCommand { get; }
    public AsyncCommand ContinueDiscardCommand { get; }

    public string Name
    {
        get => _name;
        set
        {
            if (!Set(ref _name, value)) return;
            OnPropertyChanged(nameof(DocumentTitle));
            DefinitionChanged();
        }
    }
    public string Description { get => _description; set { if (Set(ref _description, value)) DefinitionChanged(); } }
    public string DocumentTitle => $"{(string.IsNullOrWhiteSpace(Name) ? "Untitled Visualizer" : Name)}{(IsDirty ? " *" : string.Empty)}";
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string ValidationMessage { get => _validationMessage; private set { if (Set(ref _validationMessage, value)) OnPropertyChanged(nameof(HasValidationMessage)); } }
    public bool HasValidationMessage => !string.IsNullOrWhiteSpace(ValidationMessage);
    public bool IsDirty
    {
        get => _isDirty;
        private set
        {
            if (!Set(ref _isDirty, value)) return;
            OnPropertyChanged(nameof(DocumentTitle));
            if (!value && HasPendingDiscard && _pendingAction != PendingDocumentAction.Delete) ClearPendingAction();
        }
    }
    public bool HasPendingDiscard => _pendingAction != PendingDocumentAction.None;
    public string DiscardPrompt => _pendingAction == PendingDocumentAction.Delete
        ? $"Delete the saved visualizer “{_pendingDelete?.Name}”?"
        : "You have unsaved changes. Discard them and continue?";
    public string ConfirmLabel => _pendingAction == PendingDocumentAction.Delete ? "Delete" : "Discard & Continue";
    public LayerEditorViewModel? SelectedLayer
    {
        get => _selectedLayer;
        set
        {
            value?.SetMode(SelectedMode);
            if (!Set(ref _selectedLayer, value)) return;
            OnPropertyChanged(nameof(EditingTarget));
            OnPropertyChanged(nameof(PickerEffect));
            OnPropertyChanged(nameof(HasSelectedLayer));
            NotifyLayerOrderActions();
            if (!_positionsChanged && _current is not null)
                _current = _current with { Selection = Layers.IndexOf(value!) };
        }
    }
    public bool HasSelectedLayer => SelectedLayer is not null;
    private int SelectedLayerIndex => SelectedLayer is { } layer ? Layers.IndexOf(layer) : -1;
    public bool CanMoveLayerUp => SelectedLayerIndex > 0;
    public bool CanMoveLayerDown => SelectedLayerIndex is var index && index >= 0 && index < Layers.Count - 1;

    private void NotifyLayerOrderActions()
    {
        OnPropertyChanged(nameof(CanMoveLayerUp));
        OnPropertyChanged(nameof(CanMoveLayerDown));
    }

    public string? PickerEffect
    {
        get => SelectedLayer?.EffectChoice;
        set
        {
            if (value is null || !EffectChoices.Contains(value)) return;
            if (SelectedLayer is { } layer) layer.EffectChoice = value;
        }
    }

    public string EditingTarget => SelectedLayer is { } layer
        ? $"Editing layer {layer.Position} · {layer.Name}"
        : "Select a layer";
    public bool HasLayerOverlap => Layers.Count > 1;

    public void LayerToggledByUser(LayerEditorViewModel layer, bool enabled)
    {
        if (!Layers.Contains(layer)) return;
        layer.Enabled = enabled;
        if (enabled) SelectedLayer = layer;
    }

    public bool EffectDetailsOpen
    {
        get => ShowAdvancedControls;
        set => SelectedMode = value ? BuilderMode.Advanced : BuilderMode.Simple;
    }

    public SavedVisualizerInfo? SelectedSavedVisualizer { get => _selectedSavedVisualizer; set => Set(ref _selectedSavedVisualizer, value); }
    public VisualizerDefinition? SelectedPreset { get => _selectedPreset; set => Set(ref _selectedPreset, value); }

    public string EffectToAdd
    {
        get => BuilderLabels.Effect(_effectToAdd);
        set
        {
            var parsed = BuilderLabels.ParseEffect(value);
            if (_effectToAdd == parsed) return;
            _effectToAdd = parsed;
            OnPropertyChanged();
        }
    }

    public BuilderMode SelectedMode
    {
        get => _selectedMode;
        set
        {
            if (!Set(ref _selectedMode, value)) return;
            SelectedLayer?.SetMode(value);
            OnPropertyChanged(nameof(ShowAdvancedControls));
            OnPropertyChanged(nameof(ShowExpertControls));
            OnPropertyChanged(nameof(EffectDetailsOpen));
        }
    }

    public bool ShowAdvancedControls => SelectedMode is BuilderMode.Advanced or BuilderMode.Expert;
    public bool ShowExpertControls => SelectedMode == BuilderMode.Expert;
    public string StorageLocation => _store.DirectoryPath;

    public Task InitializeAsync() => RefreshSavedAsync();

    public VisualizerDefinition GetDefinitionSnapshot() => BuildDefinition();

    public Task SaveCurrentAsync() => _currentPath is null ? RequestSaveAsAsync() : SaveAsync();

    public async Task<bool> SaveAsCurrentAsync(string name, bool overwrite = false)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (!UpdateRuntime()) return false;
        var document = BuildDefinition();
        var generation = _generation;
        var oldName = Name;
        document.Name = name.Trim();
        try
        {
            var path = await _store.SaveAsAsync(document, document.Name, overwrite).ConfigureAwait(true);
            if (generation != _generation) return true;
            _currentPath = path;
            if (Name == oldName && oldName != document.Name)
            {
                RenameHistory(_undo, oldName, document.Name);
                RenameHistory(_redo, oldName, document.Name);
                _name = document.Name;
                OnPropertyChanged(nameof(Name));
                OnPropertyChanged(nameof(DocumentTitle));
                UpdateRuntime();
            }
            SavedBaseline(document);
            await RefreshSavedAsync().ConfigureAwait(true);
            Status = $"Saved {Path.GetFileName(_currentPath)}.";
            return true;
        }
        catch (VisualizerFileExistsException)
        {
            Status = "A saved visualizer with that name already exists. Confirm overwrite or choose another name.";
            return false;
        }
        catch (Exception)
        {
            Status = "Could not save this visualizer. Check the storage location and try again.";
            return false;
        }
    }

    private void RequestNew()
    {
        if (IsDirty) { SetPendingAction(PendingDocumentAction.New); return; }
        NewCore();
    }

    private void NewCore()
    {
        Load(new VisualizerDefinition { Name = "My Visualizer", Layers = [CreateLayer(_effectToAdd)] }, null);
        Status = "New visualizer ready.";
    }

    private void AddLayer()
    {
        var definition = CreateLayer(_effectToAdd);
        var editor = new LayerEditorViewModel(definition, DefinitionChanged);
        Layers.Add(editor);
        SelectedLayer = editor;
        DefinitionChanged();
        Status = $"Added {BuilderLabels.Effect(_effectToAdd)}. It is ready to preview.";
    }

    private static LayerDefinition CreateLayer(EffectKind effect)
    {
        var layer = new LayerDefinition
        {
            Name = BuilderLabels.Effect(effect), Effect = effect,
            Source = new ControlSourceDefinition { Kind = ControlSourceKind.Constant, Constant = 1 },
            Color = new ColorMappingDefinition
            {
                Primary = new RgbColorDefinition(0, 180, 255), Secondary = new RgbColorDefinition(255, 0, 180),
                AudioDrivenIntensity = false
            }
        };
        switch (effect)
        {
            case EffectKind.Plane:
                layer.Spatial.Thickness = .2; layer.Timing.Speed = .25; break;
            case EffectKind.SpectrumColumns:
                layer.Color.Kind = ColorMappingKind.Gradient;
                layer.Color.Primary = new RgbColorDefinition(0, 255, 80);
                layer.Color.Secondary = new RgbColorDefinition(255, 40, 0); break;
            case EffectKind.Pulse:
                layer.Source.Kind = ControlSourceKind.Oscillator; layer.Source.Frequency = .5;
                layer.Spatial.Thickness = .2; layer.Timing.Decay = .35;
                layer.Color.Kind = ColorMappingKind.Gradient; break;
            case EffectKind.Rain:
                layer.Spatial.Direction = -1; layer.Spatial.Density = .35;
                layer.Timing.Speed = .75; layer.Timing.Lifetime = .35;
                layer.Color.Kind = ColorMappingKind.Gradient; break;
            case EffectKind.Wave:
                layer.Wave = new WaveParameters();
                layer.Timing.Speed = .5;
                layer.Color.Kind = ColorMappingKind.Gradient;
                break;
            case EffectKind.Helix:
                layer.Helix = new HelixParameters();
                layer.Timing.Speed = .35;
                layer.Color.Kind = ColorMappingKind.Gradient;
                break;
            case EffectKind.Particles:
                layer.Particles = new ParticleParameters();
                layer.Spatial.Density = .2;
                layer.Timing.Speed = .6;
                layer.Timing.Decay = .5;
                layer.Color.Kind = ColorMappingKind.Gradient;
                break;
            case EffectKind.Sphere:
                layer.Sphere = new SphereParameters();
                layer.Timing.Speed = .45;
                break;
            case EffectKind.Scanner:
                layer.Scanner = new ScannerParameters();
                layer.Timing.Speed = .7;
                layer.Color.AudioDrivenIntensity = true;
                break;
        }
        return layer;
    }

    private void RemoveLayer()
    {
        if (SelectedLayer is null) return;
        var index = Layers.IndexOf(SelectedLayer);
        Layers.Remove(SelectedLayer);
        SelectedLayer = Layers.Count == 0 ? null : Layers[Math.Clamp(index, 0, Layers.Count - 1)];
        DefinitionChanged();
    }

    private void MoveLayer(int offset)
    {
        if (SelectedLayer is not { } layer) return;
        var oldIndex = Layers.IndexOf(layer);
        var newIndex = oldIndex + offset;
        if (oldIndex < 0 || newIndex < 0 || newIndex >= Layers.Count) return;
        Layers.Move(oldIndex, newIndex);
        SelectedLayer = layer;
        DefinitionChanged();
    }

    private void RequestUsePreset()
    {
        if (SelectedPreset is null) return;
        if (IsDirty) { _pendingPreset = SelectedPreset; SetPendingAction(PendingDocumentAction.Preset); return; }
        UsePresetCore(SelectedPreset);
    }

    private void UsePresetCore(VisualizerDefinition preset)
    {
        var copy = VisualizerDefinitionSerializer.Deserialize(VisualizerDefinitionSerializer.Serialize(preset));
        copy.Id = Guid.NewGuid().ToString("N");
        Load(copy, null);
        Status = $"Loaded example: {copy.Name}. Customize it, preview it, then save.";
    }

    private void StartPreview()
    {
        if (!UpdateRuntime()) return;
        PreviewRequested?.Invoke(Runtime);
    }

    private async Task RequestSaveAsAsync()
    {
        var handler = SaveAsRequested;
        var name = handler is null ? Name : await handler(new SaveAsDialogRequest(Name, false)).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(name)) return;
        if (await SaveAsCurrentAsync(name).ConfigureAwait(true)) return;
        if (!File.Exists(_store.PathForName(name))) return;
        var confirmed = handler is null ? null : await handler(new SaveAsDialogRequest(name, true)).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(confirmed))
            await SaveAsCurrentAsync(confirmed, true).ConfigureAwait(true);
    }

    private async Task SaveAsync()
    {
        if (!UpdateRuntime() || _currentPath is null) return;
        try
        {
            var generation = _generation;
            var document = BuildDefinition();
            await _store.SaveAsync(document, _currentPath).ConfigureAwait(true);
            if (generation != _generation) return;
            SavedBaseline(document);
            await RefreshSavedAsync().ConfigureAwait(true);
            Status = $"Saved {Path.GetFileName(_currentPath)}.";
        }
        catch (Exception) { Status = "Could not save this visualizer. Check the storage location and try again."; }
    }

    // Studio plays the saved snapshot without opening it in (or resetting) Builder.
    internal async Task<VisualizerDefinition> ReadSavedForPlaybackAsync(SavedVisualizerInfo saved)
    {
        if (!SavedVisualizers.Contains(saved))
            throw new VisualizerDefinitionException("That saved visualizer is no longer listed.");
        var definition = await _store.LoadAsync(saved.Path).ConfigureAwait(false);
        if (definition.Id != saved.Id || definition.Name != saved.Name)
            throw new VisualizerDefinitionException("That saved visualizer has changed.");
        return definition;
    }

    private Task RequestOpenAsync()
    {
        if (SelectedSavedVisualizer is null) { Status = "Choose a saved visualizer to open."; return Task.CompletedTask; }
        if (IsDirty) { _pendingOpen = SelectedSavedVisualizer; SetPendingAction(PendingDocumentAction.Open); return Task.CompletedTask; }
        return OpenCoreAsync(SelectedSavedVisualizer);
    }

    private async Task OpenCoreAsync(SavedVisualizerInfo saved)
    {
        try
        {
            var generation = _generation;
            var beforeOpen = _current?.Json;
            var definition = await _store.LoadAsync(saved.Path).ConfigureAwait(true);
            if (generation != _generation) return;
            if (IsDirty && _current?.Json != beforeOpen)
            {
                _pendingOpen = saved;
                SetPendingAction(PendingDocumentAction.Open);
                return;
            }
            Load(definition, saved.Path);
            Status = $"Opened {definition.Name}.";
        }
        catch (Exception) { Status = "Could not open this visualizer. The file may be invalid or unsupported."; }
    }

    private async Task ContinueDiscardAsync()
    {
        var action = _pendingAction; var saved = _pendingOpen; var preset = _pendingPreset; var deletion = _pendingDelete;
        ClearPendingAction();
        switch (action)
        {
            case PendingDocumentAction.Close: CloseApproved?.Invoke(); break;
            case PendingDocumentAction.Delete when deletion is not null: await DeleteAsync(deletion); break;
            case PendingDocumentAction.New: NewCore(); break;
            case PendingDocumentAction.Open when saved is not null: await OpenCoreAsync(saved).ConfigureAwait(true); break;
            case PendingDocumentAction.Preset when preset is not null: UsePresetCore(preset); break;
        }
    }

    private void SetPendingAction(PendingDocumentAction action)
    {
        _pendingAction = action;
        OnPropertyChanged(nameof(HasPendingDiscard));
        OnPropertyChanged(nameof(DiscardPrompt));
        OnPropertyChanged(nameof(ConfirmLabel));

    }

    private void ClearPendingAction()
    {
        _pendingAction = PendingDocumentAction.None; _pendingOpen = null; _pendingPreset = null; _pendingDelete = null;
        OnPropertyChanged(nameof(HasPendingDiscard));
        OnPropertyChanged(nameof(DiscardPrompt));
        OnPropertyChanged(nameof(ConfirmLabel));
    }

    private async Task RefreshSavedAsync()
    {
        var saved = await _store.ListAsync().ConfigureAwait(true);
        SavedVisualizers.Clear();
        foreach (var item in saved) SavedVisualizers.Add(item);
        SelectedSavedVisualizer = SavedVisualizers.FirstOrDefault(item => item.Path == _currentPath)
                                  ?? SavedVisualizers.FirstOrDefault();
    }

    private void Load(VisualizerDefinition definition, string? path)
    {
        ClearPendingAction();
        _generation++;
        _currentPath = path;
        ApplyDocument(definition, 0);
        ResetHistory();
    }

    private void ApplyDocument(VisualizerDefinition definition, int selection)
    {
        _restoring = true;
        try
        {
            _id = definition.Id; _name = definition.Name; _description = definition.Description;
            OnPropertyChanged(nameof(Name)); OnPropertyChanged(nameof(Description));
            Layers.Clear();
            foreach (var layer in definition.Layers) Layers.Add(new LayerEditorViewModel(layer, DefinitionChanged));
            SelectedLayer = Layers.Count == 0 ? null : Layers[Math.Clamp(selection, 0, Layers.Count - 1)];
            UpdateRuntime();
        }
        finally { _restoring = false; _positionsChanged = false; }
        OnPropertyChanged(nameof(DocumentTitle));
    }

    private VisualizerDefinition BuildDefinition() => new()
    {
        SchemaVersion = VisualizerDefinition.CurrentSchemaVersion, Id = _id, Name = Name, Description = Description,
        Layers = Layers.Select(layer => layer.ToDefinition()).ToList()
    };

    private void DefinitionChanged()
    {
        OnPropertyChanged(nameof(PickerEffect));
        OnPropertyChanged(nameof(EditingTarget));
        if (_restoring) return;
        RecordEdit();
        UpdateRuntime();
    }

    private bool UpdateRuntime()
    {
        var definition = BuildDefinition();
        var validation = VisualizerDefinitionValidator.Validate(definition);
        if (!validation.IsValid) { ValidationMessage = FriendlyValidation(validation.Errors[0]); return false; }
        if (!Runtime.TryUpdate(definition))
        {
            ValidationMessage = "This visualizer is temporarily incomplete. Fix the highlighted values to preview it.";
            return false;
        }
        ValidationMessage = string.Empty;
        return true;
    }

    private static string FriendlyValidation(string error)
    {
        if (error.Contains("name is required", StringComparison.OrdinalIgnoreCase)) return "Enter a visualizer name.";
        if (error.Contains("needs a name", StringComparison.OrdinalIgnoreCase)) return "Give the selected layer a name.";
        if (error.Contains("band", StringComparison.OrdinalIgnoreCase)) return "Choose one of the eight frequency bands.";
        if (error.Contains("lifetime", StringComparison.OrdinalIgnoreCase)) return "Lifetime must be greater than zero.";
        if (error.Contains("thickness", StringComparison.OrdinalIgnoreCase)) return "Thickness must be greater than zero.";
        if (error.Contains("brightness", StringComparison.OrdinalIgnoreCase)) return "Intensity must be between 0% and 100%.";
        return "Check the selected layer's values.";
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value; OnPropertyChanged(propertyName); return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed partial class LayerEditorViewModel : INotifyPropertyChanged
{
    private readonly Action _changed;
    private readonly LayerDefinition _definition;
    private string _colorValidationMessage = string.Empty;
    private bool _nameIsAutomatic;
    private readonly string _initialRawName;
    private readonly bool _initialCustomName;
    private readonly EffectKind _initialEffect;

    public LayerEditorViewModel(LayerDefinition definition, Action changed)
    {
        (_definition, _changed) = (definition, changed);
        (_initialRawName, _initialCustomName, _initialEffect) = (definition.Name, definition.HasCustomName, definition.Effect);
        _nameIsAutomatic = !definition.HasCustomName && IsAutomaticName(definition.Name, definition.Effect);
        ResetSavedAdjustments = new RelayCommand(() =>
        {
            SourcePhase = 0;
            Phase = 0;
            RainbowOffset = 0;
            Offset = 0;
            if (Effect == EffectKind.Particles) Decay = .5;
        });
    }
    public event PropertyChangedEventHandler? PropertyChanged;

    public RelayCommand ResetSavedAdjustments { get; }
    public string SavedAdjustments
    {
        get
        {
            var values = new List<string>();
            if (SourcePhase != 0) values.Add($"cycle offset {SourcePhase:P0}");
            if (Phase != 0) values.Add($"motion offset {Phase:P0}");
            if (RainbowOffset != 0) values.Add($"rainbow offset {RainbowOffset:P0}");
            if (Offset != 0) values.Add($"start position {Offset:P0}");
            if (Effect == EffectKind.Particles && Decay != .5) values.Add($"particle fade {Decay:P0}");
            return string.Join(", ", values);
        }
    }
    public bool HasSavedAdjustments => SavedAdjustments.Length > 0;

    public string Name
    {
        get => _nameIsAutomatic ? BuilderLabels.Effect(Effect) : _definition.Name;
        set
        {
            if (Name == value) return;
            var initialAutomatic = !_initialCustomName && IsAutomaticName(_initialRawName, _initialEffect);
            var restoresName = Effect == _initialEffect && value ==
                (initialAutomatic ? BuilderLabels.Effect(Effect) : _initialRawName);
            _definition.Name = restoresName ? _initialRawName : value;
            _definition.HasCustomName = !restoresName || _initialCustomName;
            _nameIsAutomatic = restoresName && initialAutomatic;
            OnPropertyChanged();
            _changed();
        }
    }
    private int _position;
    public int Position
    {
        get => _position;
        internal set { if (_position != value) { _position = value; OnPropertyChanged(); } }
    }

    public bool Enabled { get => _definition.Enabled; set => Set(_definition.Enabled, value, v => _definition.Enabled = v); }
    public EffectKind Effect
    {
        get => _definition.Effect;
        set
        {
            if (_definition.Effect == value) return;
            _definition.Effect = value;
            // Converting an effect can narrow the valid range of shared fields.
            var minimumThickness = ThicknessMinimumPercent / 100;
            if (_definition.Spatial.Thickness < minimumThickness)
            {
                _definition.Spatial.Thickness = minimumThickness;
                OnPropertyChanged(nameof(Thickness));
                OnPropertyChanged(nameof(ThicknessPercent));
                OnPropertyChanged(nameof(ThicknessDisplay));
            }
            if (IsNewEffect && Math.Abs(Phase) > 1)
            {
                _definition.Timing.Phase %= 1;
                OnPropertyChanged(nameof(Phase));
                OnPropertyChanged(nameof(MotionPhasePercent));
            }
            if (_nameIsAutomatic)
            {
                _definition.Name = BuilderLabels.Effect(value);
                OnPropertyChanged(nameof(Name));
            }
            OnPropertyChanged();
            NotifyPresentation();
            _changed();
        }
    }
    public ControlSourceKind SourceKind { get => _definition.Source.Kind; set { Set(_definition.Source.Kind, value, v => _definition.Source.Kind = v); NotifyPresentation(); } }
    public double Constant { get => _definition.Source.Constant; set => Set(_definition.Source.Constant, value, v => _definition.Source.Constant = v); }
    public FrequencyBandLayout BandLayout
    {
        get => _definition.Source.BandLayout;
        set
        {
            if (!Set(_definition.Source.BandLayout, value, v => _definition.Source.BandLayout = v)) return;
            OnPropertyChanged(nameof(BandLayoutChoice));
            OnPropertyChanged(nameof(FrequencyBandChoices));
            OnPropertyChanged(nameof(FrequencyBandChoice));
            OnPropertyChanged(nameof(Summary));
        }
    }
    public int Band
    {
        get => _definition.Source.Band;
        set
        {
            var clamped = Math.Clamp(value, 0, BuilderLabels.EightBandChoices.Count - 1);
            if (!Set(_definition.Source.Band, clamped, v => _definition.Source.Band = v)) return;
            OnPropertyChanged(nameof(FrequencyBandChoice));
            OnPropertyChanged(nameof(Summary));
        }
    }
    public int ThreeBand
    {
        get => _definition.Source.ThreeBand;
        set
        {
            var clamped = Math.Clamp(value, 0, BuilderLabels.ThreeBandChoices.Count - 1);
            if (!Set(_definition.Source.ThreeBand, clamped, v => _definition.Source.ThreeBand = v)) return;
            OnPropertyChanged(nameof(FrequencyBandChoice));
            OnPropertyChanged(nameof(Summary));
        }
    }
    public double Frequency
    {
        get => _definition.Source.Frequency;
        set
        {
            if (!Set(_definition.Source.Frequency, value, v => _definition.Source.Frequency = v)) return;
            OnPropertyChanged(nameof(AutoPulseDisplay));
            OnPropertyChanged(nameof(FrequencyMaximum));
        }
    }
    public double ReactionStrength { get => _definition.Source.ReactionStrength; set { Set(_definition.Source.ReactionStrength, value, v => _definition.Source.ReactionStrength = v); OnPropertyChanged(nameof(ReactionStrengthPercent)); OnPropertyChanged(nameof(ReactionStrengthDisplay)); } }
    public double SourcePhase { get => _definition.Source.Phase; set => Set(_definition.Source.Phase, value, v => _definition.Source.Phase = v); }
    public Axis Axis { get => _definition.Spatial.Axis; set => Set(_definition.Spatial.Axis, value, v => _definition.Spatial.Axis = v); }
    public int Direction
    {
        get => _definition.Spatial.Direction;
        set
        {
            if (Set(_definition.Spatial.Direction, value, v => _definition.Spatial.Direction = v))
                OnPropertyChanged(nameof(DirectionChoice));
        }
    }
    public double Offset { get => _definition.Spatial.Offset; set { Set(_definition.Spatial.Offset, value, v => _definition.Spatial.Offset = v); OnPropertyChanged(nameof(OffsetPercent)); OnPropertyChanged(nameof(OffsetDisplay)); } }
    public double Thickness { get => _definition.Spatial.Thickness; set { Set(_definition.Spatial.Thickness, value, v => _definition.Spatial.Thickness = v); OnPropertyChanged(nameof(ThicknessPercent)); OnPropertyChanged(nameof(ThicknessDisplay)); } }
    public double Density { get => _definition.Spatial.Density; set { Set(_definition.Spatial.Density, value, v => _definition.Spatial.Density = v); OnPropertyChanged(nameof(DensityPercent)); OnPropertyChanged(nameof(DensityDisplay)); } }
    public double Speed
    {
        get => _definition.Timing.Speed;
        set
        {
            if (!Set(_definition.Timing.Speed, value, v => _definition.Timing.Speed = v)) return;
            OnPropertyChanged(nameof(SpeedDisplay));
            OnPropertyChanged(nameof(SpeedMaximum));
        }
    }
    public double Phase
    {
        get => _definition.Timing.Phase;
        set
        {
            if (Set(_definition.Timing.Phase, value, v => _definition.Timing.Phase = v))
                OnPropertyChanged(nameof(MotionPhasePercent));
        }
    }
    public double Decay
    {
        get => _definition.Timing.Decay;
        set
        {
            if (!Set(_definition.Timing.Decay, value, v => _definition.Timing.Decay = v)) return;
            OnPropertyChanged(nameof(FadeSeconds));
            OnPropertyChanged(nameof(FadeTimeDisplay));
            OnPropertyChanged(nameof(ParticleFadePercent));
            OnPropertyChanged(nameof(ParticleFadeDisplay));
        }
    }
    public double Lifetime
    {
        get => _definition.Timing.Lifetime;
        set
        {
            if (!Set(_definition.Timing.Lifetime, value, v => _definition.Timing.Lifetime = v)) return;
            OnPropertyChanged(nameof(LifetimeDisplay));
            OnPropertyChanged(nameof(LifetimeMinimum));
            OnPropertyChanged(nameof(LifetimeMaximum));
        }
    }
    public ColorMappingKind ColorMapping { get => _definition.Color.Kind; set { Set(_definition.Color.Kind, value, v => _definition.Color.Kind = v); NotifyPresentation(); } }
    public bool AudioDrivenIntensity
    {
        get => _definition.Color.AudioDrivenIntensity;
        set
        {
            if (Set(_definition.Color.AudioDrivenIntensity, value, v => _definition.Color.AudioDrivenIntensity = v))
                NotifyPresentation();
        }
    }
    public double Brightness { get => _definition.Color.Brightness; set { Set(_definition.Color.Brightness, value, v => _definition.Color.Brightness = v); OnPropertyChanged(nameof(IntensityPercent)); OnPropertyChanged(nameof(IntensityDisplay)); } }
    public double RainbowOffset { get => _definition.Color.CycleOffset; set { Set(_definition.Color.CycleOffset, value, v => _definition.Color.CycleOffset = v); OnPropertyChanged(nameof(RainbowOffsetPercent)); OnPropertyChanged(nameof(RainbowOffsetDisplay)); } }
    public double RainbowSpeed
    {
        get => _definition.Color.CycleSpeed;
        set
        {
            if (!Set(_definition.Color.CycleSpeed, value, v => _definition.Color.CycleSpeed = v)) return;
            OnPropertyChanged(nameof(RainbowSpeedDisplay));
            OnPropertyChanged(nameof(RainbowSpeedMinimum));
            OnPropertyChanged(nameof(RainbowSpeedMaximum));
        }
    }
    public BlendMode Blend { get => _definition.Blend; set { Set(_definition.Blend, value, v => _definition.Blend = v); OnPropertyChanged(nameof(BlendHelp)); } }

    public string EffectChoice { get => BuilderLabels.Effect(Effect); set => Effect = BuilderLabels.ParseEffect(value); }
    public string SourceChoice { get => BuilderLabels.Source(SourceKind); set => SourceKind = BuilderLabels.ParseSource(value); }
    public string ColorMappingChoice { get => BuilderLabels.ColorMapping(ColorMapping); set => ColorMapping = BuilderLabels.ParseColorMapping(value); }
    public string BlendChoice { get => BuilderLabels.Blend(Blend); set => Blend = BuilderLabels.ParseBlend(value); }
    public string AxisChoice { get => BuilderLabels.Axis(Axis); set => Axis = BuilderLabels.ParseAxis(value); }
    public string DirectionChoice
    {
        get => DirectionChoices[Direction < 0 ? 1 : 0];
        set
        {
            if (value == DirectionChoices[0]) Direction = 1;
            else if (value == DirectionChoices[1]) Direction = -1;
        }
    }
    public string BandLayoutChoice
    {
        get => BandLayout == FrequencyBandLayout.ThreeBands ? "3 Bands" : "8 Bands";
        set
        {
            if (value == "3 Bands") BandLayout = FrequencyBandLayout.ThreeBands;
            else if (value == "8 Bands") BandLayout = FrequencyBandLayout.EightBands;
        }
    }
    public IReadOnlyList<string> FrequencyBandChoices => BandLayout == FrequencyBandLayout.ThreeBands
        ? BuilderLabels.ThreeBandChoices : BuilderLabels.EightBandChoices;
    public string FrequencyBandChoice
    {
        get
        {
            var index = BandLayout == FrequencyBandLayout.ThreeBands ? ThreeBand : Band;
            return FrequencyBandChoices[Math.Clamp(index, 0, FrequencyBandChoices.Count - 1)];
        }
        set
        {
            var choices = FrequencyBandChoices;
            for (var index = 0; index < choices.Count; index++)
            {
                if (choices[index] != value) continue;
                if (BandLayout == FrequencyBandLayout.ThreeBands) ThreeBand = index;
                else Band = index;
                return;
            }
        }
    }
    public string Summary => SourceKind == ControlSourceKind.AudioBand
        ? $"{BuilderLabels.Effect(Effect)} — Frequency Band ({BuilderLabels.FrequencyBandShort(FrequencyBandChoice)})"
        : $"{BuilderLabels.Effect(Effect)} — {BuilderLabels.Source(SourceKind)}";
    public string EffectHelp => Effect switch
    {
        EffectKind.FullVolume => "Fills the entire cube with one color or a directional gradient.",
        EffectKind.Plane => "Draws a flat sheet that can travel through the cube.",
        EffectKind.SpectrumColumns => "Draws the eight analyzed frequency bands as columns.",
        EffectKind.Pulse => "Draws an expanding shell whose size follows the selected input.",
        EffectKind.Rain => "Draws falling points with an optional fading trail.",
        EffectKind.Wave => "Moves a sine wave through the cube.",
        EffectKind.Helix => "Rotates a coil around the selected axis.",
        EffectKind.Particles => "Moves points in a range of directions or launches bursts with Beat.",
        EffectKind.Sphere => "Expands and contracts a centered shell.",
        EffectKind.Scanner => "Sweeps a plane back and forth with an optional fading trail.",
        _ => string.Empty
    };
    public string ReactToLabel => Effect == EffectKind.SpectrumColumns ? "Scale live bands" : "React To";
    public string AxisLabel => Effect switch
    {
        EffectKind.FullVolume => "Gradient Direction",
        EffectKind.SpectrumColumns => "Growth Direction",
        EffectKind.Helix => "Helix Axis",
        EffectKind.Particles => "Motion Axis",
        EffectKind.Sphere => "Color Axis",
        _ => "Travel Axis"
    };
    public string SpeedLabel => Effect switch
    {
        EffectKind.Rain => "Fall Speed",
        EffectKind.Helix => "Rotation Speed",
        EffectKind.Particles => "Particle Speed",
        EffectKind.Sphere => "Expansion Speed",
        EffectKind.Scanner => "Sweep Speed",
        _ => "Travel Speed"
    };
    public string SpeedHelp => Effect switch
    {
        EffectKind.Helix => "Rotations per second.",
        EffectKind.Sphere => "Expansion and contraction cycles per second.",
        EffectKind.Particles => "Particle travel in normalized cube lengths per second.",
        _ => "Cube lengths traveled per second."
    };
    public string ReactToHelp
    {
        get
        {
            if (!ReactsToSource)
                return SourceKind == ControlSourceKind.Constant
                    ? "The sweep keeps a steady brightness."
                    : "The sweep keeps a steady brightness. Set Reaction Target to Brightness in More to use this input.";

            var effectHelp = Effect switch
            {
                EffectKind.SpectrumColumns => "The eight frequency bands drive column heights above a lit base. Constant shows the live bands directly. Automatic Pulse scales their heights over time.",
                EffectKind.Pulse => "The selected input controls pulse size.",
                EffectKind.Rain => "The selected input controls how many drops appear.",
                EffectKind.Wave when !AudioDrivenIntensity => "The selected input controls wave amplitude.",
                EffectKind.Helix when !AudioDrivenIntensity => "The selected input controls helix radius.",
                EffectKind.Sphere when !AudioDrivenIntensity => "The selected input controls shell radius.",
                EffectKind.Particles when SourceKind == ControlSourceKind.BeatTrigger => "Detected beats launch particle bursts from the center.",
                EffectKind.Particles => "The selected input controls how many particles appear.",
                _ => "The selected input controls brightness."
            };
            if (Effect == EffectKind.Particles && SourceKind == ControlSourceKind.BeatTrigger) return effectHelp;
            var sourceHelp = SourceKind switch
            {
                ControlSourceKind.OverallLevel => "Music Loudness follows the overall audio level.",
                ControlSourceKind.AudioBand => "Frequency Band follows the selected frequency range.",
                ControlSourceKind.BeatTrigger when IsNewEffect => "Beat continuously modulates this effect with the beat level.",
                ControlSourceKind.BeatTrigger => "Beat follows detected beats and their fade.",
                ControlSourceKind.Oscillator => "Automatic Pulse cycles at the selected rate, even in silence.",
                _ => "Constant supplies a steady, full-strength input."
            };
            return $"{effectHelp} {sourceHelp}";
        }
    }
    public string ReactionStrengthHelp => $"{ReactionStrengthEffectHelp} {ReactionStrengthRangeHelp}";

    private string ReactionStrengthRangeHelp => Effect switch
    {
        EffectKind.Particles when SourceKind == ControlSourceKind.BeatTrigger => "0% disables bursts. 100% is the baseline.",
        EffectKind.SpectrumColumns => "0% keeps the columns at their base height. 100% is the baseline.",
        EffectKind.Pulse => "0% stops audio-driven pulses. 100% is the baseline.",
        EffectKind.Particles => "0% stops particles. Silence produces none. Raise Strength for a denser stream.",
        EffectKind.Rain => "0% stops the rain. Raise Strength for more drops when the selected audio input is active.",
        EffectKind.Wave or EffectKind.Helix or EffectKind.Sphere when !AudioDrivenIntensity =>
            "0% keeps the shape unmodulated. At 100%, audio fully controls the shape response.",
        _ => "0% turns off audio-driven brightness. 100% is the baseline."
    };

    private string ReactionStrengthEffectHelp => Effect switch
    {
        EffectKind.SpectrumColumns => "Adjusts how strongly the selected input scales all column heights.",
        EffectKind.Pulse => "Adjusts how large the pulse grows in response to the selected input.",
        EffectKind.Rain => "Adjusts how many drops the selected input spawns.",
        EffectKind.Wave when !AudioDrivenIntensity => "Adjusts how strongly the selected input changes wave amplitude.",
        EffectKind.Helix when !AudioDrivenIntensity => "Adjusts how strongly the selected input changes helix radius.",
        EffectKind.Sphere when !AudioDrivenIntensity => "Adjusts how strongly the selected input changes shell radius.",
        EffectKind.Particles when SourceKind == ControlSourceKind.BeatTrigger => "Adjusts how many particles each beat launches.",
        EffectKind.Particles => "Adjusts how many particles the selected input produces.",
        _ => "Adjusts how strongly the selected input changes brightness."
    };
    public string BlendHelp => Blend switch
    {
        BlendMode.Additive => "Adds this layer's light to layers below it.",
        BlendMode.Overwrite => "Replaces lit voxels from layers below it.",
        _ => "Keeps the brightest value from overlapping layers."
    };

    public bool ShowAudioBand => SourceKind == ControlSourceKind.AudioBand;
    public bool ShowOscillatorFrequency => ReactsToSource && SourceKind == ControlSourceKind.Oscillator;
    public bool ShowConstant => false;
    public bool ShowReactionStrength => ReactsToSource &&
        SourceKind is ControlSourceKind.OverallLevel or ControlSourceKind.AudioBand or ControlSourceKind.BeatTrigger;
    public bool ShowSpeed => IsNewEffect || Effect is EffectKind.Plane or EffectKind.Rain;
    public bool ShowDirection => Effect is EffectKind.Plane or EffectKind.SpectrumColumns or EffectKind.Rain ||
                                 IsNewEffect && ShowAdvanced;
    public bool ShowAxis => Effect is EffectKind.Plane or EffectKind.SpectrumColumns or EffectKind.Rain ||
                            Effect == EffectKind.FullVolume && ColorMapping != ColorMappingKind.Fixed ||
                            IsNewEffect && ShowAdvanced && (Effect != EffectKind.Sphere || ColorMapping != ColorMappingKind.Fixed);
    public bool ShowOffset => Effect == EffectKind.Plane;
    public bool ShowThickness => Effect is EffectKind.Sphere or EffectKind.Scanner ||
                                 ShowAdvanced && Effect is EffectKind.Plane or EffectKind.Pulse;
    public bool ShowDensity => Effect is EffectKind.Rain or EffectKind.Particles;
    public bool ShowDecay => Effect == EffectKind.Pulse;
    public bool ShowLifetime => Effect == EffectKind.Rain || (Effect == EffectKind.Particles && ShowAdvanced);
    public bool ShowPrimaryColor => ColorMapping != ColorMappingKind.Rainbow;
    public bool ShowSecondaryColor => ColorMapping == ColorMappingKind.Gradient;
    public bool ShowRainbowControls => ColorMapping == ColorMappingKind.Rainbow;
    public bool ShowAudioIntensity => ShowAdvanced && SourceKind != ControlSourceKind.Constant &&
        Effect is EffectKind.Wave or EffectKind.Helix or EffectKind.Sphere or EffectKind.Scanner;
    public bool ShowSourcePhase => ShowOscillatorFrequency;
    public bool ShowMotionPhase => Effect == EffectKind.Rain ||
        (IsNewEffect && (Effect != EffectKind.Particles || SourceKind != ControlSourceKind.BeatTrigger));
    public bool ShowExpertParameters => ShowSourcePhase || ShowMotionPhase || ShowParticleFade;

    public double IntensityPercent { get => Brightness * 100; set => Brightness = Math.Clamp(value, 0, 100) / 100; }
    public double ReactionStrengthPercent { get => ReactionStrength * 100; set => ReactionStrength = Math.Clamp(value, 0, 300) / 100; }
    public double ConstantPercent { get => Constant * 100; set => Constant = Math.Clamp(value, 0, 100) / 100; }
    public double OffsetPercent { get => Offset * 100; set => Offset = Math.Clamp(value, 0, 100) / 100; }
    public double ThicknessPercent { get => Thickness * 100; set => Thickness = Math.Clamp(value, ThicknessMinimumPercent, 100) / 100; }
    public double DensityPercent { get => Density * 100; set => Density = Math.Clamp(value, 0, 100) / 100; }
    public double FadeSeconds { get => Decay * 2; set => Decay = Math.Clamp(value, 0, 2) / 2; }
    public double SourcePhasePercent { get => SourcePhase * 100; set => SourcePhase = value / 100; }
    public double MotionPhasePercent { get => Phase * 100; set => Phase = (IsNewEffect ? Math.Clamp(value, -100, 100) : value) / 100; }
    public double RainbowOffsetPercent { get => RainbowOffset * 100; set => RainbowOffset = Math.Clamp(value, 0, 100) / 100; }

    public string IntensityDisplay => $"{IntensityPercent:0}%";
    public string ReactionStrengthDisplay => $"{ReactionStrengthPercent:0}%";
    public string SpeedDisplay => $"{Speed:0.0#} {SpeedUnits}";
    public string FadeTimeDisplay => $"{FadeSeconds:0.0} s";
    public string LifetimeDisplay => $"{Lifetime:0.0##} s";
    public string DensityDisplay => $"{DensityPercent:0}%";
    public string OffsetDisplay => $"{OffsetPercent:0}%";
    public string ThicknessDisplay => $"{ThicknessPercent:0.#}%";
    public string AutoPulseDisplay => $"{Frequency:0.0} Hz";
    public string RainbowOffsetDisplay => $"{RainbowOffsetPercent:0}%";
    public string RainbowSpeedDisplay => $"{RainbowSpeed:0.0#} cycle/s";

    public string PrimaryColor { get => Format(_definition.Color.Primary); set => SetColor(value, true); }
    public string SecondaryColor { get => Format(_definition.Color.Secondary); set => SetColor(value, false); }
    public Avalonia.Media.Color PrimaryPickerColor
    {
        get => Avalonia.Media.Color.FromRgb(_definition.Color.Primary.Red, _definition.Color.Primary.Green, _definition.Color.Primary.Blue);
        set => SetPickerColor(value, true);
    }
    public Avalonia.Media.Color SecondaryPickerColor
    {
        get => Avalonia.Media.Color.FromRgb(_definition.Color.Secondary.Red, _definition.Color.Secondary.Green, _definition.Color.Secondary.Blue);
        set => SetPickerColor(value, false);
    }
    public int PrimaryRed { get => _definition.Color.Primary.Red; set => SetChannel(true, 0, value); }
    public int PrimaryGreen { get => _definition.Color.Primary.Green; set => SetChannel(true, 1, value); }
    public int PrimaryBlue { get => _definition.Color.Primary.Blue; set => SetChannel(true, 2, value); }
    public int SecondaryRed { get => _definition.Color.Secondary.Red; set => SetChannel(false, 0, value); }
    public int SecondaryGreen { get => _definition.Color.Secondary.Green; set => SetChannel(false, 1, value); }
    public int SecondaryBlue { get => _definition.Color.Secondary.Blue; set => SetChannel(false, 2, value); }
    public string ColorValidationMessage { get => _colorValidationMessage; private set { if (SetField(ref _colorValidationMessage, value)) OnPropertyChanged(nameof(HasColorValidationMessage)); } }
    public bool HasColorValidationMessage => !string.IsNullOrEmpty(ColorValidationMessage);

    public LayerDefinition ToDefinition() => VisualizerDefinitionSerializer.Deserialize(VisualizerDefinitionSerializer.Serialize(
        new VisualizerDefinition { Layers = [_definition] })).Layers[0];

    private void SetColor(string value, bool primary)
    {
        if (!TryParse(value, out var color))
        {
            ColorValidationMessage = "Use a six-digit hex color, such as #00B4FF.";
            return;
        }
        if (primary) _definition.Color.Primary = color; else _definition.Color.Secondary = color;
        ColorValidationMessage = string.Empty; NotifyColor(primary); _changed();
    }

    private void SetChannel(bool primary, int channel, int value)
    {
        var old = primary ? _definition.Color.Primary : _definition.Color.Secondary;
        var clamped = (byte)Math.Clamp(value, 0, 255);
        var next = channel switch
        {
            0 => new RgbColorDefinition(clamped, old.Green, old.Blue),
            1 => new RgbColorDefinition(old.Red, clamped, old.Blue),
            _ => new RgbColorDefinition(old.Red, old.Green, clamped)
        };
        if (next == old) return;
        if (primary) _definition.Color.Primary = next; else _definition.Color.Secondary = next;
        ColorValidationMessage = string.Empty; NotifyColor(primary); _changed();
    }

    private void NotifyColor(bool primary)
    {
        OnPropertyChanged(primary ? nameof(PrimaryColor) : nameof(SecondaryColor));
        OnPropertyChanged(primary ? nameof(PrimaryPickerColor) : nameof(SecondaryPickerColor));
        OnPropertyChanged(primary ? nameof(PrimaryRed) : nameof(SecondaryRed));
        OnPropertyChanged(primary ? nameof(PrimaryGreen) : nameof(SecondaryGreen));
        OnPropertyChanged(primary ? nameof(PrimaryBlue) : nameof(SecondaryBlue));
    }

    private void SetPickerColor(Avalonia.Media.Color value, bool primary)
    {
        var next = new RgbColorDefinition(value.R, value.G, value.B);
        var old = primary ? _definition.Color.Primary : _definition.Color.Secondary;
        if (next == old) return;
        if (primary) _definition.Color.Primary = next; else _definition.Color.Secondary = next;
        ColorValidationMessage = string.Empty;
        NotifyColor(primary);
        _changed();
    }

    private void NotifySavedAdjustments()
    {
        OnPropertyChanged(nameof(SavedAdjustments));
        OnPropertyChanged(nameof(HasSavedAdjustments));
    }

    private void NotifyPresentation()
    {
        NotifySavedAdjustments();
        NotifyEffectControls();
        NotifyModeControls();
        foreach (var property in new[]
        {
            nameof(EffectChoice), nameof(SourceChoice), nameof(ColorMappingChoice), nameof(Summary), nameof(EffectHelp), nameof(ReactToLabel),
            nameof(ReactToHelp), nameof(ReactionStrengthHelp), nameof(AxisLabel), nameof(SpeedLabel), nameof(SpeedHelp),
            nameof(ShowAudioBand), nameof(ShowOscillatorFrequency), nameof(ShowConstant), nameof(ShowReactionStrength), nameof(ShowSpeed),
            nameof(ShowOffset), nameof(ShowDensity), nameof(ShowDecay), nameof(ShowPrimaryColor), nameof(ShowSecondaryColor),
            nameof(ShowRainbowControls), nameof(ShowSourcePhase),
            nameof(ShowMotionPhase), nameof(ShowExpertParameters)
        }) OnPropertyChanged(property);
    }

    private bool Set<T>(T oldValue, T value, Action<T> assign, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(oldValue, value)) return false;
        assign(value);
        OnPropertyChanged(name);
        if (name is nameof(SourcePhase) or nameof(Phase) or nameof(RainbowOffset) or nameof(Offset) or nameof(Decay))
            NotifySavedAdjustments();
        _changed();
        return true;
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value; OnPropertyChanged(name); return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private static string Format(RgbColorDefinition color) => $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}";
    private static bool IsAutomaticName(string name, EffectKind effect)
    {
        var label = BuilderLabels.Effect(effect);
        if (name == label) return true;
        if (!name.StartsWith(label + " ", StringComparison.Ordinal)) return false;
        var suffix = name[(label.Length + 1)..];
        return int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var position)
            && position > 0 && suffix == position.ToString(CultureInfo.InvariantCulture);
    }
    private static bool TryParse(string value, out RgbColorDefinition color)
    {
        color = new RgbColorDefinition();
        var text = value.Trim().TrimStart('#');
        if (text.Length != 6 || !int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) return false;
        color = new RgbColorDefinition((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); return true;
    }
}

internal static class BuilderLabels
{
    public static IReadOnlyList<string> EffectChoices { get; } = Enum.GetValues<EffectKind>().Select(Effect).ToArray();
    public static IReadOnlyList<string> SourceChoices { get; } = ["Constant", "Music Loudness", "Frequency Band", "Beat", "Automatic Pulse"];
    public static IReadOnlyList<string> ColorMappingChoices { get; } = ["Solid", "Gradient", "Rainbow"];
    public static IReadOnlyList<string> BlendChoices { get; } = ["Brightest Wins", "Add Light", "Overwrite"];
    public static IReadOnlyList<string> AxisChoices { get; } = ["Left ↔ Right (X)", "Front ↔ Back (Y)", "Bottom ↔ Top (Z)"];
    public static IReadOnlyList<string> DirectionChoices { get; } = ["Forward / Up", "Reverse / Down"];
    public static IReadOnlyList<string> BandLayoutChoices { get; } = ["3 Bands", "8 Bands"];
    public static IReadOnlyList<string> ThreeBandChoices { get; } =
    [
        "Bass (50–200 Hz)", "Midrange (200 Hz–3.2 kHz)", "Treble (3.2–12.8 kHz)"
    ];
    public static IReadOnlyList<string> EightBandChoices { get; } =
    [
        "Sub Bass (50–100 Hz)", "Bass (100–200 Hz)", "Low Mids (200–400 Hz)", "Mids (400–800 Hz)",
        "Upper Mids (800 Hz–1.6 kHz)", "Presence (1.6–3.2 kHz)", "Brilliance (3.2–6.4 kHz)", "Air (6.4–12.8 kHz)"
    ];

    public static string Effect(EffectKind value) => value switch
    { EffectKind.FullVolume => "Volume", EffectKind.SpectrumColumns => "Spectrum Columns", _ => value.ToString() };
    public static EffectKind ParseEffect(string value) => value switch
    { "Volume" => EffectKind.FullVolume, "Spectrum Columns" => EffectKind.SpectrumColumns, _ => Enum.Parse<EffectKind>(value) };
    public static string Source(ControlSourceKind value) => value switch
    { ControlSourceKind.OverallLevel => "Music Loudness", ControlSourceKind.AudioBand => "Frequency Band",
        ControlSourceKind.BeatTrigger => "Beat", ControlSourceKind.Oscillator => "Automatic Pulse", _ => value.ToString() };
    public static ControlSourceKind ParseSource(string value) => value switch
    { "Music Loudness" => ControlSourceKind.OverallLevel, "Frequency Band" => ControlSourceKind.AudioBand,
        "Beat" => ControlSourceKind.BeatTrigger, "Automatic Pulse" => ControlSourceKind.Oscillator,
        _ => Enum.Parse<ControlSourceKind>(value) };
    public static string ColorMapping(ColorMappingKind value) => value switch
    { ColorMappingKind.Fixed => "Solid", ColorMappingKind.Gradient => "Gradient", _ => "Rainbow" };
    public static ColorMappingKind ParseColorMapping(string value) => value switch
    { "Solid" or "Single Color" => ColorMappingKind.Fixed, "Rainbow" => ColorMappingKind.Rainbow, _ => ColorMappingKind.Gradient };
    public static string Blend(BlendMode value) => value switch
    { BlendMode.Max => "Brightest Wins", BlendMode.Additive => "Add Light", _ => "Overwrite" };
    public static BlendMode ParseBlend(string value) => value switch
    { "Brightest Wins" => BlendMode.Max, "Add Light" => BlendMode.Additive, _ => BlendMode.Overwrite };
    public static string Axis(Axis value) => AxisChoices[(int)value];
    public static Axis ParseAxis(string value) => value.StartsWith("Left", StringComparison.Ordinal) ? LedCube.Core.Visualization.Builder.Axis.X
        : value.StartsWith("Front", StringComparison.Ordinal) ? LedCube.Core.Visualization.Builder.Axis.Y : LedCube.Core.Visualization.Builder.Axis.Z;
    public static string FrequencyBandShort(string label)
    {
        var range = label.IndexOf(" (", StringComparison.Ordinal);
        return range < 0 ? label : label[..range];
    }
}
