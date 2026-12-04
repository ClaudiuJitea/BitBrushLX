using BitBrush.Core;

namespace BitBrush.Imaging;

/// <summary>
/// One paint tool offered by an <see cref="IInteractiveEffect"/>. The host draws these in a vertical
/// palette, top to bottom in the order given, and sets <see cref="IInteractiveEffectSession.ModeId"/>
/// when one is picked.
/// </summary>
/// <param name="Id">Stable identifier passed back to the session.</param>
/// <param name="Name">Tooltip / accessible name.</param>
/// <param name="IconPng">Optional 16×16 PNG shown on the palette button.</param>
/// <param name="IconId">Optional id of one of the host's own theme-aware vector icons; preferred over <paramref name="IconPng"/>.
/// The host falls back to the name's initial when neither is available.</param>
public sealed record ToolEffectMode(string Id, string Name, byte[]? IconPng = null, string? IconId = null);

/// <summary>A check box in the toolbar (Smoothing, Anti-alias, Show grid…).</summary>
public sealed record ToolEffectToggleSetting(string PropertyName, string Label);

/// <summary>A colour swatch in the toolbar; clicking it opens the host's colour picker.</summary>
public sealed record ToolEffectColorSetting(string PropertyName, string Label);

/// <summary>A small integer field with decrease/increase buttons (grid columns, grid rows…).</summary>
/// <param name="DecreaseIconId">Host vector icon id for the decrease button ("minus" when null).</param>
/// <param name="IncreaseIconId">Host vector icon id for the increase button ("add" when null).</param>
public sealed record ToolEffectNumberSetting(string PropertyName, string Label, int Minimum, int Maximum,
    string DecreaseTip = "Decrease", string IncreaseTip = "Increase", string? DecreaseIconId = null, string? IncreaseIconId = null);

/// <summary>
/// The brush-size control in an interactive effect's toolbar: an editable number with a preset drop-down.
/// </summary>
/// <param name="PropertyName">Property on the effect that holds the current size in pixels.</param>
/// <param name="Label">Text shown before the control.</param>
/// <param name="Presets">Values offered in the drop-down, in the original tool's order.</param>
public sealed record ToolEffectSizeSetting(string PropertyName, string Label, IReadOnlyList<int> Presets);

/// <summary>
/// A 0–1 slider drawn as a filled percentage bar, matching the original tools' Pressure / Density
/// controls. <paramref name="Minimum"/> is the lowest value the bar can be dragged to.
/// </summary>
public sealed record ToolEffectPercentSetting(string PropertyName, string Label, double Minimum = 0.0);

/// <summary>
/// Declarative description of an interactive effect's shell. The host owns the window, toolbar, palette
/// and canvas; the effect owns only the maths and reacts to pointer events.
/// </summary>
public sealed class ToolEffectLayout
{
    /// <summary>Window title, e.g. "Liquify by pyrochild". Empty means the effect's name.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Paint tools, in palette order (top to bottom).</summary>
    public required IReadOnlyList<ToolEffectMode> Modes { get; init; }

    /// <summary>The brush-size control, or null for tools without a brush.</summary>
    public ToolEffectSizeSetting? Size { get; init; }

    /// <summary>Integer fields after the size control, in order.</summary>
    public IReadOnlyList<ToolEffectNumberSetting> Numbers { get; init; } = Array.Empty<ToolEffectNumberSetting>();

    /// <summary>Check boxes after the percentage bars, in order.</summary>
    public IReadOnlyList<ToolEffectToggleSetting> Toggles { get; init; } = Array.Empty<ToolEffectToggleSetting>();

    /// <summary>Colour swatches after the check boxes, in order.</summary>
    public IReadOnlyList<ToolEffectColorSetting> Colors { get; init; } = Array.Empty<ToolEffectColorSetting>();

    /// <summary>True when a right-button drag is a stroke with its own meaning (Twist turns the other way).</summary>
    public bool UsesRightButton { get; init; }

    /// <summary>Milliseconds between <see cref="IInteractiveEffectSession.PointerHold"/> calls while a button is held (the original canvas's MouseHoldInterval).</summary>
    public int HoldIntervalMs { get; init; } = 50;

    /// <summary>Text shown in the dialog's status line while idle.</summary>
    public string Hint { get; init; } = string.Empty;

    /// <summary>Percentage bars after the size control, in order (Pressure, Density, …).</summary>
    public IReadOnlyList<ToolEffectPercentSetting> Percentages { get; init; } = Array.Empty<ToolEffectPercentSetting>();

    /// <summary>True when the session can save and load its warp mesh to a file.</summary>
    public bool SupportsStateFiles { get; init; }

