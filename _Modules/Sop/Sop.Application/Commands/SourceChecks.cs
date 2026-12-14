using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands;

/// <summary>What the Word original looks like now: its hash, or why it could not be read.</summary>
public sealed record SourceObservation(SourceProblem Problem, string? Hash)
{
    public bool Readable => Problem == SourceProblem.None;

    /// <summary>True when the file was read and has exactly this fingerprint (§6.6: the hash decides, never the modified time).</summary>
    public bool Matches(string? expectedHash) => Readable && SopRecord.SameHash(Hash, expectedHash);
}

/// <summary>Reads Word originals' hashes. File I/O: always call it before opening a write scope.</summary>
internal static class SourceChecks
{
    public static async Task<SourceObservation> ObserveAsync(ISourceFileCatalog catalog, SopRecord sop, CancellationToken ct)
    {
        if (sop.SourceCatalogId is not int catalogId) return new(SourceProblem.NotInCatalog, null);
        SourceFileHash hash;
        try { hash = await catalog.HashAsync(catalogId, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return new(SourceProblem.Unreadable, null); }
        return hash.Status switch
        {
            SourceFileStatus.Missing => new(SourceProblem.Missing, null),
            SourceFileStatus.Unreadable => new(SourceProblem.Unreadable, null),
            _ => new(SourceProblem.None, hash.Sha256?.ToLowerInvariant()),
        };
    }

    /// <summary>The problem to record when the file was read but has another fingerprint than expected.</summary>
    public static SourceProblem ProblemAgainst(SourceObservation seen, string? expectedHash)
        => !seen.Readable ? seen.Problem : seen.Matches(expectedHash) ? SourceProblem.None : SourceProblem.Changed;
}
