using Library.Domain;

namespace Library.Application.Commands.PreparePreview;

/// <summary>
/// Makes an Office file's PDF preview (or reuses the one already made), so the reading pane can
/// show it. It writes only the preview cache; the file itself is never changed or opened.
/// </summary>
public sealed record PreparePreviewCommand(LibraryArea Area, int FileId);
