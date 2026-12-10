namespace SATAxis.Application.Common;

/// <summary>Conflicto funcional definitivo; un reintento técnico no lo resuelve.</summary>
public sealed class PersonFunctionConflictException(string message) : InvalidOperationException(message);
