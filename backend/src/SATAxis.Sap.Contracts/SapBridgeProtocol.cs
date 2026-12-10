using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SATAxis.Sap.Contracts;

/// <summary>Un mensaje JSON con longitud prefijada por dirección y proceso. Sin tipos de SAP.</summary>
public static class SapBridgeProtocol
{
    public const int Version = 1;
    public const int MaximumMessageBytes = 1024 * 1024;
    public const string Probe = "Probe";
    public const string TestConnection = "TestConnection";
    public const string ReadUserRoles = "ReadUserRoles";
    public const string PreviewUserRoles = "PreviewUserRoles";
    public const string ReadAccountNames = "ReadAccountNames";
    public const string ReadRoleCatalog = "ReadRoleCatalog";
    public const string ReadUserRoleInventory = "ReadUserRoleInventory";
    public const string ApplyUserRoles = "ApplyUserRoles";
    public const string InspectCompatibility = "InspectCompatibility";
    public const string NcoDirectoryEnvironmentVariable = "SATAXIS_SAP_NCO_DIRECTORY";

    public static string OperationLabel(string operation) => operation == PreviewUserRoles ? "Consultar muestra de cuentas y roles SAP"
        : operation == ReadAccountNames ? "Consultar cuentas SAP"
        : operation == ReadRoleCatalog ? "Consultar catálogo de roles SAP"
        : operation == ApplyUserRoles ? "Modificar asignaciones de roles SAP"
        : operation == TestConnection ? "Probar conexión SAP"
        : operation == InspectCompatibility ? "Verificar compatibilidad SAP"
        : operation == Probe ? "Comprobar carga de NCo"
        : "Consultar roles SAP";

    public static bool IsReadOperation(string operation) => operation == Probe || operation == TestConnection || operation == ReadUserRoles || operation == PreviewUserRoles || operation == ReadAccountNames || operation == ReadRoleCatalog || operation == ReadUserRoleInventory || operation == InspectCompatibility;
    public static bool IsSupportedOperation(string operation) => IsReadOperation(operation) || operation == ApplyUserRoles;

    public static async Task WriteAsync<T>(Stream stream, T value, CancellationToken cancellationToken = default)
    {
        using (var data = new MemoryStream())
        {
            try
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(data, value);
                if (data.Length > MaximumMessageBytes) throw new InvalidDataException("El mensaje SAP supera el tamaño permitido.");
                var length = (int)data.Length;
                var header = new[] { (byte)length, (byte)(length >> 8), (byte)(length >> 16), (byte)(length >> 24) };
                await stream.WriteAsync(header, 0, header.Length, cancellationToken).ConfigureAwait(false);
                await stream.WriteAsync(data.GetBuffer(), 0, length, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            finally { Array.Clear(data.GetBuffer(), 0, (int)data.Length); }
        }
    }

    public static async Task<T> ReadAsync<T>(Stream stream, CancellationToken cancellationToken = default)
    {
        var header = new byte[4];
        await ReadExactlyAsync(stream, header, cancellationToken).ConfigureAwait(false);
        var length = header[0] | header[1] << 8 | header[2] << 16 | header[3] << 24;
        if (length <= 0 || length > MaximumMessageBytes) throw new InvalidDataException("La longitud del mensaje SAP no es válida.");
        var bytes = new byte[length];
        try
        {
            await ReadExactlyAsync(stream, bytes, cancellationToken).ConfigureAwait(false);
            using (var data = new MemoryStream(bytes, writable: false))
                return (T)(new DataContractJsonSerializer(typeof(T)).ReadObject(data)
                    ?? throw new InvalidDataException("El mensaje SAP está vacío."));
        }
        finally { Array.Clear(bytes, 0, bytes.Length); }
    }

    private static async Task ReadExactlyAsync(Stream stream, byte[] bytes, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < bytes.Length)
        {
            var read = await stream.ReadAsync(bytes, offset, bytes.Length - offset, cancellationToken).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException("El auxiliar SAP terminó sin un mensaje completo.");
            offset += read;
        }
    }
}
