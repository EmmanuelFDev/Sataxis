using System.Runtime.Serialization;

namespace SATAxis.Sap.Contracts;

/// <summary>Destino y credenciales en memoria; nunca registrar ni persistir este objeto.</summary>
[DataContract]
public sealed class SapConnectionSettings
{
    [DataMember] public string Mode { get; set; } = "Direct";
    [DataMember] public string ApplicationServer { get; set; } = "";
    [DataMember] public string SystemNumber { get; set; } = "";
    [DataMember] public string MessageServer { get; set; } = "";
    [DataMember] public string MessageServerService { get; set; } = "";
    [DataMember] public string SystemId { get; set; } = "";
    [DataMember] public string LogonGroup { get; set; } = "";
    [DataMember] public string Client { get; set; } = "";
    [DataMember] public string Language { get; set; } = "";
    [DataMember] public string Username { get; set; } = "";
    [DataMember] public string Password { get; set; } = "";
}
