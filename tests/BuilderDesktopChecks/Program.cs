using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LedCube.App;
using LedCube.App.ViewModels;

// This X11 smoke test uses an isolated settings directory and needs no
// desktop integrations. Keep D-Bus observers out of test teardown.
var scratch = Directory.CreateTempSubdirectory("led-cube-builder-ui");
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", scratch.FullName);
Environment.SetEnvironmentVariable("XDG_DATA_HOME", scratch.FullName);
Environment.SetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS", $"unix:path={scratch.FullName}/no-session-bus");
try { return RunWindow(); }
finally { scratch.Delete(true); }

static int RunWindow() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime([],
    desktop => desktop.Startup += (_, _) => Dispatcher.UIThread.Post(async () =>
    {
        try
        {
            var window = desktop.MainWindow!;
            var main = (MainWindowViewModel)window.DataContext!;
            var builder = main.Builder;
            var tabs = window.GetVisualDescendants().OfType<TabControl>().First();
            tabs.SelectedIndex = 1;
            await Task.Delay(150);
            window.UpdateLayout();
            var scroll = window.FindControl<ScrollViewer>("BuilderScroll")!;
            var screen = window.Screens.ScreenFromWindow(window)!;
            Console.WriteLine($"Startup {window.Bounds.Size}, work area {screen.WorkingArea.Size.ToSize(screen.Scaling)}, content {scroll.Extent}, viewport {scroll.Viewport}");
            Check(scroll.Extent.Height <= scroll.Viewport.Height + 1 && scroll.Extent.Width <= scroll.Viewport.Width + 1,
                "collapsed Builder fits the startup viewport");
            if (Environment.GetEnvironmentVariable("BUILDER_TEST_SCREENSHOT") is { Length: > 0 } screenshot)
            {
                var size = window.ClientSize;
                using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(
                    new PixelSize((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height)));
                bitmap.Render(window);
                bitmap.Save(screenshot);
            }
            var documentName = window.FindControl<TextBox>("BuilderDocumentName")!;
            Check(documentName.Text == builder.Name, "editable title shows the document's name exactly once");
            var initialName = documentName.Text;
            documentName.SetCurrentValue(TextBox.TextProperty, "Header edit");
            Check(builder.Name == "Header edit" && builder.IsDirty, "renaming in the header edits the document");
            builder.Undo();
            Check(documentName.Text == initialName && !builder.IsDirty, "undo restores the header name and saved state");

            var first = builder.SelectedLayer!;
            builder.AddLayerCommand.Execute(null);
            var second = builder.SelectedLayer!;
            first.Name = second.Name = "Same name";
            await Dispatcher.UIThread.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.Background);
            var box = window.GetVisualDescendants().OfType<CheckBox>().Single(c => c.DataContext == first);
            var editor = window.FindControl<TextBox>("EditingName")!;
            var title = window.FindControl<TextBlock>("EditingTarget")!;
            void Check(bool ok, string name)
            {
                if (!ok) throw new InvalidOperationException(name);
                Console.WriteLine($"PASS {name}");
            }
            void Space()
            {
                box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
                box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Space });
            }
            var details = window.GetVisualDescendants().OfType<Expander>().Single(e => Equals(e.Header, "More"));
            Check(!details.IsExpanded && !builder.EffectDetailsOpen, "effect details start collapsed");
            details.SetCurrentValue(Expander.IsExpandedProperty, true);
            Check(builder.EffectDetailsOpen && builder.SelectedLayer == second, "opening details keeps editing target");
            details.SetCurrentValue(Expander.IsExpandedProperty, false);
            box.BringIntoView();
            bool HitReady()
            {
                var point = box.TranslatePoint(new Point(8, 8), window);
                return point is { } p && window.InputHitTest(p) is Visual hit &&
                    (hit == box || hit.GetVisualAncestors().Contains(box));
            }
            for (int i = 0; i < 100 && !HitReady(); i++) await Task.Delay(30);
            Check(HitReady(), "native hit-test target is the layer checkbox");
            async Task PointerClick(Control? target = null, double? startX = null, double? endX = null)
            {
                target ??= box;
                var root = TopLevel.GetTopLevel(target)!;
                var platform = root.PlatformImpl!;
                var point = target.TranslatePoint(new Point(startX ?? 8, target.Bounds.Height / 2), root)!.Value;
                // Avalonia 11 exposes the X11 backend input hook only in its runtime assembly.
                var backend = platform.GetType();
                var mouse = backend.GetProperty("MouseDevice")!.GetValue(platform);
                var dispatch = (Delegate)backend.GetProperty("Input")!.GetValue(platform)!;
                void Send(RawPointerEventType type, RawInputModifiers modifiers)
                {
                    var raw = Activator.CreateInstance(typeof(RawPointerEventArgs), mouse, 10UL, root, type, point, modifiers);
                    dispatch.DynamicInvoke(raw);
                }
                Send(RawPointerEventType.Move, RawInputModifiers.None);
                await Task.Delay(20);
                Send(RawPointerEventType.LeftButtonDown, RawInputModifiers.LeftMouseButton);
                await Task.Delay(20);
                if (endX is double dragX)
                {
                    point = target.TranslatePoint(new Point(dragX, target.Bounds.Height / 2), root)!.Value;
                    Send(RawPointerEventType.Move, RawInputModifiers.LeftMouseButton);
                }
                Send(RawPointerEventType.LeftButtonUp, RawInputModifiers.None);
            }
            await PointerClick();
            Check(!first.Enabled && builder.SelectedLayer == second, "pointer disable leaves the other editor open");
            await PointerClick();
            Check(first.Enabled && builder.SelectedLayer == first, "pointer enable selects the exact row");
            builder.SelectedLayer = second;
            box.Focus();
            Space();
            Check(!first.Enabled && builder.SelectedLayer == second, "disabling another row keeps editor selection");
            Space();
            Check(first.Enabled && builder.SelectedLayer == first && box.IsFocused, "keyboard enable selects row and retains checkbox focus");
            Check(title.Text == "Editing layer 1 · Same name", "editor disambiguates duplicate names");
            editor.SetCurrentValue(TextBox.TextProperty, "Changed");
            Check(first.Name == "Changed" && second.Name == "Same name", "real text editor updates only enabled row");
            Space();
            Check(!first.Enabled && builder.SelectedLayer == first, "disabling active row keeps it selected");
            builder.SelectedLayer = second;
            first.Enabled = true;
            Check(box.IsChecked == true && builder.SelectedLayer == second, "binding synchronization does not select row");
            var list = window.GetVisualDescendants().OfType<ListBox>().First(l => l.ItemsSource == builder.Layers);
            void Activate(string name)
            {
                var button = window.FindControl<Button>(name)!;
                button.Focus();
                button.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
                button.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Space });
            }
            async Task<MenuItem> OpenChoice(string buttonName, string label)
            {
                var anchor = window.FindControl<DropDownButton>(buttonName)!;
                anchor.BringIntoView();
                await Task.Delay(100);
                Activate(buttonName);
                await Task.Delay(75);
                var flyout = (MenuFlyout)window.FindControl<DropDownButton>(buttonName)!.Flyout!;
                var item = flyout.ItemsSource!.OfType<MenuItem>().Single(it => Equals(it.Header, label));
                var presenter = item.GetVisualAncestors().OfType<MenuFlyoutPresenter>().Single();
                presenter.SelectedItem = item;
                return item;
            }
            async Task<Button> SavedAction(string label)
            {
                var open = window.FindControl<DropDownButton>("OpenMenu")!;
                open.BringIntoView();
                await Task.Delay(100);
                Activate("OpenMenu");
                await Task.Delay(100);
                var flyout = (Flyout)open.Flyout!;
                var content = (Control)flyout.Content!;
                return content.GetVisualDescendants().OfType<Button>()
                    .Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == label);
            }
            void PressButton(Button button)
            {
                button.Focus();
                button.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
                button.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Space });
            }
            void Enter(MenuItem item)
            {
                item.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                item.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Enter });
            }
            list.SelectedItem = first;
            Enter(await OpenChoice("ChangeLayerMenu", "Wave"));
            Check(first.EffectChoice == "Wave" && second.EffectChoice == "Volume", "change menu edits only highlighted row");
            list.SelectedItem = second;
            var selectedEffect = await OpenChoice("ChangeLayerMenu", "Volume");
            Check(selectedEffect.Icon is TextBlock { Text: "✓" } && first.EffectChoice == "Wave",
                "change menu marks the selected row's effect");
            Enter(selectedEffect);
            var changeLayer = window.FindControl<DropDownButton>("ChangeLayerMenu")!;
            var addLayer = window.FindControl<DropDownButton>("AddMenu")!;
            Check(changeLayer.Classes.Contains("layerPicker") && addLayer.Classes.Contains("layerPicker") &&
                Math.Abs(changeLayer.Bounds.Height - addLayer.Bounds.Height) < 2 &&
                addLayer.TranslatePoint(default, changeLayer)!.Value.Y < 0,
                "add appears in the Layers heading and uses the same picker style as change");
            var upLayer = window.FindControl<Button>("MoveLayerUp")!;
            var downLayer = window.FindControl<Button>("MoveLayerDown")!;
            var removeLayer = window.FindControl<Button>("RemoveLayer")!;
            var layerTools = window.FindControl<Grid>("LayerTools")!;
            Check(new Control[] { changeLayer, upLayer, downLayer, removeLayer }
                    .All(c => Math.Abs(c.Bounds.Center.Y - changeLayer.Bounds.Center.Y) <= 1) &&
                changeLayer.Bounds.Width >= 130 && removeLayer.Bounds.Right <= layerTools.Bounds.Width + 1,
                "selected-layer tools fit on a single row with room for Change effect");
            list.SelectedItem = first;
            Check(!upLayer.IsEnabled && downLayer.IsEnabled, "first layer can only move down");
            list.SelectedItem = second;
            Check(upLayer.IsEnabled && !downLayer.IsEnabled, "last layer can only move up");
            var scanner = await OpenChoice("AddMenu", "Scanner");
            Check(builder.Layers.Count == 2 && builder.SelectedLayer == second, "browsing add menu leaves layers intact");
            Enter(scanner);
            Check(builder.Layers.Count == 3 && builder.SelectedLayer?.EffectChoice == "Scanner" && second.EffectChoice == "Volume",
                "activating an effect adds it directly and preserves previous layer");
            await Task.Delay(100); // Let the add menu finish closing and restoring focus.
            var scannerLayer = builder.SelectedLayer!;
            Activate("MoveLayerUp");
            await Dispatcher.UIThread.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.Background);
            Console.WriteLine($"Moved layer index {builder.Layers.IndexOf(scannerLayer)}, selected {builder.SelectedLayer?.EffectChoice}, up {upLayer.IsEnabled}, down {downLayer.IsEnabled}");
            Check(builder.Layers[1] == scannerLayer && builder.SelectedLayer == scannerLayer && downLayer.IsEnabled,
                "move up keeps the moved layer selected and updates available actions");
            Activate("MoveLayerDown");
            Check(builder.Layers[2] == scannerLayer && !downLayer.IsEnabled, "move down restores layer order");
            Activate("RemoveLayer");
            Check(builder.Layers.Count == 2 && !builder.Layers.Contains(scannerLayer), "remove icon deletes only the selected layer");
            builder.Undo();
            Check(builder.Layers.Count == 3 && builder.SelectedLayer?.EffectChoice == "Scanner",
                "undo restores the removed layer and its selection");
            details.SetCurrentValue(Expander.IsExpandedProperty, true);
            foreach (var windowWidth in new[] { 760, 1180 })
            {
                window.Width = windowWidth;
                await Task.Delay(350);
                window.UpdateLayout();
                var primary = window.FindControl<Slider>("LayerIntensity")!;
                var width = window.FindControl<Slider>("ScannerWidth")!;
                var offset = width.TranslatePoint(default, primary)!.Value.X;
                Console.WriteLine($"Layout at {window.Bounds.Width:F0}: primary {primary.Bounds.Width:F0}, More {width.Bounds.Width:F0}");
                Check(width.IsEffectivelyVisible && width.Bounds.Width >= 100 && Math.Abs(offset) <= 4 &&
                    Math.Abs(primary.Bounds.Width - width.Bounds.Width) <= 8, $"More slider aligns at {windowWidth}");
                primary.BringIntoView();
                await Task.Delay(100);
                var layer = builder.SelectedLayer!;
                layer.IntensityPercent = 49;
                Check(primary.Value == 49, $"bound near-center value remains intact at {windowWidth}");
                var center = primary.Bounds.Width / 2;
                await PointerClick(primary, center + 2);
                Check(primary.Value == 50, $"pointer click catches midpoint at {windowWidth} (value {primary.Value})");
                await PointerClick(primary, center, center - 18);
                Check(primary.Value < 49, $"drag leaves detent at {windowWidth}");
                await PointerClick(primary, center - 18, center - 2);
                Check(primary.Value == 50, $"drag catches midpoint at {windowWidth} (value {primary.Value})");
                primary.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right });
                Check(primary.Value == 50 + primary.SmallChange, $"keyboard retains normal step at {windowWidth}");
                var documentTools = window.FindControl<StackPanel>("BuilderFileTools")!;
                var previewTools = window.FindControl<StackPanel>("BuilderPreviewTools")!;
                var previewOffset = previewTools.TranslatePoint(default, documentTools)!.Value;
                var toolbar = window.FindControl<Grid>("BuilderToolbar")!;
                Check(previewOffset.X >= documentTools.Bounds.Width && previewTools.Bounds.Right <= toolbar.Bounds.Width + 1,
                    $"document and preview groups fit without overlap at {windowWidth}");
                var buttons = window.GetVisualDescendants().OfType<Button>().ToArray();
                var open = buttons.Single(b => Equals(b.Content, "Open"));
                var saveAs = buttons.Single(b => Equals(b.Content, "Save As"));
                var save = buttons.Single(b => Equals(b.Content, "Save"));
                var toSave = save.TranslatePoint(default, open)!.Value;
                var toSaveAs = saveAs.TranslatePoint(default, save)!.Value;
                Check(toSave.X >= open.Bounds.Width && Math.Abs(toSave.Y + (save.Bounds.Height - open.Bounds.Height) / 2) <= 2 &&
                    toSaveAs.X >= save.Bounds.Width && Math.Abs(toSaveAs.Y) <= 2, $"Open, Save and Save As share a row at {windowWidth}");
            }
            var rain = await OpenChoice("ChangeLayerMenu", "Rain");
            await PointerClick(rain, rain.Bounds.Width / 2);
            await Task.Delay(100);
            Check(builder.SelectedLayer?.EffectChoice == "Rain", "change effect also works with pointer");
            builder.SelectedLayer!.SourceChoice = "Music Loudness";
            builder.SelectedLayer.ColorMappingChoice = "Rainbow";
            foreach (var (name, expected) in new[] { ("ReactionStrength", 150d), ("RainbowSpeed", 0d) })
            {
                var slider = window.FindControl<Slider>(name)!;
                slider.SetCurrentValue(Slider.ValueProperty, slider.Minimum);
                window.UpdateLayout();
                slider.BringIntoView();
                for (int i = 0; i < 100; i++)
                {
                    var at = slider.TranslatePoint(new Point(slider.Bounds.Width / 2 + 2, slider.Bounds.Height / 2), window);
                    if (at is { } pt && window.InputHitTest(pt) is Visual h &&
                        (h == slider || h.GetVisualAncestors().Contains(slider))) break;
                    await Task.Delay(30);
                }
                await PointerClick(slider, slider.Bounds.Width / 2 + 2);
                Check(slider.Value == expected, $"{name} pointer midpoint is {expected} (actual {slider.Value})");
            }
            var scratchPath = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME")!;
            Check(Path.GetFullPath(builder.StorageLocation).StartsWith(scratchPath + Path.DirectorySeparatorChar),
                "document fixture uses isolated settings");
            await builder.SaveAsCurrentAsync("Native fixture");
            builder.Name = "Unsaved fixture";
            await builder.InitializeAsync();
            tabs.SelectedIndex = 0;
            await Task.Delay(150);
            var presetPicker = window.FindControl<ComboBox>("StudioPresetPicker")!;
            var preset = main.StudioPreset!;
            Check(presetPicker.Items.Cast<object>().Count() == main.Visualizers.Count &&
                !presetPicker.Items.Cast<object>().Contains(builder.Runtime), "preset picker contains only built-ins");
            Enter(await OpenChoice("StudioSavedMenu", "Native fixture"));
            for (int i = 0; i < 100 && main.SelectedVisualizer.DisplayName != "Native fixture"; i++) await Task.Delay(20);
            Check(main.SelectedVisualizer.DisplayName == "Native fixture" &&
                !ReferenceEquals(main.SelectedVisualizer, builder.Runtime) && presetPicker.SelectedItem is null,
                "Studio plays a saved snapshot separately from built-in presets and Builder preview");
            Check(builder.Name == "Unsaved fixture" && builder.IsDirty && !builder.HasPendingDiscard,
                "Studio playback leaves unsaved Builder edits untouched");
            builder.TryNowCommand.Execute(null);
            Check(main.IsBuilderPreviewSelected, "Builder can preview after playing a saved file");
            builder.StopPreviewCommand.Execute(null);
            Check(main.SelectedVisualizer.DisplayName == "Native fixture" && !main.IsBuilderPreviewSelected,
                "stopping preview restores the saved snapshot");
            presetPicker.SetCurrentValue(ComboBox.SelectedItemProperty, preset);
            Check(ReferenceEquals(main.SelectedVisualizer, preset) && main.StudioSavedLabel == "Choose saved visualizer",
                "choosing a built-in switches back to the preset list");
            tabs.SelectedIndex = 1;
            await Task.Delay(150);
            var saved = await SavedAction("Open Native fixture");
            Check(builder.Name == "Unsaved fixture" && !builder.HasPendingDiscard, "refresh and browsing do not open documents");
            PressButton(saved);
            Check(builder.HasPendingDiscard, "open menu respects dirty guard");
            builder.CancelDiscardCommand.Execute(null);
            Check(builder.Name == "Unsaved fixture", "cancel preserves document");
            PressButton(await SavedAction("Open Native fixture"));
            builder.ContinueDiscardCommand.Execute(null);
            for (int i = 0; i < 100 && builder.Name != "Native fixture"; i++) await Task.Delay(20);
            Check(builder.Name == "Native fixture" && !builder.IsDirty, "same file can be chosen again and opened");
            await Dispatcher.UIThread.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            var example = builder.Presets[0];
            await PointerClick(await OpenChoice("ExamplesMenu", example.Name));
            Check(builder.Name == example.Name, "example loads on activation");
            Enter(await OpenChoice("ExamplesMenu", example.Name));
            Check(!builder.HasPendingDiscard && !builder.IsDirty, "clean example can be activated again without a warning");
            var delete = await SavedAction("Delete Native fixture");
            await PointerClick(delete, delete.Bounds.Width / 2);
            Check(builder.DiscardPrompt.Contains("Native fixture") && builder.HasPendingDiscard, "delete menu confirms the chosen file");
            var cancelDelete = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Cancel") && b.IsEffectivelyVisible);
            cancelDelete.Focus();
            cancelDelete.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
            cancelDelete.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Space });
            Check(!builder.HasPendingDiscard && builder.SavedVisualizers.Any(v => v.Name == "Native fixture"), "cancel keeps the saved fixture");
            PressButton(await SavedAction("Delete Native fixture"));
            var confirmDelete = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Delete") && b.IsEffectivelyVisible);
            confirmDelete.Focus();
            confirmDelete.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
            confirmDelete.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Space });
            for (int i = 0; i < 100 && builder.SavedVisualizers.Count != 0; i++) await Task.Delay(20);
            Check(builder.SavedVisualizers.Count == 0 && builder.Name == example.Name, "confirmed delete refreshes only the saved library");
            tabs.SelectedIndex = 0;
            await Task.Delay(150);
            var noFiles = await OpenChoice("StudioSavedMenu", "No saved visualizers");
            Check(!noFiles.IsEnabled, "Studio saved menu updates after delete");
            ((MenuFlyout)window.FindControl<DropDownButton>("StudioSavedMenu")!.Flyout!).Hide();
            tabs.SelectedIndex = 1;
            await Task.Delay(150);
            window.Height = 600;
            window.Width = 760;
            details.IsExpanded = true;
            await Task.Delay(250);
            Check(scroll.Extent.Height > scroll.Viewport.Height, "expanded controls remain scrollable on small windows");
            details.IsExpanded = false;
            window.Height = 960;
            window.UpdateLayout();
            var intensity = window.FindControl<Slider>("LayerIntensity")!;
            intensity.BringIntoView();
            await Task.Delay(150);
            var originalValue = intensity.Value;
            await PointerClick(intensity, intensity.Bounds.Width * .3, intensity.Bounds.Width * .65);
            builder.Undo();
            Check(intensity.Value == originalValue && !builder.IsDirty, "one undo reverts the whole slider gesture");
            editor.Focus();
            var originalName = editor.Text;
            editor.SetCurrentValue(TextBox.TextProperty, "Text");
            editor.SetCurrentValue(TextBox.TextProperty, "Text edit");
            window.FindControl<DropDownButton>("AddMenu")!.Focus();
            builder.Undo();
            Check(editor.Text == originalName && !builder.IsDirty, "one document undo reverts a contiguous text edit");
            // A real dirty close must bring the Builder guard into view before shutdown.
            builder.Description = "keep this edit";
            tabs.SelectedIndex = 0;
            window.Close();
            Check(window.IsVisible && tabs.SelectedIndex == 1 && builder.HasPendingDiscard, "dirty close shows Builder guard");
            builder.CancelDiscardCommand.Execute(null);
            Check(builder.Description == "keep this edit", "cancel close preserves edit");
            var shortcutTarget = window.FindControl<DropDownButton>("AddMenu")!;
            void Shortcut(KeyModifiers modifiers)
            {
                shortcutTarget.Focus();
                shortcutTarget.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Z, KeyModifiers = modifiers });
            }
            Shortcut(KeyModifiers.Control);
            Check(!builder.IsDirty, "Ctrl+Z restores the clean example");
            Shortcut(KeyModifiers.Control | KeyModifiers.Shift);
            Check(builder.IsDirty && builder.Description == "keep this edit", "Ctrl+Shift+Z restores the edit");
            Shortcut(KeyModifiers.Control);
            window.Close();
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            desktop.Shutdown(1);
        }
    }, DispatcherPriority.ApplicationIdle));
