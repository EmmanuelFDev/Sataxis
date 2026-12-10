using System;
using System.Runtime.CompilerServices;
using System.Threading;
using SATAxis.Sap.Contracts;

namespace SATAxis.Sap.Bridge;

internal static class Program
{
    private static int Main()
    {
        SapBridgeRequest? request = null;
        var response = new SapBridgeResponse { ErrorCode = "InvalidRequest", Message = "La solicitud al auxiliar SAP no es válida." };
        try
        {
            using (var input = Console.OpenStandardInput())
                request = SapBridgeProtocol.ReadAsync<SapBridgeRequest>(input).GetAwaiter().GetResult();
            response.RequestId = request.RequestId;
            response.Operation = request.Operation;
            if (request.ProtocolVersion != SapBridgeProtocol.Version || !Guid.TryParseExact(request.RequestId, "N", out _)
                || !SapBridgeProtocol.IsSupportedOperation(request.Operation))
                throw new ArgumentException("La versión u operación solicitada no está admitida.");
            // Registrar el resolver antes del primer método que referencia tipos del proveedor.
            SapNcoAssemblyLoader.Configure();
            response = Execute(request);
        }
        catch (Exception error)
        {
            response.Success = false;
            response.ErrorCode = request == null || error is ArgumentException ? "InvalidRequest" : "DependencyUnavailable";
            response.Message = response.ErrorCode == "InvalidRequest" ? "La versión u operación de la solicitud SAP no está admitida." : "No se pudo iniciar NCo. Revise el paquete, su runtime y sus dependencias nativas.";
            response.TechnicalErrorType = error.GetType().FullName ?? "";
            // Nunca emitir error.Message, stack ni el pedido con credenciales en stdout/stderr.
        }
        finally { if (request?.Connection != null) request.Connection.Password = ""; }
        try
        {
            using var output = Console.OpenStandardOutput();
            SapBridgeProtocol.WriteAsync(output, response, CancellationToken.None).GetAwaiter().GetResult();
        }
        catch { return 2; }
        return 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static SapBridgeResponse Execute(SapBridgeRequest request) => SapNcoRoleOperations.Execute(request);
}
