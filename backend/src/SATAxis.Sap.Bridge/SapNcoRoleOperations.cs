using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SAP.Middleware.Connector;
using SATAxis.Sap.Contracts;

namespace SATAxis.Sap.Bridge;

/// <summary>Operaciones del proveedor NCo aislado. No decide acceso esperado ni gobierno.</summary>
internal static class SapNcoRoleOperations
{
    public static SapBridgeResponse Execute(SapBridgeRequest request)
    {
        var response = new SapBridgeResponse { RequestId = request.RequestId, Operation = request.Operation };
        var parameters = new RfcConfigParameters();
        var call = new SapNcoCall(request, response);
        try
        {
            response.NcoLoaded = true;
            response.NcoVersion = FileVersionInfo.GetVersionInfo(typeof(RfcConfigParameters).Assembly.Location).FileVersion ?? "";
            if (request.Operation == SapBridgeProtocol.Probe)
            {
                response.Success = true;
                response.Message = "NCo cargado en el auxiliar; la conexión SAP todavía no fue comprobada.";
                return response;
            }
            var settings = request.Connection ?? throw new ArgumentException("Falta el destino SAP.");
            Configure(parameters, settings);
            using var resources = new SapNcoDestinationScope(parameters);
            var destination = resources.Destination;
            if (request.Operation == SapBridgeProtocol.InspectCompatibility)
                return SapNcoCompatibilityProbe.Execute(destination, response);
            if (request.Operation == SapBridgeProtocol.ApplyUserRoles)
                return ApplyRoles(destination, request, response, call);
            if (request.Operation == SapBridgeProtocol.TestConnection)
            {
                destination.Ping();
                response.Success = true;
                response.ConnectionVerified = true;
                response.Message = "Conexión RFC SAP verificada. La lectura y modificación de roles requieren sus propias autorizaciones.";
                return response;
            }
            if (request.Operation == SapBridgeProtocol.ReadAccountNames)
            {
                // Una sola consulta sin ROWSKIPS: no inventar paginación estable sobre RFC_READ_TABLE.
                // El mandante es el de la sesión. Tabla y campo fijos; no se leen secretos de USR02.
                var users = call.Create(destination, "RFC_READ_TABLE", "USR02");
                users.SetValue("QUERY_TABLE", "USR02");
                users.SetValue("ROWCOUNT", SapAccountInventoryValidation.MaximumAccounts + 1);
                var fields = users.GetTable("FIELDS"); fields.Append(); fields.SetValue("FIELDNAME", "BNAME");
                call.Invoke(users, destination); response.ConnectionVerified = true;
                if (fields.RowCount != 1 || fields[0].GetString("FIELDNAME") != "BNAME"
                    || fields[0].GetInt("OFFSET") != 0 || fields[0].GetInt("LENGTH") != 12)
                    throw new InvalidOperationException("SAP devolvió una estructura de nombres no compatible.");
                var names = users.GetTable("DATA").Select(row => row.GetString("WA").TrimEnd(' ')).ToArray();
                if (names.Length > SapAccountInventoryValidation.MaximumAccounts)
                {
                    response.ErrorCode = "InventoryLimitExceeded";
                    response.Message = "El inventario SAP supera 50.000 Cuentas. No se publica una lista parcial ni se deducen ausencias.";
                    return response;
                }
                if (!SapAccountInventoryValidation.IsValid(names))
                    throw new InvalidOperationException("SAP devolvió nombres repetidos o inválidos.");
                response.AccountNames = names.OrderBy(name => name, StringComparer.Ordinal).ToArray();
                response.AccountInventoryComplete = true;
                response.Success = true;
                response.Message = "Inventario de nombres SAP leído en el mandante. No acredita continuidad tras recreación ni inventario de roles.";
                return response;
            }
            if (request.Operation == SapBridgeProtocol.ReadRoleCatalog)
                return ReadRoleCatalog(destination, response, call);
            if (request.Operation == SapBridgeProtocol.PreviewUserRoles)
            {
                if (request.Limit < 1 || request.Limit > 50) throw new ArgumentException("La muestra SAP debe contener entre una y cincuenta cuentas.");
                // Lista fija de tabla/campo. Nunca leer hashes ni aceptar tablas, filtros o RFC libres.
                var users = call.Create(destination, "RFC_READ_TABLE", "USR02");
                users.SetValue("QUERY_TABLE", "USR02"); users.SetValue("ROWCOUNT", request.Limit);
                var fields = users.GetTable("FIELDS"); fields.Append(); fields.SetValue("FIELDNAME", "BNAME");
                call.Invoke(users, destination); response.ConnectionVerified = true;
                var names = users.GetTable("DATA").Select(row => row.GetString("WA").Trim()).ToArray();
                if (names.Length > request.Limit || names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
                    throw new InvalidOperationException("SAP devolvió una muestra de cuentas inválida.");
                var accounts = new List<SapAccountRoles>();
                foreach (var name in names)
                {
                    var roles = ReadRoles(destination, name, response, call);
                    if (roles == null) return response;
                    accounts.Add(new SapAccountRoles { AccountName = name, Roles = roles });
                }
                response.Accounts = accounts.ToArray(); response.Success = true;
                response.Message = "Muestra de cuentas y roles SAP leída. No acredita inventario completo ni identidad estable.";
                return response;
            }
            if (request.Operation != SapBridgeProtocol.ReadUserRoles && request.Operation != SapBridgeProtocol.ReadUserRoleInventory)
                throw new ArgumentException("La operación SAP no es válida.");
            var accountRoles = ReadRoles(destination, request.AccountName, response, call, request.Operation == SapBridgeProtocol.ReadUserRoleInventory);
            if (accountRoles == null) return response;
            response.AccountName = request.AccountName;
            response.Roles = accountRoles;
            if (request.Operation == SapBridgeProtocol.ReadUserRoleInventory)
            {
                var origins = ReadAssignmentOrigins(destination, request.AccountName, call);
                if (!SapRoleInventoryReadValidation.HasConsistentOrigins(accountRoles, origins))
                    throw new InvalidOperationException("La BAPI y AGR_USERS no coinciden. El origen pudo cambiar durante la lectura.");
                response.AssignmentOrigins = origins;
                response.AssignmentOriginsComplete = true;
            }
            response.Success = true;
            response.Message = "Roles SAP leídos para la Cuenta solicitada.";
        }
        catch (Exception error)
        {
            call.Capture(error);
            response.Success = false;
            response.Roles = new SapRoleAssignment[0];
            response.Accounts = new SapAccountRoles[0];
            response.AccountNames = null;
            response.AccountInventoryComplete = false;
            response.RoleNames = null;
            response.RoleCatalogComplete = false;
            response.CompositeRoleNames = null;
            response.RoleCompositions = null;
            response.RoleCompositionComplete = false;
            response.AssignmentOrigins = null;
            response.AssignmentOriginsComplete = false;
            response.TechnicalErrorType = error.GetType().FullName ?? "";
            response.ErrorCode = response.MutationPossible ? "OutcomeUncertain"
                : error is RfcAbapRuntimeException authorization && authorization.Key == "RFC_NO_AUTHORITY" ? "AuthorizationRejected"
                : error is RfcLogonException ? "AuthenticationRejected"
                : error is RfcCommunicationException ? "CommunicationFailed"
                : error is ArgumentException ? "InvalidRequest" : "SapReadFailed";
            response.Message = response.MutationPossible ? "La escritura SAP pudo producir efectos. No reintentar ni restaurar automáticamente; verificar el estado actual."
                : response.ErrorCode == "AuthorizationRejected" ? "La cuenta técnica SAP no tiene autorización para ejecutar el RFC requerido. Revise sus permisos S_RFC; una conexión exitosa no acredita acceso a roles."
                : response.ErrorCode == "AuthenticationRejected" ? "SAP rechazó el inicio de sesión de la cuenta técnica."
                : response.ErrorCode == "CommunicationFailed" ? "No se pudo completar la comunicación RFC con SAP."
                : response.ErrorCode == "InvalidRequest" ? "El destino, la credencial o la Cuenta SAP no es válido."
                : "Falló la operación de lectura SAP. Revise el tipo técnico de error y las autorizaciones RFC.";
        }
        finally { parameters.Clear(); }
        return response;
    }

    private static SapBridgeResponse ReadRoleCatalog(RfcDestination destination, SapBridgeResponse response, SapNcoCall call)
    {
        // Catálogo independiente de usuarios: incluye roles sin asignaciones. Sin tablas ni filtros libres.
        var catalog = call.Create(destination, "RFC_READ_TABLE", "AGR_DEFINE");
        catalog.SetValue("QUERY_TABLE", "AGR_DEFINE");
        catalog.SetValue("ROWCOUNT", SapRoleCatalogValidation.MaximumRoles + 1);
        var fields = catalog.GetTable("FIELDS"); fields.Append(); fields.SetValue("FIELDNAME", "AGR_NAME");
        call.Invoke(catalog, destination); response.ConnectionVerified = true;
        if (fields.RowCount != 1 || fields[0].GetString("FIELDNAME") != "AGR_NAME"
            || fields[0].GetInt("OFFSET") != 0 || fields[0].GetInt("LENGTH") != 30)
            throw new InvalidOperationException("SAP devolvió una estructura de catálogo de roles no compatible.");
        var names = catalog.GetTable("DATA").Select(row => row.GetString("WA").TrimEnd(' ')).ToArray();
        if (names.Length > SapRoleCatalogValidation.MaximumRoles)
        {
            response.ErrorCode = "RoleCatalogLimitExceeded";
            response.Message = "El catálogo SAP supera 20.000 roles. No se publica una lista parcial ni se deducen ausencias.";
            return response;
        }
        if (!SapRoleCatalogValidation.IsValid(names))
            throw new InvalidOperationException("SAP devolvió nombres de roles repetidos o inválidos.");
        var flags = ReadInventoryTable(destination, "AGR_FLAGS", "FLAG_TYPE = 'COLL_AGR'", SapRoleCatalogValidation.MaximumRoles,
            new[] { "AGR_NAME", "FLAG_VALUE" }, new[] { 30, 32 }, call: call);
        if (flags.Any(row => !SapRoleCatalogValidation.IsValidName(row[0]) || row[1] != "" && row[1] != "X")
            || flags.Select(row => row[0]).Distinct(StringComparer.Ordinal).Count() != flags.Length)
            throw new InvalidOperationException("SAP devolvió indicadores de roles compuestos incompatibles con el catálogo.");
        var composites = flags.Where(row => row[1] == "X").Select(row => row[0]).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var composition = ReadInventoryTable(destination, "AGR_AGRS", "", SapRoleCatalogValidation.MaximumCompositions,
            new[] { "AGR_NAME", "CHILD_AGR" }, new[] { 30, 30 }, call: call)
            .Select(row => new SapRoleComposition { CompositeRoleName = row[0], ChildRoleName = row[1] })
            .OrderBy(x => x.CompositeRoleName, StringComparer.Ordinal).ThenBy(x => x.ChildRoleName, StringComparer.Ordinal).ToArray();
        if (!SapRoleCatalogValidation.IsValidComposition(names, composites, composition))
            throw new InvalidOperationException("La composición SAP no coincide con el catálogo; no se publica una lectura parcial.");
        response.RoleNames = names.OrderBy(name => name, StringComparer.Ordinal).ToArray();
        response.RoleCatalogComplete = true;
        response.CompositeRoleNames = composites;
        response.RoleCompositions = composition;
        response.RoleCompositionComplete = true;
        response.Success = true;
        response.Message = "Catálogo y composición PFCG leídos. La relación entre roles no acredita asignaciones ni autorizaciones efectivas.";
        return response;
    }

    private static SapRoleAssignmentOrigin[] ReadAssignmentOrigins(RfcDestination destination, string accountName, SapNcoCall call)
    {
        if (!SapAccountInventoryValidation.IsValidName(accountName)) throw new ArgumentException("La Cuenta SAP no es canónica.");
        // Único valor variable, escapado como literal ABAP. Tablas, campos y filtros restantes son fijos.
        var filter = "UNAME = '" + accountName.Replace("'", "''") + "'";
        return ReadInventoryTable(destination, "AGR_USERS", filter, SapRoleAssignmentValidation.MaximumAssignments,
            new[] { "AGR_NAME", "FROM_DAT", "TO_DAT", "ORG_FLAG", "COL_FLAG", "EXCLUDE" }, new[] { 30, 8, 8, 1, 1, 1 }, call: call)
            .Select(row => new SapRoleAssignmentOrigin { RoleName = row[0],
                ValidFrom = SapRoleAssignmentValidation.NormalizeDate(row[1]), ValidTo = SapRoleAssignmentValidation.NormalizeDate(row[2]),
                OrganizationFlag = row[3], CompositeFlag = row[4], ExcludedFlag = row[5] }).ToArray();
    }

    internal static string[][] ReadInventoryTable(RfcDestination destination, string table, string filter, int maximum, string[] names, int[] widths, bool requireComplete = true, SapNcoCall? call = null)
    {
        var read = call == null ? destination.Repository.CreateFunction("RFC_READ_TABLE") : call.Create(destination, "RFC_READ_TABLE", table);
        read.SetValue("QUERY_TABLE", table); read.SetValue("ROWCOUNT", maximum + (requireComplete ? 1 : 0));
        var fields = read.GetTable("FIELDS");
        foreach (var name in names) { fields.Append(); fields.SetValue("FIELDNAME", name); }
        if (filter.Length > 0) { var options = read.GetTable("OPTIONS"); options.Append(); options.SetValue("TEXT", filter); }
        if (call == null) read.Invoke(destination); else call.Invoke(read, destination);
        if (fields.RowCount != names.Length) throw new InvalidOperationException("La tabla SAP no devolvió los campos solicitados.");
        var offset = 0;
        for (var i = 0; i < names.Length; i++)
        {
            if (fields[i].GetString("FIELDNAME") != names[i] || fields[i].GetInt("OFFSET") != offset || fields[i].GetInt("LENGTH") != widths[i])
                throw new InvalidOperationException("La estructura de lectura SAP no es compatible.");
            offset += widths[i];
        }
        var data = read.GetTable("DATA");
        if (data.RowCount > maximum) throw new InvalidOperationException("La lectura SAP supera el límite de filas; no se publica una lista parcial.");
        return data.Select(row =>
        {
            var raw = row.GetString("WA");
            if (raw.Length > offset && raw.Substring(offset).Any(c => c != ' '))
                throw new InvalidOperationException("La fila SAP contiene datos fuera de los campos solicitados.");
            raw = raw.PadRight(offset, ' '); var start = 0; var values = new string[names.Length];
            for (var i = 0; i < names.Length; i++) { values[i] = raw.Substring(start, widths[i]).TrimEnd(' '); start += widths[i]; }
            return values;
        }).ToArray();
    }

    private static SapBridgeResponse ApplyRoles(RfcDestination destination, SapBridgeRequest request, SapBridgeResponse response, SapNcoCall call)
    {
        response.AccountName = request.AccountName;
        if (!SapRoleAssignmentValidation.IsValidSet(request.ExpectedRoles) || !SapRoleAssignmentValidation.IsValidSet(request.ProposedRoles))
            throw new ArgumentException("La escritura requiere conjuntos completos de roles válidos.");
        // Sin BeginContext: GET_DETAIL puede conservar una fotografía obsoleta dentro de la sesión SAP.
        var current = ReadRoles(destination, request.AccountName, response, call);
        if (current == null) return response;
        if (!SapRoleAssignmentValidation.AreEquivalent(current, request.ExpectedRoles))
        {
            response.ErrorCode = "ConcurrentRoleChange";
            response.Message = "Cambió el conjunto de roles antes de escribir. No se envió la asignación.";
            return response;
        }
        var origins = ReadAssignmentOrigins(destination, request.AccountName, call);
        string originError;
        if (!string.IsNullOrEmpty(request.ExpectedCompositionFingerprint))
        {
            var catalog = ReadRoleCatalog(destination, new SapBridgeResponse(), call);
            originError = catalog.Success ? SapRoleWriteOriginValidation.ValidateComposition(current, request.ProposedRoles!, origins,
                request.ExpectedCompositionFingerprint, catalog.RoleNames, catalog.CompositeRoleNames, catalog.RoleCompositions) : "IncompleteCompositionRead";
        }
        else
        {
            var compositeNames = ReadInventoryTable(destination, "AGR_FLAGS", "FLAG_TYPE = 'COLL_AGR' AND FLAG_VALUE = 'X'",
                SapRoleCatalogValidation.MaximumRoles, new[] { "AGR_NAME" }, new[] { 30 }, call: call).Select(row => row[0]).ToArray();
            originError = SapRoleWriteOriginValidation.Validate(current, request.ProposedRoles!, origins, compositeNames);
        }
        if (originError != "")
        {
            response.ErrorCode = originError;
            response.Message = originError == "ConcurrentRoleChange"
                ? "La BAPI y AGR_USERS no coinciden; no se envió la asignación."
                : "La composición, la propuesta o la procedencia SAP cambió o no admite una escritura segura. No se envió la asignación.";
            return response;
        }
        var originChanges = SapRoleOriginTransition.Changes(current, request.ProposedRoles!);
        if (originChanges.Length != 0)
        {
            // Sólo las claves del hijo que cambian de origen; nunca retirar/reasignar su padre.
            if (!ApplyOriginChanges(destination, request.AccountName, originChanges, response, call)) return response;
            var intermediate = ReadRoles(destination, request.AccountName, response, call);
            var expectedIntermediate = SapRoleOriginTransition.ApplyToSnapshot(current, request.ProposedRoles!);
            if (intermediate == null || !SapRoleAssignmentValidation.AreEquivalent(intermediate, expectedIntermediate)
                || !SapRoleCompositionExpansion.HasMatchingOrigins(intermediate, ReadAssignmentOrigins(destination, request.AccountName, call)))
            {
                response.Success = false; response.ErrorCode = "OutcomeUncertain";
                response.Message = "No se confirmó el cambio de origen SAP. No se envió la sustitución restante ni se reintentará automáticamente.";
                return response;
            }
            if (SapRoleAssignmentValidation.AreEquivalent(intermediate, request.ProposedRoles))
            {
                response.Success = true;
                response.Message = "SAP confirmó el cambio de origen; falta la verificación independiente del conjunto completo.";
                return response;
            }
            // Puede quedar otra vigencia directa por retirar. Se exige el estado intermedio exacto
            // y catálogo sin cambios antes de ASSIGN; una falla posterior conserva resultado incierto.
            var catalog = ReadRoleCatalog(destination, new SapBridgeResponse(), call);
            var validation = catalog.Success ? SapRoleWriteOriginValidation.ValidateComposition(intermediate, request.ProposedRoles!,
                ReadAssignmentOrigins(destination, request.AccountName, call), request.ExpectedCompositionFingerprint,
                catalog.RoleNames, catalog.CompositeRoleNames, catalog.RoleCompositions) : "IncompleteCompositionRead";
            if (validation != "")
            {
                response.Success = false; response.ErrorCode = "OutcomeUncertain";
                response.Message = "Cambió la composición durante la operación SAP. El origen puede haber cambiado; no se envió la sustitución restante.";
                return response;
            }
        }
        // Riesgo externo aceptado: esta comprobación no bloquea SU01/PFCG ni otros clientes RFC.
        // El contexto nuevo agrupa ASSIGN/COMMIT, pero no garantiza rollback (IDES 6.20 confirma internamente).
        RfcSessionManager.BeginContext(destination);
        try
        {
            var assign = call.Create(destination, "BAPI_USER_ACTGROUPS_ASSIGN");
            assign.SetValue("USERNAME", request.AccountName);
            var roles = assign.GetTable("ACTIVITYGROUPS");
            foreach (var role in request.ProposedRoles!)
            {
                roles.Append(); roles.SetValue("AGR_NAME", role.RoleName);
                roles.SetValue("FROM_DAT", role.ValidFrom); roles.SetValue("TO_DAT", role.ValidTo); roles.SetValue("ORG_FLAG", role.OriginFlag);
            }
            response.MutationPossible = true;
            call.Invoke(assign, destination);
            var returns = assign.GetTable("RETURN").Select(row => call.ReadReturn(row)).ToArray();
            response.Returns = response.Returns.Concat(returns).ToArray();
            call.CaptureReturn(returns);
            if (returns.Any(r => r.Type != "" && r.Type != "S" && r.Type != "I"))
            {
                response.ErrorCode = "OutcomeUncertain";
                response.Message = "SAP devolvió errores o advertencias durante la escritura; no se presume ausencia de efectos.";
                return response;
            }
            var commit = call.Create(destination, "BAPI_TRANSACTION_COMMIT"); commit.SetValue("WAIT", "X"); call.Invoke(commit, destination);
            var result = commit.GetStructure("RETURN");
            var message = call.ReadReturn(result);
            response.Returns = response.Returns.Concat(new[] { message }).ToArray();
            call.CaptureReturn(new[] { message });
            if (message.Type != "" && message.Type != "S" && message.Type != "I")
            {
                response.ErrorCode = "OutcomeUncertain";
                response.Message = "No se confirmó el commit SAP. El resultado requiere verificación; no reintentar automáticamente.";
                return response;
            }
            response.Success = true;
            response.Message = "SAP respondió a la asignación; falta verificar el conjunto mediante una sesión nueva.";
            return response;
        }
        finally { RfcSessionManager.EndContext(destination); }
    }

    private static bool ApplyOriginChanges(RfcDestination destination, string accountName, SapRoleAssignment[] changes, SapBridgeResponse response, SapNcoCall call)
    {
        IRfcFunction function;
        try { function = call.Create(destination, "PRGN_RFC_CHANGE_USERS_IN_AGRS"); }
        catch (RfcAbapException error)
        {
            call.Capture(error);
            response.ErrorCode = "AssignmentOriginChangeUnsupported";
            response.TechnicalErrorType = error.GetType().FullName ?? "";
            response.Message = "No se pudo preparar el RFC estándar PRGN_RFC_CHANGE_USERS_IN_AGRS para cambiar el origen. No se envió ninguna escritura.";
            return false;
        }
        var additions = function.GetTable("ADD_USERS_TO_ACTGROUPS");
        foreach (var row in changes)
        {
            additions.Append(); additions.SetValue("AGR_NAME", row.RoleName); additions.SetValue("UNAME", accountName);
            additions.SetValue("FROM_DAT", row.ValidFrom); additions.SetValue("TO_DAT", row.ValidTo); additions.SetValue("ORG_FLAG", row.OriginFlag);
        }
        RfcSessionManager.BeginContext(destination);
        try
        {
            response.MutationPossible = true;
            call.Invoke(function, destination);
            if (new[] { "NUMBER_NOT_AUTHORIZED", "NUMBER_ENQUEUED", "NUMBER_NOT_EXISTING" }.Any(name => function.GetInt(name) != 0)
                || new[] { "NOT_AUTHORIZED", "ENQUEUED", "NOT_EXISTING" }.Any(name => function.GetTable(name).RowCount != 0))
            {
                response.ErrorCode = "OutcomeUncertain";
                response.Message = "SAP informó incidencias durante el cambio de origen. Puede haber efectos parciales; verificar sin reintentar.";
                return false;
            }
            var commit = call.Create(destination, "BAPI_TRANSACTION_COMMIT"); commit.SetValue("WAIT", "X");
            call.Invoke(commit, destination);
            var result = commit.GetStructure("RETURN");
            var message = call.ReadReturn(result);
            response.Returns = response.Returns.Concat(new[] { message }).ToArray();
            call.CaptureReturn(new[] { message });
            if (message.Type != "" && message.Type != "S" && message.Type != "I")
            {
                response.ErrorCode = "OutcomeUncertain";
                response.Message = "No se confirmó el commit del cambio de origen SAP; verificar sin reintentar.";
                return false;
            }
            return true;
        }
        finally { RfcSessionManager.EndContext(destination); }
    }


    private static SapRoleAssignment[]? ReadRoles(RfcDestination destination, string accountName, SapBridgeResponse response, SapNcoCall call, bool inventoryOnly = false)
    {
        if (string.IsNullOrWhiteSpace(accountName) || accountName.Length > 12 || accountName.Any(char.IsControl) || accountName != accountName.Trim())
            throw new ArgumentException("La Cuenta SAP debe contener entre uno y doce caracteres válidos.");
        var function = call.Create(destination, "BAPI_USER_GET_DETAIL");
        function.SetValue("USERNAME", accountName); call.Invoke(function, destination); response.ConnectionVerified = true;
        var messages = function.GetTable("RETURN").Select(row => call.ReadReturn(row)).ToArray();
        response.Returns = response.Returns.Concat(messages).ToArray();
        var rejected = messages.Where(m => inventoryOnly ? !SapRoleInventoryReadValidation.IsAcceptedReturn(m) : m.Type != "S" && m.Type != "I" && m.Type != "").ToArray();
        if (rejected.Length != 0)
        {
            call.CaptureReturn(rejected);
            response.ErrorCode = "SapReturn";
            response.Message = "SAP devolvió errores o advertencias al leer roles. La lectura no se considera completa.";
            return null;
        }
        var roles = new List<SapRoleAssignment>();
        foreach (IRfcStructure row in function.GetTable("ACTIVITYGROUPS"))
        {
            if (roles.Count >= SapRoleAssignmentValidation.MaximumAssignments) throw new InvalidOperationException("La lectura supera el máximo de roles permitido.");
            var role = new SapRoleAssignment { RoleName = row.GetString("AGR_NAME"),
                ValidFrom = SapRoleAssignmentValidation.NormalizeDate(row.GetString("FROM_DAT")),
                ValidTo = SapRoleAssignmentValidation.NormalizeDate(row.GetString("TO_DAT")), OriginFlag = row.GetString("ORG_FLAG") };
            if (!SapRoleAssignmentValidation.IsValid(role)) throw new InvalidOperationException("SAP devolvió una asignación de rol inválida.");
            roles.Add(role);
        }
        var assignments = roles.ToArray();
        if (!SapRoleAssignmentValidation.IsValidSet(assignments)) throw new InvalidOperationException("SAP devolvió asignaciones repetidas o inválidas.");
        return assignments;
    }

    private static void Configure(RfcConfigParameters parameters, SapConnectionSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.Username) || string.IsNullOrEmpty(settings.Password)
            || settings.Client.Length != 3 || settings.Client.Any(c => c < '0' || c > '9')
            || string.IsNullOrWhiteSpace(settings.Language)) throw new ArgumentException("Falta la credencial o el mandante SAP.");
        parameters[RfcConfigParameters.Name] = "SATAxis-" + Guid.NewGuid().ToString("N");
        parameters[RfcConfigParameters.Client] = settings.Client;
        parameters[RfcConfigParameters.Language] = settings.Language;
        parameters[RfcConfigParameters.User] = settings.Username;
        parameters[RfcConfigParameters.Password] = settings.Password;
        parameters[RfcConfigParameters.Trace] = "0";
        // Una operación secuencial por proceso; no conservar el pool predeterminado de diez conexiones.
        parameters[RfcConfigParameters.PoolSize] = "1";
        parameters[RfcConfigParameters.MaxPoolSize] = "2";
        if (settings.Mode == "Direct")
        {
            if (string.IsNullOrWhiteSpace(settings.ApplicationServer) || settings.SystemNumber.Length != 2
                || settings.SystemNumber.Any(c => c < '0' || c > '9')) throw new ArgumentException("Destino directo no válido.");
            parameters[RfcConfigParameters.AppServerHost] = settings.ApplicationServer;
            parameters[RfcConfigParameters.SystemNumber] = settings.SystemNumber;
        }
        else if (settings.Mode == "LoadBalanced")
        {
            if (string.IsNullOrWhiteSpace(settings.MessageServer) || string.IsNullOrWhiteSpace(settings.SystemId)
                || string.IsNullOrWhiteSpace(settings.LogonGroup)) throw new ArgumentException("Destino balanceado no válido.");
            parameters[RfcConfigParameters.MessageServerHost] = settings.MessageServer;
            if (!string.IsNullOrEmpty(settings.MessageServerService))
                parameters[RfcConfigParameters.MessageServerService] = settings.MessageServerService;
            parameters[RfcConfigParameters.SystemID] = settings.SystemId;
            parameters[RfcConfigParameters.LogonGroup] = settings.LogonGroup;
        }
        else throw new ArgumentException("Modo RFC no válido.");
    }
}
