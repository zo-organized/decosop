namespace Library.Domain;

/// <summary>
/// The edit actions an item offers (spec §7.2). They appear only inside the reading pane, once
/// the item is open: selecting a row anywhere (browse, search, lists, bookmarks) only opens the
/// item to read. Nothing starts the Binder editor or a desktop app except one of these.
/// </summary>
public enum ItemActionKind
{
    /// <summary>The Binder page editor.</summary>
    EditPage,

    /// <summary>The file in Word (an SOP waiting for review included: its Word file is still the official copy).</summary>
    EditInWord,

    EditInExcel,
    EditInPowerPoint,
}

public sealed record ItemAction(ItemActionKind Kind, ItemTarget Target);
