namespace SATAxis.Application.Operations;

public sealed class GovernancePolicyChangeBlockedException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);
