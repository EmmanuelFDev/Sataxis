using System;
using System.Collections.Generic;
using System.Linq;
using SAP.Middleware.Connector;
using SATAxis.Sap.Contracts;

namespace SATAxis.Sap.Bridge;

/// <summary>Lista fija de metadatos y muestras. Nunca invoca las funciones de escritura que inspecciona.</summary>
internal static class SapNcoCompatibilityProbe
{
    internal static SapBridgeResponse Execute(RfcDestination destination, SapBridgeResponse response)
    {
        destination.Ping();
        response.ConnectionVerified = true;
        var attributes = destination.SystemAttributes;
        var checks = new List<SapCompatibilityCheck>();
        foreach (var name in SapRfcCompatibilityContract.Functions)
            Check("RFC:" + name, () => {
                // CreateFunction sólo obtiene metadatos; no ejecutar Invoke para estas funciones.
                var metadata = destination.Repository.CreateFunction(name).Metadata;
                var actual = new List<SapRfcFieldDescription>();
                for (var i = 0; i < metadata.ParameterCount; i++)
                {
                    var parameter = metadata[i];
                    actual.Add(new SapRfcFieldDescription { Path = parameter.Name, DataType = parameter.DataType.ToString(),
                        Length = parameter.NucLength, Direction = parameter.Direction.ToString() });
                    var structure = parameter.DataType == RfcDataType.TABLE ? parameter.ValueMetadataAsTableMetadata.LineType
                        : parameter.DataType == RfcDataType.STRUCTURE ? parameter.ValueMetadataAsStructureMetadata : null;
                    if (structure == null) continue;
                    for (var j = 0; j < structure.FieldCount; j++)
                    {
                        var field = structure[j];
                        actual.Add(new SapRfcFieldDescription { Path = parameter.Name + "." + field.Name,
                            DataType = field.DataType.ToString(), Length = field.NucLength });
                    }
                }
                return SapRfcCompatibilityContract.Validate(name, actual);
            }, "Metadatos compatibles. Ejecución y permisos de escritura sin verificar.");

        Sample("USR02", "", new[] { "BNAME" }, new[] { 12 });
        Sample("AGR_DEFINE", "", new[] { "AGR_NAME" }, new[] { 30 });
        Sample("AGR_FLAGS", "FLAG_TYPE = 'COLL_AGR'", new[] { "AGR_NAME", "FLAG_VALUE" }, new[] { 30, 32 });
        Sample("AGR_AGRS", "", new[] { "AGR_NAME", "CHILD_AGR" }, new[] { 30, 30 });
        Sample("AGR_USERS", "", new[] { "AGR_NAME", "FROM_DAT", "TO_DAT", "ORG_FLAG", "COL_FLAG", "EXCLUDE" }, new[] { 30, 8, 8, 1, 1, 1 });

        response.Compatibility = new SapCompatibilityReport { BackendRelease = attributes.PartnerRelease,
            KernelRelease = attributes.KernelRelease, PartnerCodePage = attributes.PartnerCodePage, Checks = checks.ToArray() };
        response.Success = checks.All(x => x.Passed);
        response.ErrorCode = response.Success ? "" : "CompatibilityPrerequisiteFailed";
        response.Message = response.Success ? "Metadatos y muestras de lectura compatibles. No acredita escritura, inventario completo ni aceptación del destino."
            : "Hay requisitos de compatibilidad o lectura sin confirmar. No se envió ninguna escritura.";
        return response;

        void Sample(string table, string filter, string[] fields, int[] widths) => Check("TABLE:" + table, () => {
            // Un máximo de una fila y los campos usados por el producto. No exportar sus valores.
            SapNcoRoleOperations.ReadInventoryTable(destination, table, filter, 1, fields, widths, requireComplete: false);
            return "";
        }, "Lectura y estructura comprobadas con un máximo de una fila. No acredita inventario completo.");

        void Check(string id, Func<string> inspect, string success)
        {
            var check = new SapCompatibilityCheck { Id = id };
            try
            {
                var error = inspect();
                check.Passed = error.Length == 0;
                check.ErrorCode = check.Passed ? "" : "IncompatibleStructure";
                check.Message = check.Passed ? success : error;
            }
            catch (RfcAbapBaseException error)
            {
                var key = error is RfcAbapException abap ? abap.Key
                    : error is RfcAbapRuntimeException runtime ? runtime.Key : "";
                check.ErrorCode = key == "RFC_NO_AUTHORITY" || key == "NOT_AUTHORIZED" ? "AuthorizationRejected" : "SapMetadataOrReadRejected";
                check.TechnicalErrorType = error.GetType().FullName ?? "";
                check.Message = "SAP no permitió completar esta comprobación. Revisar disponibilidad y autorizaciones del destino.";
            }
            catch (Exception error) when (error is RfcInvalidParameterException || error is InvalidOperationException || error is ArgumentException)
            {
                check.ErrorCode = "IncompatibleStructure";
                check.TechnicalErrorType = error.GetType().FullName ?? "";
                check.Message = "La estructura obtenida no coincide con los campos que usa el conector.";
            }
            // Una falla de conexión/autenticación sale al manejador común; no continuar abriendo destinos.
            checks.Add(check);
        }
    }
}
