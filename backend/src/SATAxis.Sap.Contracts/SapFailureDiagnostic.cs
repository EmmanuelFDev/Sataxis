using System.Runtime.Serialization;

namespace SATAxis.Sap.Contracts;

/// <summary>Evidencia depurada del fallo; nunca incluye parámetros de conexión ni del RFC.</summary>
[DataContract]
public sealed class SapFailureDiagnostic
{
    [DataMember] public string Operation { get; set; } = "";
    [DataMember] public string RfcName { get; set; } = "";
    [DataMember] public string Phase { get; set; } = "";
    [DataMember] public string TableName { get; set; } = "";
    [DataMember] public string NativeCode { get; set; } = "";
    [DataMember] public string Message { get; set; } = "";
    [DataMember] public string TechnicalErrorType { get; set; } = "";
}
