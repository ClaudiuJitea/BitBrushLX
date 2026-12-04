using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace BitBrush.App.Controls;

/// <summary>
/// Press and drag horizontally on a number box to change its value: right increases, left decreases.
/// A click without dragging still edits the text (focus and select all). Shift scrubs ten times faster.
/// While the box has keyboard focus it behaves as a plain text box, so the caret and selection work normally.
/// </summary>
public static class DragScrub
{
    private const double Threshold = 3;      // pixels before a press becomes a drag
    private const double PixelsPerStep = 2;  // pointer travel for one increment

    public static void Attach(TextBox box, Func<double> getValue, Action<double> setValue, double increment)
    {
        Point start = default;
        double lastX = 0, pending = 0;
        bool pressed = false, dragging = false;
        var scrubCursor = new Cursor(StandardCursorType.SizeWestEast);
        var textCursor = new Cursor(StandardCursorType.Ibeam);

        void UpdateCursor() => box.Cursor = box.IsKeyboardFocusWithin ? textCursor : scrubCursor;
        UpdateCursor();
        if (ToolTip.GetTip(box) is null) ToolTip.SetTip(box, "Drag left or right to change (Shift: faster). Click to type.");
        box.GotFocus += (_, _) => UpdateCursor();
        box.LostFocus += (_, _) => UpdateCursor();

        // Tunnel handlers run before the TextBox starts a text selection of its own.
        box.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (box.IsKeyboardFocusWithin || !box.IsEnabled) return;
            if (!e.GetCurrentPoint(box).Properties.IsLeftButtonPressed) return;
            pressed = true;
            dragging = false;
            start = e.GetPosition(box);
            lastX = start.X;
            pending = 0;
            e.Pointer.Capture(box);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);

        box.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (!pressed) return;
            double x = e.GetPosition(box).X;
            if (!dragging && Math.Abs(x - start.X) < Threshold) return;
            dragging = true;
            // Step from the current value, so reversing at the minimum or maximum responds at once
            // and pressing Shift mid-drag changes speed without a jump.
            double speed = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
            pending += (x - lastX) / PixelsPerStep * speed;
            lastX = x;
            double steps = Math.Truncate(pending);
            if (steps != 0)
            {
                pending -= steps;
                setValue(getValue() + steps * increment);
            }
            e.Handled = true;
        }, RoutingStrategies.Tunnel);

        box.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (!pressed) return;
            bool wasDrag = dragging;
            pressed = false;
            dragging = false;
            e.Pointer.Capture(null);  // raises PointerCaptureLost, which also resets the state
            if (!wasDrag)
            {
                box.Focus();
                box.SelectAll();
            }
            e.Handled = true;
        }, RoutingStrategies.Tunnel);

        box.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) =>
        {
            pressed = false;
            dragging = false;
        }, RoutingStrategies.Bubble | RoutingStrategies.Direct);
    }
}
