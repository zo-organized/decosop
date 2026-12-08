namespace Library.Domain;

/// <summary>The buttons an item offers (spec §7.2), primary first.</summary>
public enum ItemActionKind
{
    EditPage,
    OpenOriginal,
    OpenInWord,
    OpenInExcel,
    OpenInPowerPoint,
    ViewFile,
}

public sealed record ItemAction(ItemActionKind Kind, ItemTarget Target);
