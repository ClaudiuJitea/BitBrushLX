// Shared base for the ports of pyrochild's paint-style tools (Twist, Smudge, Splatter). Those tools draw
// straight into a working copy of the layer (QueuedToolRenderer.Surface) and keep a history stack of
// strokes; this base owns the working copy and records, per stroke, the pixels before and after it within
// the stroke's bounds, which is all undo and redo need.

using BitBrush.Core;
using BitBrush.Imaging;

namespace BitBrush.Plugins.Ports.Common;

internal abstract class PaintToolSession : IInteractiveEffectSession
{
    private readonly Surface _before;
    private readonly List<(RectI Bounds, Surface Before, Surface After)> _history = new();
    private int _historyIndex;
    private RectI _strokeBounds = RectI.Empty;
    private bool _stroking;

    protected PaintToolSession(Surface source)
    {
        Working = source.Clone();
        _before = source.Clone();
    }

    /// <summary>The layer as painted so far; tools read and write it directly.</summary>
    protected Surface Working { get; }

    protected int Width => Working.Width;
    protected int Height => Working.Height;

    public virtual string ModeId { get; set; } = string.Empty;

    public abstract void Configure(EffectConfig config);

    public virtual double ViewScale { get; set; } = 1;

    /// <summary>Begin a stroke; returns the pixels it changed.</summary>
    protected abstract RectI OnDown(int x, int y, bool alternate);

    /// <summary>Continue a stroke (only called while one is in progress).</summary>
    protected abstract RectI OnMove(int x, int y);

    /// <summary>The button is held still.</summary>
    protected virtual RectI OnHold() => RectI.Empty;

    /// <summary>The button was released; returns any last pixels changed.</summary>
    protected virtual RectI OnUp() => RectI.Empty;

    /// <summary>The pointer moved with no button held.</summary>
    protected virtual RectI OnHover(int x, int y) => RectI.Empty;

    public RectI PointerDown(int x, int y) => PointerDown(x, y, false);

    public RectI PointerDown(int x, int y, bool alternate)
    {
        _stroking = true;
        _strokeBounds = RectI.Empty;
        return Track(OnDown(x, y, alternate));
    }

    public RectI PointerMove(int x, int y) => _stroking ? Track(OnMove(x, y)) : OnHover(x, y);

    public RectI PointerHold() => _stroking ? Track(OnHold()) : RectI.Empty;

    public void PointerUp()
    {
        if (!_stroking) return;
        Track(OnUp());
        _stroking = false;
        if (_strokeBounds.IsEmpty) return;

        if (_historyIndex < _history.Count)
        {
            foreach (var item in _history.Skip(_historyIndex)) { item.Before.Dispose(); item.After.Dispose(); }
            _history.RemoveRange(_historyIndex, _history.Count - _historyIndex);
        }
        var bounds = _strokeBounds;
        _history.Add((bounds, _before.Clone(bounds), Working.Clone(bounds)));
        _historyIndex++;
        _before.CopyRectFrom(Working, bounds, bounds.X, bounds.Y);
        _strokeBounds = RectI.Empty;
    }

    private RectI Track(RectI dirty)
    {
        dirty = dirty.Intersect(Working.Bounds);
        _strokeBounds = _strokeBounds.Union(dirty);
        return dirty;
    }

    public bool CanUndo => _historyIndex > 0;
    public bool CanRedo => _historyIndex < _history.Count;

    public RectI Undo()
    {
        if (!CanUndo) return RectI.Empty;
        var item = _history[--_historyIndex];
        Working.CopyRectFrom(item.Before, new RectI(0, 0, item.Bounds.Width, item.Bounds.Height), item.Bounds.X, item.Bounds.Y);
        _before.CopyRectFrom(item.Before, new RectI(0, 0, item.Bounds.Width, item.Bounds.Height), item.Bounds.X, item.Bounds.Y);
        return item.Bounds;
    }

    public RectI Redo()
    {
        if (!CanRedo) return RectI.Empty;
        var item = _history[_historyIndex++];
        Working.CopyRectFrom(item.After, new RectI(0, 0, item.Bounds.Width, item.Bounds.Height), item.Bounds.X, item.Bounds.Y);
        _before.CopyRectFrom(item.After, new RectI(0, 0, item.Bounds.Width, item.Bounds.Height), item.Bounds.X, item.Bounds.Y);
        return item.Bounds;
    }

    public virtual void Render(Surface destination, RectI roi, bool showFrozenTint)
    {
        roi = roi.Intersect(destination.Bounds).Intersect(Working.Bounds);
        if (!roi.IsEmpty) destination.CopyRectFrom(Working, roi, roi.X, roi.Y);
    }

    public virtual byte[] SaveState() => Array.Empty<byte>();

    public virtual RectI LoadState(ReadOnlySpan<byte> state) => RectI.Empty;

    public virtual void Dispose()
    {
        foreach (var item in _history) { item.Before.Dispose(); item.After.Dispose(); }
        _history.Clear();
        Working.Dispose();
        _before.Dispose();
    }

    /// <summary>pyrochild's RoundBrush.CreateBrush: a diameter² strength mask with centre/edge strengths and a hole.</summary>
    public static float[] RoundBrush(int diameter, float centerStrength, float edgeStrength, float holeRatio)
    {
        var array = new float[diameter * diameter];
        float num = diameter / 2f - 1f;
        float num2 = num * holeRatio - 1f;
        float num3 = 1f / (num - num2);
        int k = 0;
        for (int i = 0; i < diameter; i++)
        {
            float num4 = i - num;
            float num5 = num4 * num4;
            for (int j = 0; j < diameter; j++, k++)
            {
                float num6 = j - num;
                float num7 = (float)Math.Sqrt(num6 * num6 + num5);
                float num8 = (num7 - num2) * num3;
                if (num7 < num && num7 >= num2) array[k] = centerStrength + (edgeStrength - centerStrength) * num8;
                else if (num7 <= num + 1f && num7 >= num) array[k] = edgeStrength * (num + 1f - num7);
                else if (num7 < num2 && num7 >= num2 - 1f) array[k] = centerStrength * (1f - num2 + num7);
            }
        }
        return array;
    }
}
