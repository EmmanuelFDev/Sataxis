using SATAxis.Sap.Contracts;

namespace SATAxis.ExternalProcessTestAdapter;

internal static class SapBridgeTestHost
{
    public static async Task<int> RunAsync()
    {
        var request = await SapBridgeProtocol.ReadAsync<SapBridgeRequest>(Console.OpenStandardInput());
        var mode = request.Connection?.ApplicationServer ?? "probe";
        if (mode.StartsWith("lifecycle", StringComparison.Ordinal)) return await SapLifecycleTestHost.RunAsync(request);
        if (mode == "projectionstate")
            mode = await File.ReadAllTextAsync(Path.Combine(Path.GetTempPath(), "SATAxisSapProjection_" + request.Connection!.Username + ".mode"));
        var readingRoles = request.Operation is SapBridgeProtocol.ReadUserRoles or SapBridgeProtocol.ReadUserRoleInventory;
        if (mode.StartsWith("sapwrite", StringComparison.Ordinal)) return await SapRoleWriterTestHost.RunAsync(request);
        var response = new SapBridgeResponse
        {
            RequestId = request.RequestId, Operation = request.Operation, Success = true, NcoLoaded = true,
            NcoVersion = "3.0.2.0", ConnectionVerified = request.Operation != SapBridgeProtocol.Probe,
            Message = "Respuesta del auxiliar de pruebas.", AccountName = request.AccountName
        };
        if (mode == "authorizationdenied" && request.Operation != SapBridgeProtocol.TestConnection)
        {
            response.Success = false;
            response.ConnectionVerified = false;
            response.ErrorCode = "AuthorizationRejected";
            response.TechnicalErrorType = "SAP.Middleware.Connector.RfcAbapRuntimeException";
            response.Message = "La cuenta técnica SAP no tiene autorización para ejecutar el RFC requerido.";
            await SapBridgeProtocol.WriteAsync(Console.OpenStandardOutput(), response);
            return 0;
        }
        if (mode == "wait")
        {
            await Task.Delay(10000);
            return 3;
        }
        if (mode == "broken") { Console.Write("no es el protocolo"); return 0; }
        if (mode == "stderr") { Console.Error.Write(new string('x', 33000)); await Task.Delay(10000); return 4; }
        if (mode == "exit") return 7;
        if (mode == "capturehold" && readingRoles)
        {
            var marker = Path.Combine(Path.GetTempPath(), "SATAxisSapCaptureTest_" + request.Connection!.Username);
            await File.WriteAllTextAsync(marker + ".entered", "Lectura en curso");
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            while (!File.Exists(marker + ".release")) await Task.Delay(20, deadline.Token);
        }
        if (mode == "diagnosticfailure")
        {
            response.Success = false; response.ErrorCode = "SapReadFailed";
            response.Message = "Falló la operación de lectura SAP.";
            response.Diagnostic = new SapFailureDiagnostic
            {
                Operation = "Consultar muestra de cuentas y roles SAP", RfcName = "RFC_READ_TABLE", TableName = "USR02",
                Phase = "Ejecutar RFC", NativeCode = "NOT_AUTHORIZED", TechnicalErrorType = "SAP.Middleware.Connector.RfcAbapException",
                Message = "NOT_AUTHORIZED: falta S_TABU_DIS. " + request.Connection!.Password + "; " + request.Connection.Username
            };
        }
        if (mode == "version") response.ProtocolVersion = 2;
        if (mode == "correlation") response.RequestId = Guid.NewGuid().ToString("N");
        if (mode == "operation") response.Operation = SapBridgeProtocol.Probe;
        if (mode == "unverified") response.ConnectionVerified = false;
        if (mode == "newpackage") response.NcoVersion = "3.1.8.0";
        if (mode == "reject") { response.Success = false; response.ErrorCode = "AuthenticationRejected"; response.ConnectionVerified = false; }
        if (mode == "warning") response.Returns = [new() { Type = "W", Id = "01", Number = "001" }];
        if (mode == "inventoryaddresswarning") response.Returns = [new() { Type = "W", Id = "01", Number = "069" }];
        if (mode == "inventorycompanywarning") response.Returns = [new() { Type = "W", Id = "01", Number = "076" }];
        if (mode == "inventoryaddresserror") response.Returns = [new() { Type = "E", Id = "01", Number = "069" }];
        if (mode == "inventoryotherclass") response.Returns = [new() { Type = "W", Id = "02", Number = "069" }];
        if (!readingRoles && mode.StartsWith("inventoryaddress", StringComparison.Ordinal)) response.Returns = [];
        if (!readingRoles && mode == "inventorycompanywarning") response.Returns = [];
        if (mode == "secret") response.Message = request.Connection!.Password;
        if (request.Operation == SapBridgeProtocol.InspectCompatibility && mode != "reject")
        {
            response.Compatibility = new SapCompatibilityReport
            {
                BackendRelease = "758", KernelRelease = "793", PartnerCodePage = 4103,
                Checks = SapRfcCompatibilityContract.Functions.Select(x => "RFC:" + x)
                    .Concat(SapRfcCompatibilityContract.Tables.Select(x => "TABLE:" + x))
                    .Select(id => new SapCompatibilityCheck { Id = id, Passed = true, Message = "Compatible." }).ToArray()
            };
            if (mode == "compatmissing") response.Compatibility = null;
            if (mode == "compatwrite") response.Compatibility!.WriteOperationsVerified = true;
            if (mode == "compatpartial") response.Compatibility!.Checks = response.Compatibility.Checks[..^1];
            if (mode == "compatduplicate") response.Compatibility!.Checks[1].Id = response.Compatibility.Checks[0].Id;
            if (mode == "compatcontradictory") response.Success = false;
            if (mode == "compatfailure")
            {
                response.Success = false; response.ErrorCode = "CompatibilityPrerequisiteFailed";
                response.Compatibility!.Checks[0].Passed = false;
                response.Compatibility.Checks[0].ErrorCode = "AuthorizationRejected";
            }
            if (mode == "compatsecret") response.Compatibility!.Checks[0].Message = request.Connection!.Password;
        }
        if (readingRoles)
            response.Roles = [new() { RoleName = "Z_ROL", ValidFrom = "20260101", ValidTo = "99991231" }];
        if (readingRoles && mode == "changedroles")
            response.Roles = [..response.Roles, new() { RoleName = "Z_AJENO", ValidFrom = "20260101", ValidTo = "99991231" }];
        if (readingRoles && mode == "indirect") response.Roles[0].OriginFlag = "X";
        if (readingRoles && mode == "invaliddate") response.Roles[0].ValidFrom = "20260230";
        if (readingRoles && mode == "duplicateroles") response.Roles = [response.Roles[0], response.Roles[0]];
        if (readingRoles && mode is "captureempty" or "captureemptycataloglimit") response.Roles = [];
        if (readingRoles && mode == "capturefuture") response.Roles[0].ValidFrom = "20990101";
        if (readingRoles && mode == "capturezerodate") response.Roles[0].ValidFrom = "00000000";
        if (readingRoles && mode.StartsWith("inheritance", StringComparison.Ordinal))
        {
            response.Roles = [new() { RoleName = "Z_P1", ValidFrom = "20260101", ValidTo = "99991231" },
                new() { RoleName = "Z_P2", ValidFrom = "20260101", ValidTo = "99991231" },
                new() { RoleName = "Z_ROL", ValidFrom = "20260101", ValidTo = "99991231", OriginFlag = "C" }];
            if (mode.StartsWith("inheritancecoincident", StringComparison.Ordinal)) response.Roles[2].OriginFlag = "";
            if (mode.StartsWith("inheritancemixed", StringComparison.Ordinal)) response.Roles = [..response.Roles,
                new() { RoleName = "Z_ROL", ValidFrom = mode == "inheritancemixedfuture" ? "20990101" : "20250101",
                    ValidTo = mode == "inheritancemixedexpired" ? "20251231" : "20991231" }];
            if (mode.StartsWith("inheritancemodel", StringComparison.Ordinal))
            {
                response.Roles = [response.Roles[0], response.Roles[2],
                    new() { RoleName = "Z_S2", ValidFrom = "20260101", ValidTo = "99991231", OriginFlag = "C" }];
                if (mode == "inheritancemodeldirect") response.Roles = [..response.Roles,
                    new() { RoleName = "Z_ROL", ValidFrom = "20250101", ValidTo = "20991231" }];
            }
            if (mode == "inheritanceorphan") response.Roles = [response.Roles[2]];
            if (mode == "inheritanceperiod") response.Roles[2].ValidFrom = "20260102";
            if (mode == "inheritancemissingchildren") response.Roles = response.Roles.Take(2).ToArray();
            if (mode == "inheritancecatalogunrelatedaddress") response.Returns = [new() { Type = "W", Id = "01", Number = "069" }];
            if (mode == "inheritancecatalogunrelatedcompany") response.Returns = [new() { Type = "W", Id = "01", Number = "076" }];
        }
        if (readingRoles && mode == "excessroles")
            response.Roles = Enumerable.Range(0, 10001).Select(index => new SapRoleAssignment { RoleName = "R" + index, ValidFrom = "20260101", ValidTo = "99991231" }).ToArray();
        if (request.Operation == SapBridgeProtocol.PreviewUserRoles)
        {
            response.Accounts = new[] { new SapAccountRoles { AccountName = "SIN_ROLES" },
                new SapAccountRoles { AccountName = "CON_ROLES", Roles = [new() { RoleName = "Z_ROL", ValidFrom = "20000101", ValidTo = "99991231", OriginFlag = "X" }] } }
                .Take(request.Limit).ToArray();
            if (mode == "previewoverflow") response.Accounts = Enumerable.Range(0, request.Limit + 1).Select(i => new SapAccountRoles { AccountName = "U" + i }).ToArray();
            if (mode == "previewduplicate") response.Accounts = [new() { AccountName = "MISMO" }, new() { AccountName = "MISMO" }];
            if (mode == "previewfailure") { response.Success = false; response.ErrorCode = "SapReturn"; }
            if (mode == "previewbadrole") response.Accounts = [new() { AccountName = "USUARIO", Roles = [new() { RoleName = "Z_ROL", ValidFrom = "garbage", ValidTo = "99991231" }] }];
        }
        if (mode == "diagnosticfailure") { response.Accounts = []; response.Roles = []; }
        if (request.Operation == SapBridgeProtocol.ReadAccountNames)
        {
            if (mode is "inheritancescoped" or "inheritancecoincidentscoped" or "captureemptycataloglimit") { response.Success = false; response.ErrorCode = "UnexpectedGlobalInventory"; }
            response.AccountInventoryComplete = true;
            response.AccountNames = ["JPEREZ", "SIN_ROLES", "SERVICIO"];
            if (mode == "inventoryempty") response.AccountNames = [];
            if (mode == "capturecombinedlimit") response.AccountNames = Enumerable.Range(0, SapAccountInventoryValidation.MaximumAccounts).Select(i => "U" + i).ToArray();
            if (mode == "inventorypartial") response.AccountInventoryComplete = false;
            if (mode == "inventoryduplicate") response.AccountNames = ["JPEREZ", "JPEREZ"];
            if (mode == "inventorycase") response.AccountNames = ["jperez"];
            if (mode == "inventoryspace") response.AccountNames = [" JPEREZ"];
            if (mode == "inventorynull") response.AccountNames = null;
            if (mode == "inventorylong") response.AccountNames = ["1234567890123"];
            if (mode == "inventorycontrol") response.AccountNames = ["JP\nEREZ"];
            if (mode == "inventoryoverflow") response.AccountNames = Enumerable.Range(0, SapAccountInventoryValidation.MaximumAccounts + 1).Select(i => "U" + i).ToArray();
            if (mode == "inventorymixed") response.Roles = [new() { RoleName = "Z_ROL", ValidFrom = "20000101", ValidTo = "99991231" }];
            if (mode == "inventoryfailure") { response.Success = false; response.ErrorCode = "InventoryLimitExceeded"; }
            if (mode == "inventorylimit")
            {
                response.Success = false; response.ErrorCode = "InventoryLimitExceeded";
                response.AccountInventoryComplete = false; response.AccountNames = null;
            }
        }
        if (mode == "inventoryverifyfailure" && readingRoles)
        {
            response.Success = false; response.ErrorCode = "SapReturn"; response.Roles = [];
        }
        if (request.Operation == SapBridgeProtocol.ReadAccountNames && mode is "diagnosticfailure" or "reject")
        {
            // Una falla válida no entrega un inventario que pueda confundirse con evidencia completa.
            response.AccountInventoryComplete = false;
            response.AccountNames = null;
        }
        if (request.Operation == SapBridgeProtocol.ReadRoleCatalog && response.Success)
        {
            response.RoleCatalogComplete = true;
            response.RoleNames = ["Z_ROL", "Z_SIN_USUARIOS", "Z_SERVICIO", "Z_OBJETIVO"];
            response.RoleCompositionComplete = true; response.CompositeRoleNames = []; response.RoleCompositions = [];
            if (mode.StartsWith("inheritance", StringComparison.Ordinal))
            {
                response.RoleNames = [..response.RoleNames, "Z_P1", "Z_P2"];
                response.CompositeRoleNames = ["Z_P1", "Z_P2"];
                response.RoleCompositions = [new() { CompositeRoleName = "Z_P1", ChildRoleName = "Z_ROL" },
                    new() { CompositeRoleName = "Z_P2", ChildRoleName = "Z_ROL" }];
                if (mode.StartsWith("inheritancemodel", StringComparison.Ordinal))
                {
                    response.RoleNames = [..response.RoleNames, "Z_S2"];
                    response.RoleCompositions = [..response.RoleCompositions, new() { CompositeRoleName = "Z_P1", ChildRoleName = "Z_S2" }];
                }
                if (mode == "inheritancecatalogfailure") { response.Success = false; response.ErrorCode = "SapReadFailed"; }
                if (mode.StartsWith("inheritancecatalogunrelated", StringComparison.Ordinal) || mode == "inheritancecatalogrelated")
                {
                    response.RoleNames = [..response.RoleNames, "Z_AJENO"];
                    response.CompositeRoleNames = [..response.CompositeRoleNames, "Z_AJENO"];
                    response.RoleCompositions = [..response.RoleCompositions, new()
                    {
                        CompositeRoleName = mode == "inheritancecatalogrelated" ? "Z_P1" : "Z_AJENO",
                        ChildRoleName = "NO_EXISTE"
                    }];
                }
            }
            if (mode.StartsWith("composition", StringComparison.Ordinal) || mode == "origincomposite")
            {
                response.RoleNames = [..response.RoleNames, "Z_COMP", "Z_COMP_VACIO"];
                response.CompositeRoleNames = ["Z_COMP", "Z_COMP_VACIO"];
                response.RoleCompositions = [new() { CompositeRoleName = "Z_COMP", ChildRoleName = "Z_ROL" },
                    new() { CompositeRoleName = "Z_COMP", ChildRoleName = "Z_SIN_USUARIOS" }];
                if (mode == "compositionpartial") response.RoleCompositionComplete = false;
                if (mode == "compositionduplicate") response.RoleCompositions = [response.RoleCompositions[0], response.RoleCompositions[0]];
                if (mode == "compositionunknown") response.RoleCompositions[0].ChildRoleName = "NO_EXISTE";
                if (mode == "compositionparent") response.RoleCompositions[0].CompositeRoleName = "Z_SERVICIO";
                if (mode == "compositionnested") response.RoleCompositions[0].ChildRoleName = "Z_COMP_VACIO";
                if (mode == "compositionself") response.RoleCompositions[0].ChildRoleName = "Z_COMP";
                if (mode == "compositionunknownparent") response.CompositeRoleNames = ["NO_EXISTE"];
                if (mode == "compositionoverflow") response.RoleCompositions = Enumerable.Range(0, SapRoleCatalogValidation.MaximumCompositions + 1)
                    .Select(i => new SapRoleComposition { CompositeRoleName = "Z_COMP", ChildRoleName = "R" + i }).ToArray();
                if (mode == "compositionmissing") response.RoleCompositions = null;
            }
            if (mode == "catalogempty") response.RoleNames = [];
            if (mode == "catalogchanged") response.RoleNames = ["Z_SIN_USUARIOS"];
            if (mode == "catalogpartial") response.RoleCatalogComplete = false;
            if (mode == "catalogduplicate") response.RoleNames = ["Z_ROL", "Z_ROL"];
            if (mode == "catalogcase") response.RoleNames = ["z_rol"];
            if (mode == "catalogspace") response.RoleNames = [" Z_ROL"];
            if (mode == "catalognull") response.RoleNames = null;
            if (mode == "cataloglong") response.RoleNames = [new string('Z', 31)];
            if (mode == "catalogcontrol") response.RoleNames = ["Z_\nROL"];
            if (mode == "catalogoverflow") response.RoleNames = Enumerable.Range(0, SapRoleCatalogValidation.MaximumRoles + 1).Select(i => "R" + i).ToArray();
            if (mode == "catalogmixed") response.AccountNames = ["JPEREZ"];
            if (mode == "catalogassignment") response.Roles = [new() { RoleName = "Z_ROL", ValidFrom = "20260101", ValidTo = "99991231" }];
            if (mode == "catalogfailure") { response.Success = false; response.ErrorCode = "SapReadFailed"; }
            if (mode is "cataloglimit" or "captureemptycataloglimit")
            {
                response.Success = false; response.ErrorCode = "RoleCatalogLimitExceeded";
                response.RoleNames = null; response.RoleCatalogComplete = false;
                response.CompositeRoleNames = null; response.RoleCompositions = null; response.RoleCompositionComplete = false;
            }
        }
        if (mode == "catalogleak" && request.Operation != SapBridgeProtocol.ReadRoleCatalog)
        {
            response.RoleNames = ["Z_ROL"]; response.RoleCatalogComplete = true;
        }
        if (readingRoles && request.AccountName == "SIN_ROLES") response.Roles = [];
        if (mode == "unlinkedfailure" && readingRoles && request.AccountName == "SERVICIO")
        {
            response.Success = false; response.ErrorCode = "SapReturn"; response.Roles = [];
        }
        if (mode == "inventoryleak" && readingRoles)
        {
            response.AccountNames = ["AJENO"]; response.AccountInventoryComplete = true;
        }
        if (mode == "inspect")
        {
            // Acredita que la credencial llega por stdin y que no se hereda el entorno del padre.
            response.Success = Environment.GetCommandLineArgs().Length == 1
                && Environment.GetEnvironmentVariable("SATAXIS_TEST_PARENT_SECRET") is null
                && request.Connection?.Password == "Clave ficticia ñ con espacios"
                && request.Connection.SystemNumber == "00" && request.Connection.Client == "001";
        }
        if (mode == "readerror")
        {
            response.Success = false;
            response.Roles = [];
            response.ErrorCode = "SapReturn";
            response.TechnicalErrorType = "RfcAbapException";
            response.Message = "Lectura rechazada por SAP.";
            response.Returns = [new() { Type = "E", Id = "01", Number = "124" }];
        }
        if (mode == "balanced") response.Success = false;
        if (request.Connection?.Mode == "LoadBalanced")
            response.Success = (request.Connection.MessageServer == "balanceado" && request.Connection.MessageServerService == ""
                || request.Connection.MessageServer == "balanceado-servicio" && request.Connection.MessageServerService is "3600" or "sapmsR01")
                && request.Connection.SystemId == "R01"
                && request.Connection.LogonGroup == "PUBLIC" && request.Connection.ApplicationServer == "" && request.Connection.SystemNumber == "";
        if (request.Operation == SapBridgeProtocol.ReadUserRoleInventory && response.Success)
        {
            response.AssignmentOriginsComplete = true;
            response.AssignmentOrigins = response.Roles.Select(role => new SapRoleAssignmentOrigin { RoleName = role.RoleName,
                ValidFrom = role.ValidFrom, ValidTo = role.ValidTo, OrganizationFlag = mode == "indirect" ? "X" : "",
                CompositeFlag = role.OriginFlag == "C" ? "X" : "" }).ToArray();
            if (mode == "originmissing") response.AssignmentOrigins = null;
            if (mode == "originpartial") response.AssignmentOriginsComplete = false;
            if (response.AssignmentOrigins is { Length: > 0 })
            {
                if (mode == "originduplicate") response.AssignmentOrigins = [response.AssignmentOrigins[0], response.AssignmentOrigins[0]];
                if (mode == "originchangedrole") response.AssignmentOrigins[0].RoleName = "Z_OTRO";
                if (mode == "originchangedperiod") response.AssignmentOrigins[0].ValidFrom = "20250101";
                if (mode == "origininvalidflag") response.AssignmentOrigins[0].CompositeFlag = "\n";
                if (mode == "origincomposite") response.AssignmentOrigins[0].CompositeFlag = "X";
                if (mode == "originexcluded") response.AssignmentOrigins[0].ExcludedFlag = "X";
                if (mode == "originunknown") response.AssignmentOrigins[0].CompositeFlag = "?";
            }
        }
        if (mode == "originleak" && request.Operation == SapBridgeProtocol.ReadUserRoles)
        { response.AssignmentOrigins = []; response.AssignmentOriginsComplete = true; }
        if (mode == "compositionleak" && request.Operation == SapBridgeProtocol.ReadUserRoles)
        { response.CompositeRoleNames = []; response.RoleCompositions = []; response.RoleCompositionComplete = true; }
        await SapBridgeProtocol.WriteAsync(Console.OpenStandardOutput(), response);
        if (mode == "trailing") Console.Write("datos ajenos");
        return 0;
    }
}
