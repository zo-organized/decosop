namespace Sop.Application.Commands.DeclineSourceChange;

/// <summary>
/// After go-live someone changed an Official SOP's Word file, and the reviewer decides the
/// official page stays as it is (§6.6). A reason is required. The page and its official versions
/// are untouched; the declined Word fingerprint becomes the one archived against.
/// </summary>
public sealed record DeclineSourceChangeCommand(
    int SopId, string ObservedWordHash, int ExpectedPageVersion, string Reason, string? By, string OperationId);
