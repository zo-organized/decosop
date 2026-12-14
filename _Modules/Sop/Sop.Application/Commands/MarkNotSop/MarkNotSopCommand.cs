namespace Sop.Application.Commands.MarkNotSop;

/// <summary>
/// The imported Word file is a form, not an SOP (§6.7): its working copy is hidden and the Word
/// file stays an ordinary Word file, never published and never archived. Only for an unpublished
/// import; <see cref="ExpectedPageVersion"/> is the working copy's version on screen.
/// </summary>
public sealed record MarkNotSopCommand(int SopId, int ExpectedPageVersion, string? By);
