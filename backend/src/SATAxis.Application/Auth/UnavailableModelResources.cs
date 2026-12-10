namespace SATAxis.Application.Auth;

public static class UnavailableModelResources
{
    public static readonly string[] EntityTypes =
    [
        "MatrixGroup", "MatrixTemplate", "MatrixTemplateField", "SecurityMatrix",
        "SecurityMatrixVersion", "SecurityMatrixRow", "SecurityMatrixApproval",
        "MatrixImport", "MatrixImportBatch", "MatrixImportFile", "MatrixImportRow",
        "MatrixImportChange", "MatrixImportWarning", "MatrixImportCommit", "SoDRule", "SoDViolation"
    ];

    public static bool Contains(string? entityType) =>
        entityType is not null && EntityTypes.Contains(entityType, StringComparer.OrdinalIgnoreCase);

    public static bool ContainsPermission(string key) =>
        Contains(key.Split('.', 2)[0]);
}
