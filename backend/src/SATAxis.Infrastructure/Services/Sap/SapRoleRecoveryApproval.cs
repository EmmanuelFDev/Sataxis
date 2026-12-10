namespace SATAxis.Infrastructure.Services.Sap;

/// <summary>Confirmación humana conservada por el servidor al solicitar la lectura de recuperación.</summary>
internal sealed record SapRoleRecoveryApproval(Guid AttemptId, Guid ConfirmingSysUserId,
    DateTimeOffset ConfirmedAt, string Comment, string EvidenceReference);
