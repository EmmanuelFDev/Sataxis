namespace SATAxis.Application.Operations;

/// <summary>Una asignación de Usuario, con su identidad y restricciones autoritativas.</summary>
public sealed record SysUserAssignmentState(Guid Id, string Username, string DisplayName, string Email,
    bool IsActive, bool IsSystemAssignment, string Source, bool CanManage);