    /// <summary>File extension without the dot, e.g. "msh".</summary>
    public string StateFileExtension { get; init; } = "dat";

    /// <summary>Human name of the state file type used in the file dialog.</summary>
    public string StateFileDescription { get; init; } = "Tool state";

    /// <summary>Suggested file name without extension.</summary>
    public string StateFileDefaultName { get; init; } = "state";

    // Optional toolbar artwork. The host draws neutral glyphs when these are null.
    public byte[]? WindowIconPng { get; init; }
    public byte[]? LoadIconPng { get; init; }
    public byte[]? SaveIconPng { get; init; }
    public byte[]? UndoIconPng { get; init; }
    public byte[]? RedoIconPng { get; init; }
    public byte[]? ZoomInIconPng { get; init; }
    public byte[]? ZoomOutIconPng { get; init; }
    public byte[]? SizeUpIconPng { get; init; }
    public byte[]? SizeDownIconPng { get; init; }
}

/// <summary>
/// An effect that cannot be expressed as a single Render call because the user paints directly on the
/// picture: drags warp pixels, holding still keeps working, and the result is only known when the dialog
/// closes. The host opens its interactive dialog instead of the generic property sheet.
///
/// <para>These effects are excluded from "Repeat last effect", because a repeat would have no pointer
/// stroke to replay. <see cref="IEffect.Render"/> must still be implemented and should be a no-op copy
/// rather than a guessed-at automatic stroke.</para>
/// </summary>
public interface IInteractiveEffect : IEffect
{
    ToolEffectLayout Interaction { get; }

    IInteractiveEffectSession CreateSession(Surface source);
}

/// <summary>
/// Stateful editing session behind one interactive dialog. All members are called on the UI thread;
/// <see cref="Render"/> may be called for a dirty rectangle after every pointer event, so it must only
/// read the accumulated state and write into the supplied destination surface.
/// </summary>
public interface IInteractiveEffectSession : IDisposable
{
    /// <summary>Currently selected <see cref="ToolEffectMode.Id"/>.</summary>
    string ModeId { get; set; }

    /// <summary>Apply the dialog's current property values. Called before each pointer action.</summary>
    void Configure(EffectConfig config);

    /// <summary>
    /// True when a settings change alters what <see cref="Render"/> draws even without a stroke (a grid overlay,
    /// a grid size): the host then repaints the whole picture after <see cref="Configure"/>.
    /// </summary>
    bool RedrawOnConfigure => false;

    /// <summary>Screen pixels per document pixel, set by the host whenever the zoom changes. Lets tools size on-screen handles.</summary>
    double ViewScale { get => 1; set { } }

    /// <summary>Begin a stroke and return the document rectangle that must be repainted.</summary>
    RectI PointerDown(int x, int y);

    /// <summary>
    /// Begin a stroke with the secondary (right) mouse button when <paramref name="alternate"/> is true. Only
    /// called for layouts with <see cref="ToolEffectLayout.UsesRightButton"/>; defaults to a normal stroke.
    /// </summary>
    RectI PointerDown(int x, int y, bool alternate) => PointerDown(x, y);

    /// <summary>
    /// Continue a stroke, or merely track the pointer when no button is held. Returns the rectangle that
    /// must be repainted (empty when the pointer is only hovering).
    /// </summary>
    RectI PointerMove(int x, int y);

    /// <summary>
    /// Repeat a dab where the pointer is resting. The host calls this on a short timer while the button is
    /// held, which is what makes a twist/blob keep building up under a stationary pointer.
    /// </summary>
    RectI PointerHold();

    /// <summary>End the stroke and commit one undo step.</summary>
    void PointerUp();

    bool CanUndo { get; }
    bool CanRedo { get; }

    /// <summary>Undo the last stroke and return the rectangle that must be repainted.</summary>
    RectI Undo();

    /// <summary>Redo the next stroke and return the rectangle that must be repainted.</summary>
    RectI Redo();

    /// <summary>
    /// Warp <c>source</c> through the accumulated mesh into <paramref name="destination"/> for
    /// <paramref name="roi"/> only. When <paramref name="showFrozenTint"/> is true, protected pixels are
    /// drawn with the pink tint the original used; the final applied image must be rendered with false.
    /// </summary>
    void Render(Surface destination, RectI roi, bool showFrozenTint);

    /// <summary>Serialize the mesh. Only called when <see cref="ToolEffectLayout.SupportsStateFiles"/>.</summary>
    byte[] SaveState();

    /// <summary>Replace the mesh from serialized data and return the rectangle that must be repainted.</summary>
    RectI LoadState(ReadOnlySpan<byte> state);
}
