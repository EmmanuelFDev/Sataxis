using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations;

// Evidencia interna del comando, separada de los atributos mostrados para aprobar.
internal sealed record PersonAssignmentDefinitionEvidence(string Dependencies, PolicyAccessReconciliationScope AccessScope);
