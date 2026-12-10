using System;
using System.Collections.Generic;
using System.Linq;
using SAP.Middleware.Connector;
using SATAxis.Sap.Contracts;

namespace SATAxis.Sap.Bridge;

/// <summary>Contexto local de la llamada. No retiene destinos, funciones ni credenciales en el diagnóstico.</summary>
internal sealed class SapNcoCall
{
    private readonly SapBridgeRequest request;
    private readonly SapBridgeResponse response;
    private string rfc = "";
    private string table = "";
    private string phase = "Preparar conexión SAP";

    internal SapNcoCall(SapBridgeRequest request, SapBridgeResponse response)
    { this.request = request; this.response = response; }

    internal IRfcFunction Create(RfcDestination destination, string name, string tableName = "")
    {
        rfc = name; table = tableName; phase = "Preparar RFC (incluye consulta de metadatos)";
        try { return destination.Repository.CreateFunction(name); }
        catch (Exception error) { Capture(error); throw; }
    }

    internal void Invoke(IRfcFunction function, RfcDestination destination)
    {
        phase = "Ejecutar RFC";
        try { function.Invoke(destination); }
        catch (Exception error) { Capture(error); throw; }
        phase = "Interpretar respuesta del RFC";
    }

    internal SapReturnMessage ReadReturn(IRfcStructure row) => new SapReturnMessage
    {
        Type = row.GetString("TYPE"), Id = row.GetString("ID"), Number = row.GetString("NUMBER"),
        Message = Clean(row.GetString("MESSAGE"))
    };

    internal void CaptureReturn(IEnumerable<SapReturnMessage> messages)
    {
        var errors = messages.Where(m => m.Type != "" && m.Type != "S" && m.Type != "I").ToArray();
        if (errors.Length == 0) return;
        response.Diagnostic = Diagnostic(string.Join(" | ", errors.Select(m => m.Message)),
            string.Join(", ", errors.Select(m => m.Id + "-" + m.Number)), "Respuesta BAPI");
    }

    internal void Capture(Exception error)
    {
        // Conservar la causa de la llamada aunque falle después el cierre del contexto.
        if (response.Diagnostic != null) return;
        var messages = new List<string>();
        var codes = new List<string>();
        for (var current = error; current != null; current = current.InnerException)
        {
            messages.Add(current.Message);
            if (current is RfcAbapException abap) codes.Add(abap.Key);
            else if (current is RfcAbapRuntimeException runtime) codes.Add(runtime.Key);
            else if (current is RfcLogonException logon) codes.Add(logon.Key);
        }
        response.Diagnostic = Diagnostic(string.Join(" → ", messages), string.Join(", ", codes.Distinct()), error.GetType().FullName ?? "");
    }

    private SapFailureDiagnostic Diagnostic(string message, string code, string type) => new SapFailureDiagnostic
    {
        Operation = SapBridgeProtocol.OperationLabel(request.Operation), RfcName = rfc, TableName = table, Phase = phase,
        Message = Clean(message), NativeCode = Clean(code), TechnicalErrorType = type
    };

    private string Clean(string value) => SapDiagnosticSanitizer.Clean(value, request.Connection?.Password ?? "", request.Connection?.Username ?? "");

}
