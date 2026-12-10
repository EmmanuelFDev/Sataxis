namespace SATAxis.Application.Operations;

public sealed class OrganizationNodeCommand
{
    public string? Type { get; set; }
    public Guid? Id { get; set; }
    public string? Name { get; set; }
    public string? Code { get; set; }
    public string? Status { get; set; }
    public string? Description { get; set; }
    public string? ParentSourceType { get; set; }
    public Guid? ParentId { get; set; }
    public Guid? CompanyId { get; set; }
    public Guid? OrganizationUnitTypeId { get; set; }
    public Guid? ResponsiblePersonId { get; set; }
    public string? OperationReason { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
