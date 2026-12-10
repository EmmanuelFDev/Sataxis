using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record OrganizationUnitUpdateSnapshot
{
    public const string ContractName = "organization-unit-update-v1";
    public string Contract { get; init; } = ContractName;
    public required byte[] RowVersion { get; init; }
    public UpdateIntent? UpdateIntent { get; init; }
    public required string Code { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string Status { get; init; }
    public required long OrganizationUnitTypeId { get; init; }
    public required long? ParentOrganizationUnitId { get; init; }
    public required long? CompanyId { get; init; }
    public required long? ResponsiblePersonId { get; init; }

    public static OrganizationUnitUpdateSnapshot Capture(OrganizationUnit unit) => new()
    {
        RowVersion = unit.RowVersion.ToArray(),
        Code = unit.Code,
        Name = unit.Name,
        Description = unit.Description,
        Status = unit.Status,
        OrganizationUnitTypeId = unit.OrganizationUnitTypeId,
        ParentOrganizationUnitId = unit.ParentOrganizationUnitId,
        CompanyId = unit.CompanyId,
        ResponsiblePersonId = unit.ResponsiblePersonId
    };

    public static string PublicPropertyName(string property) => property == nameof(ParentOrganizationUnitId)
        ? "parentId" : System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(property);

    public void ApplyTo(OrganizationUnit unit)
    {
        unit.Code = Code;
        unit.Name = Name;
        unit.Description = Description;
        unit.Status = Status;
        unit.OrganizationUnitTypeId = OrganizationUnitTypeId;
        unit.ParentOrganizationUnitId = ParentOrganizationUnitId;
        unit.CompanyId = CompanyId;
        unit.ResponsiblePersonId = ResponsiblePersonId;
    }
}
