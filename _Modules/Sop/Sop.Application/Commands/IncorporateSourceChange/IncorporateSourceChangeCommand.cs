namespace Sop.Application.Commands.IncorporateSourceChange;

/// <summary>
/// After go-live someone changed an Official SOP's Word file (§6.6): the reviewer brings the
/// change into the official page. <see cref="ObservedWordHash"/> is the Word revision compared;
/// <see cref="ExpectedPageVersion"/> the official page version it was compared with;
/// <see cref="Html"/> the reviewer's edited page (sanitised by the host). Records a real official
/// edit and the Word fingerprint it reconciles, together. <see cref="OperationId"/> makes a retry safe.
/// </summary>
public sealed record IncorporateSourceChangeCommand(
    int SopId, string ObservedWordHash, int ExpectedPageVersion, string Title, string Html, string? By, string OperationId);
