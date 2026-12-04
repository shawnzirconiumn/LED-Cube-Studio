using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace LedCube.App.Views;

public sealed class BuilderSlider : Slider
{
    protected override Type StyleKeyOverride => typeof(Slider);

    private Track? _track;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _track = e.NameScope.Find<Track>("PART_Track");
    }

    public BuilderSlider()
    {
        AddHandler(PointerPressedEvent, SnapPointerValue, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerMovedEvent, SnapPointerValue, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private void SnapPointerValue(object? sender, PointerEventArgs args)
    {
        if (!args.GetCurrentPoint(this).Properties.IsLeftButtonPressed ||
            args.Pointer.Captured is not Visual capture ||
            !(capture == this || this.IsVisualAncestorOf(capture))) return;

        if (_track is { } track && Math.Abs(args.GetPosition(track).X - track.Bounds.Width / 2) <= 4)
            SetCurrentValue(ValueProperty, Minimum + (Maximum - Minimum) / 2);
    }
}
