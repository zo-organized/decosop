using Core.Application.Messaging;
using Library.Application.Abstractions;
using Library.Domain;

namespace Library.Application.Commands.PreparePreview;

/// <summary>
/// Rechecks the plan (the file or the converter may have gone since the pane was read), then runs
/// the converter. The result is the plan to show: the PDF, or why there is none.
/// </summary>
public sealed class PreparePreviewCommandHandler(ILibraryCatalog catalog, IFilePreviews previews)
    : ICommandHandler<PreparePreviewCommand, PreviewPlan>
{
    public async Task<PreviewPlan> HandleAsync(PreparePreviewCommand command, CancellationToken ct = default)
    {
        if (await catalog.GetFileAsync(command.Area, command.FileId, ct) is not { } file)
            return PreviewPlan.Unavailable(PreviewProblem.SourceMissing);

        var plan = FilePreviews.Plan(FileKinds.FromFileName(file.FileName),
            await previews.SourceExistsAsync(command.Area, file.RelativePath, ct), previews.ConverterAvailable);
        if (plan.Kind != PreviewKind.ConvertedPdf) return plan;

        return FilePreviews.AfterConversion(await previews.ConvertAsync(command.Area, file, ct));
    }
}
