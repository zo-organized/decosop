using Core.Application.Messaging;
using Sop.Application.Queries.GetChangesSinceSwitch;

namespace DecoSOP.Components.SopWorkflow;

/// <summary>"Changes since switching to Binder" (Appendix A 4.14). The Excel link exports the same filtered rows.</summary>
public sealed class ChangesReportViewModel(IQueryHandler<GetChangesSinceSwitchQuery, ChangesSinceSwitch> query)
{
    public ChangesSinceSwitch? Report { get; private set; }
    public ChangeKind? Kind { get; set; }
    public string Section { get; set; } = "";

    public Task LoadAsync() => LoadAsync(Kind, Section);

    public async Task LoadAsync(ChangeKind? kind, string? section)
    {
        Kind = kind;
        Section = section ?? "";
        Report = await query.HandleAsync(new GetChangesSinceSwitchQuery(kind, string.IsNullOrWhiteSpace(section) ? null : section));
    }

    public string ExportHref
    {
        get
        {
            var q = new List<string>();
            if (Kind is { } k) q.Add($"kind={k}");
            if (!string.IsNullOrWhiteSpace(Section)) q.Add($"section={Uri.EscapeDataString(Section.Trim())}");
            return "/api/sop-changes.xlsx" + (q.Count > 0 ? "?" + string.Join("&", q) : "");
        }
    }
}
