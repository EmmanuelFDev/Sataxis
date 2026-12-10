using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record GovernanceCurrentSysUserDto(
    string Username,
    string DisplayName,
    string Email,
    IReadOnlyList<string> GroupNames,
    IReadOnlyList<string> Roles
);
