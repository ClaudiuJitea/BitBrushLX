using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace BitBrush.App.Controls;

/// <summary>
/// Press and drag horizontally on a number box to change its value: right increases, left decreases.
/// A click without dragging still edits the text (focus and select all). Shift scrubs ten times faster.
/// Once the user has clicked into the box or typed in it, it behaves as a plain text box until it loses focus, so the
/// caret and selection work normally. Focus alone (a dialog that just opened, the Tab key) does not prevent dragging.
/// </summary>
public static class DragScrub
{
    private const double Threshold = 3;      // pixels before a press becomes a drag
    private const double PixelsPerStep = 2;  // pointer travel for one increment

    public static void Attach(TextBox box, Func<double> getValue, Action<double> setValue, double increment)
    {
        Point start = default;
        double lastX = 0, pending = 0;
        bool pressed = false, dragging = false, editing = false;
        var scrubCursor = new Cursor(StandardCursorType.SizeWestEast);
        var textCursor = new Cursor(StandardCursorType.Ibeam);

        void UpdateCursor() => box.Cursor = editing ? textCursor : scrubCursor;
        UpdateCursor();
        if (ToolTip.GetTip(box) is null) ToolTip.SetTip(box, "Drag left or right to change (Shift: faster). Click to type.");
        void SetEditing(bool value)
        {
            editing = value;
            UpdateCursor();
        }
        box.LostFocus += (_, _) => SetEditing(false);
        box.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.Tab or Key.Enter or Key.Escape)) SetEditing(true);
        }, RoutingStrategies.Tunnel);

        // Tunnel handlers run before the TextBox starts a text selection of its own.
        box.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (editing || !box.IsEnabled) return;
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
                SetEditing(true);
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
