namespace FollowUpApi.DataContext.Entities;

public sealed class ImportJob : CompanyBaseEntity
{
    public string FileName { get; set; } = "";
    public string FileHash { get; set; } = "";
    public string HeadersJson { get; set; } = "[]";
    public long Version { get; set; } = 1;
}

public sealed class ImportRow : CompanyBaseEntity
{
    public Guid JobId { get; set; }
    public ImportJob Job { get; set; } = null!;
    public int Number { get; set; }
    public string CellsJson { get; set; } = "[]";
    public string RequestJson { get; set; } = "{}";
    public string Decision { get; set; } = "Review";
    public string Status { get; set; } = "Pending";
    public string Error { get; set; } = "";
    public Guid? LeadId { get; set; }
    public long Version { get; set; } = 1;
}

public sealed class DataExportAudit : CompanyBaseEntity
{
    public string FiltersJson { get; set; } = "{}";
    public int RecordCount { get; set; }
    public string Kind { get; set; } = "Enquiries";
}
