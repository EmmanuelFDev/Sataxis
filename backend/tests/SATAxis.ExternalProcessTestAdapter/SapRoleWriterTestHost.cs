using System.Text.Json;
using SATAxis.Sap.Contracts;

namespace SATAxis.ExternalProcessTestAdapter;

/// <summary>Destino ficticio persistente entre procesos; sólo roles de prueba, sin credenciales guardadas.</summary>
internal static class SapRoleWriterTestHost
{
    internal static async Task<int> RunAsync(SapBridgeRequest request)
    {
        if (!Guid.TryParseExact(request.Connection?.Username, "N", out var id)) return 9;
        var path = Path.Combine(Path.GetTempPath(), "SATAxisSapWriteTest_" + id.ToString("N") + ".json");
        var mode = request.Connection!.ApplicationServer;
        var roles = JsonSerializer.Deserialize<SapRoleAssignment[]>(await File.ReadAllTextAsync(path))!;
        var catalogNames = roles.Select(row => row.RoleName).Concat(new[] { "Z_OBJETIVO", "Z_P1", "Z_P2", "Z_S1", "Z_S2" }).Distinct().ToArray();
        var composites = mode.StartsWith("sapwritepfcg", StringComparison.Ordinal) ? new[] { "Z_P1", "Z_P2" } : [];
        SapRoleComposition[] edges = composites.Length == 0 ? [] : [new() { CompositeRoleName = "Z_P1", ChildRoleName = "Z_S1" },
            new() { CompositeRoleName = "Z_P1", ChildRoleName = "Z_S2" }, new() { CompositeRoleName = "Z_P2", ChildRoleName = "Z_S1" }];
        var response = new SapBridgeResponse
        {
            RequestId = request.RequestId, Operation = request.Operation, AccountName = request.AccountName,
            NcoLoaded = true, NcoVersion = "3.0.2.0", ConnectionVerified = true, Success = true
        };
        if (request.Operation == SapBridgeProtocol.ReadRoleCatalog)
        {
            response.RoleNames = catalogNames;
            response.RoleCatalogComplete = true; response.RoleCompositionComplete = true;
            response.CompositeRoleNames = composites; response.RoleCompositions = edges;
        }
        else if (request.Operation == SapBridgeProtocol.ReadUserRoles)
        {
            if (File.Exists(path + ".holdread")) await HoldAsync("En lectura");
            response.Roles = roles;
            if (File.Exists(path + ".failread")) { response.Success = false; response.ErrorCode = "IncompleteRead"; }
        }
        else if (request.Operation == SapBridgeProtocol.ApplyUserRoles)
        {
            if (mode == "sapwritebeforehold") await HoldAsync("Antes de enviar");
            await File.AppendAllTextAsync(path + ".attempts", "Asignación\n");
            if (mode == "sapwritecrashbefore") return 7;
            if (mode == "sapwriteconflict")
            {
                roles = [..roles, new() { RoleName = "Z_EXTERNO", ValidFrom = "20260101", ValidTo = "99991231" }];
                await File.WriteAllTextAsync(path, JsonSerializer.Serialize(roles));
            }
            if (!SapRoleAssignmentValidation.AreEquivalent(roles, request.ExpectedRoles))
            {
                response.Success = false; response.ErrorCode = "ConcurrentRoleChange";
                response.Message = "Cambió el conjunto antes de escribir.";
            }
            else
            {
                var origins = roles.Select(role => new SapRoleAssignmentOrigin { RoleName = role.RoleName,
                    ValidFrom = role.ValidFrom, ValidTo = role.ValidTo,
                    CompositeFlag = mode == "sapwritecompositeorigin" || role.OriginFlag == "C" ? "X" : "" }).ToArray();
                if (mode == "sapwritepfcgchanged") edges = edges.Skip(1).ToArray();
                var originError = string.IsNullOrEmpty(request.ExpectedCompositionFingerprint)
                    ? SapRoleWriteOriginValidation.Validate(roles, request.ProposedRoles!, origins, mode == "sapwritecompositerole" ? ["Z_OBJETIVO"] : composites)
                    : SapRoleWriteOriginValidation.ValidateComposition(roles, request.ProposedRoles!, origins, request.ExpectedCompositionFingerprint, catalogNames, composites, edges);
                if (originError != "")
                {
                    response.Success = false; response.ErrorCode = originError;
                    response.Message = "El origen no admite una sustitución directa del conjunto.";
                    await SapBridgeProtocol.WriteAsync(Console.OpenStandardOutput(), response); return 0;
                }
                response.MutationPossible = true;
                if (mode == "sapwritepfcgoriginpartial")
                {
                    var intermediate = SapRoleOriginTransition.ApplyToSnapshot(roles, request.ProposedRoles!);
                    await File.WriteAllTextAsync(path, JsonSerializer.Serialize(intermediate));
                    response.Success = false; response.ErrorCode = "OutcomeUncertain";
                    response.Message = "Se perdió la respuesta después del cambio de origen y antes de completar las vigencias.";
                    await SapBridgeProtocol.WriteAsync(Console.OpenStandardOutput(), response); return 0;
                }
                if (mode == "sapwritehold") await HoldAsync("En escritura");
                var proposed = mode == "sapwritebadverification" ? Array.Empty<SapRoleAssignment>() : request.ProposedRoles!;
                await File.WriteAllTextAsync(path, JsonSerializer.Serialize(proposed));
                if (mode == "sapwriteafterhold") await HoldAsync("Aplicada, sin responder");
                if (mode == "sapwritecrash") return 7;
                if (mode == "sapwritewait") { await File.WriteAllTextAsync(path + ".entered", "Escritura aplicada"); await Task.Delay(10000); return 8; }
                if (mode == "sapwritewarning")
                {
                    response.Success = false; response.ErrorCode = "OutcomeUncertain";
                    response.Returns = [new() { Type = "W", Id = "01", Number = "001" }];
                }
            }
        }
        else return 9;

        async Task HoldAsync(string phase)
        {
            await File.WriteAllTextAsync(path + ".entered", phase);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!File.Exists(path + ".release")) await Task.Delay(20, deadline.Token);
        }
        await SapBridgeProtocol.WriteAsync(Console.OpenStandardOutput(), response);
        return 0;
    }
}
