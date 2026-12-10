using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessChangeItem(
    Guid Id,
    string Code,
    string Name,
    string Platform
);
