namespace SATAxis.Application.Diagnostics;

public sealed record ExternalOperationErrorContext(
    string Provider,
    string Operation,
    string Target = "",
    Guid? ConnectorId = null,
    Guid? TaskId = null,
    Guid? RunId = null,
    string Phase = "No determinada",
    bool? TransactionRolledBack = null,
    Guid? JobId = null,
    string CorrelationId = "",
    string RfcName = "",
    string TableName = "");
