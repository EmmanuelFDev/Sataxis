using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutMatrixGroupRequest : PutRequest
{
    [JsonRequired, Required(ErrorMessage = "El nombre es obligatorio."), MaxLength(240)]
    public string Name { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true)]
    public string Description { get; init; } = string.Empty;

    public static PutMatrixGroupRequest From(MatrixGroup value) => new()
    {
        RowVersion = value.RowVersion.ToArray(), Name = value.Name, Description = value.Description
    };
    public static PutMatrixGroupRequest From(MatrixGroupResponse value) => new()
    { RowVersion = value.RowVersion.ToArray(), Name = value.Name, Description = value.Description };
}
