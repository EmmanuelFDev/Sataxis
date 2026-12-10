namespace SATAxis.Application.Operations;

public sealed class AccessDeviationPageQuery
{
    public string View { get; set; } = "pending";
    public bool Unique { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public string? Search { get; set; }
    public string? Status { get; set; }
    public string? Severity { get; set; }
    public string? Category { get; set; }
    public Guid? CompanyId { get; set; }
    public Guid? PersonId { get; set; }
    public Guid? BusinessApplicationId { get; set; }
    public Guid? CampaignId { get; set; }
    public Guid? RunId { get; set; }
    public Guid? CaseId { get; set; }
    public Guid[]? DeviationIds { get; set; }
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
    public string Sort { get; set; } = "createdAt";
    public string Direction { get; set; } = "desc";
}
