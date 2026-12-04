using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Layout;
using LedCube.App.ViewModels;

namespace LedCube.App.Views;

public sealed partial class MainWindow : Window
{
    private VisualizerBuilderViewModel? _builder;

    public MainWindow()
    {
        InitializeComponent();
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen is not null)
        {
            var area = screen.WorkingArea.Size.ToSize(screen.Scaling);
            var availableHeight = Math.Max(1, area.Height - 48);
            MinWidth = Math.Min(MinWidth, area.Width);
            MinHeight = Math.Min(MinHeight, availableHeight);
            Width = Math.Min(1180, area.Width);
            Height = Math.Min(1020, availableHeight);
        }
        BuilderScroll.AddHandler(InputElement.GotFocusEvent, (_, e) =>
        {
            if (e.Source is TextBox) _builder?.BeginEditGroup();
        }, RoutingStrategies.Bubble);
        BuilderScroll.AddHandler(InputElement.LostFocusEvent, (_, e) =>
        {
            if (e.Source is TextBox) _builder?.EndEditGroup();
        }, RoutingStrategies.Bubble);
        BuilderScroll.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (e.Source is Visual visual && visual.GetSelfAndVisualAncestors().OfType<BuilderSlider>().Any())
                _builder?.BeginEditGroup();
        }, RoutingStrategies.Tunnel);
        BuilderScroll.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (e.Source is Visual visual && visual.GetSelfAndVisualAncestors().OfType<BuilderSlider>().Any())
                _builder?.EndEditGroup();
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        BuilderScroll.AddHandler(InputElement.PointerCaptureLostEvent, (_, e) =>
        {
            if (e.Source is Visual visual && visual.GetSelfAndVisualAncestors().OfType<BuilderSlider>().Any())
                _builder?.EndEditGroup();
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(KeyDownEvent, BuilderShortcut, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => AttachBuilder();
    }

    public void ShowBuilderPrompt()
    {
        WorkspaceTabs.SelectedIndex = 1;
        BuilderScroll.Offset = default;
    }

    private void BuilderShortcut(object? sender, KeyEventArgs e)
    {
        if (WorkspaceTabs.SelectedIndex != 1 || _builder is null ||
            e.Source is Visual visual && visual.GetSelfAndVisualAncestors().OfType<TextBox>().Any()) return;
        if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Z) _builder.Undo();
        else if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.Z ||
                 e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Y) _builder.Redo();
        else return;
        e.Handled = true;
    }

    private async void ShowScreenPreview(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (DataContext is not MainWindowViewModel main) return;
        var definition = main.Builder.GetDefinitionSnapshot();
        if (!LedCube.Core.Visualization.Builder.VisualizerDefinitionValidator.Validate(definition).IsValid) return;
        var profile = main.SelectedProfile;
        var preview = new BuilderScreenPreview(definition, profile);
        var window = new Window
        {
            Title = $"{definition.Name} · {profile.Name} · Simulated audio",
            Width = 440, Height = 480, MinWidth = 260, MinHeight = 280,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = preview
        };
        await window.ShowDialog(this);
    }

    private void SetBuilderMenus(MainWindowViewModel main)
    {
        var builder = main.Builder;
        OpenMenu.Flyout = SavedFilesFlyout(builder);
        StudioSavedMenu.Flyout = ChoiceMenu(builder.SavedVisualizers, item => item.Name,
            async item => await main.PlaySavedVisualizerAsync(item));
        ChangeLayerMenu.Flyout = ChoiceMenu(builder.EffectChoices, effect => effect,
            effect => builder.PickerEffect = effect, effect => effect == builder.PickerEffect);
        ExamplesMenu.Flyout = ChoiceMenu(builder.Presets, item => item.Name, item =>
        {
            builder.SelectedPreset = item;
            builder.UsePresetCommand.Execute(null);
        });
        AddMenu.Flyout = ChoiceMenu(builder.EffectChoices, effect => effect, effect =>
        {
            builder.EffectToAdd = effect;
            builder.AddLayerCommand.Execute(null);
        });
    }

    private Flyout SavedFilesFlyout(VisualizerBuilderViewModel builder)
    {
        var rows = new StackPanel { Spacing = 3 };
        var flyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            Content = new StackPanel
            {
                Width = 286, Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = "Saved visualizers", FontWeight = Avalonia.Media.FontWeight.SemiBold,
                        Margin = new Thickness(4, 0, 4, 0)
                    },
                    new ScrollViewer { Content = rows, MaxHeight = 300 }
                }
            }
        };
        Button? firstFile = null;
        flyout.Opening += (_, _) =>
        {
            rows.Children.Clear();
            firstFile = null;
            foreach (var saved in builder.SavedVisualizers)
            {
                var open = new Button
                {
                    Content = new TextBlock { Text = saved.Name, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis },
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left
                };
                open.Classes.Add("builderTool");
                Avalonia.Automation.AutomationProperties.SetName(open, $"Open {saved.Name}");
                ToolTip.SetTip(open, saved.Name);
                open.Click += (_, _) =>
                {
                    flyout.Hide();
                    builder.SelectedSavedVisualizer = saved;
                    builder.OpenCommand.Execute(null);
                };
                firstFile ??= open;

                var delete = new Button
                {
                    Content = new PathIcon
                    {
                        Width = 14, Height = 14,
                        Data = Avalonia.Media.Geometry.Parse("M6,1 H10 V3 H14 V4.5 H2 V3 H6 Z M4,6 H12 L11.3,14 H4.7 Z")
                    },
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                delete.Classes.Add("builderTool");
                Avalonia.Automation.AutomationProperties.SetName(delete, $"Delete {saved.Name}");
                ToolTip.SetTip(delete, $"Delete {saved.Name}…");
                delete.Click += (_, _) =>
                {
                    flyout.Hide();
                    builder.RequestDelete(saved);
                    ShowBuilderPrompt();
                };

                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,36") };
                row.Children.Add(open);
                Grid.SetColumn(delete, 1);
                row.Children.Add(delete);
                rows.Children.Add(row);
            }
            if (firstFile is null)
                rows.Children.Add(new TextBlock { Text = "No saved visualizers", Opacity = .7, Margin = new Thickness(4, 2) });
        };
        flyout.Opened += (_, _) => firstFile?.Focus();
        return flyout;
    }

    private static MenuFlyout ChoiceMenu<T>(IEnumerable<T> choices, Func<T, string> label, Action<T> activate,
        Func<T, bool>? isCurrent = null)
    {
        var items = new ObservableCollection<MenuItem>();
        var menu = new MenuFlyout { ItemsSource = items };
        menu.Opening += (_, _) =>
        {
            items.Clear();
            foreach (var choice in choices)
            {
                var item = new MenuItem { Header = label(choice) };
                if (isCurrent?.Invoke(choice) == true)
                    item.Icon = new TextBlock { Text = "✓", Foreground = Avalonia.Media.Brushes.LightSkyBlue };
                item.Click += (_, _) => activate(choice);
                items.Add(item);
            }
            if (items.Count == 0)
                items.Add(new MenuItem { Header = "No saved visualizers", IsEnabled = false });
        };
        return menu;
    }

    private void ToggleLayer(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (sender is CheckBox { DataContext: LayerEditorViewModel layer, IsChecked: bool enabled })
            _builder?.LayerToggledByUser(layer, enabled);
    }

    private void AttachBuilder()
    {
        if (_builder is not null)
            _builder.SaveAsRequested -= ShowSaveAsDialogAsync;
        _builder = (DataContext as MainWindowViewModel)?.Builder;
        if (_builder is not null)
        {
            _builder.SaveAsRequested += ShowSaveAsDialogAsync;
            if (DataContext is MainWindowViewModel main) SetBuilderMenus(main);
        }
    }

    private Task<string?> ShowSaveAsDialogAsync(SaveAsDialogRequest request)
    {
        var name = new TextBox { Text = request.SuggestedName, MinWidth = 320, IsEnabled = !request.ConfirmOverwrite };
        var dialog = new Window
        {
            Title = request.ConfirmOverwrite ? "Confirm Overwrite" : "Save Visualizer As",
            Width = 430,
            Height = request.ConfirmOverwrite ? 190 : 210,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var accept = new Button { Content = request.ConfirmOverwrite ? "Overwrite" : "Save As" };
        var cancel = new Button { Content = "Cancel" };
        accept.Click += (_, _) => dialog.Close(name.Text?.Trim());
        cancel.Click += (_, _) => dialog.Close(null);
        dialog.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(20),
            Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text = request.ConfirmOverwrite
                        ? "A saved visualizer with this name already exists. Overwrite it?"
                        : "Choose the name for this visualizer. The saved file will use the same name.",
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap
                },
                name,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancel, accept }
                }
            }
        };
        return dialog.ShowDialog<string?>(this);
    }
}
