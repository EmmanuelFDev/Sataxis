using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AuditLogLifecycleTests
{
    [Fact]
    public void OperationalAuditReferencesAreLogicalAndActorReferencesAreRestrictiveForeignKeys()
    {
        using var db = CreateDbContext();
        var entity = db.Model.FindEntityType(typeof(AuditLog))!;

        var actorForeignKeys = entity.GetForeignKeys()
            .Where(foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(SysUser))
            .ToList();
        Assert.Equal(3, actorForeignKeys.Count);
        Assert.All(actorForeignKeys, foreignKey =>
        {
            Assert.False(foreignKey.IsRequired);
            Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
            AssertIndex(entity, Assert.Single(foreignKey.Properties).Name);
        });
        Assert.Equal(typeof(Guid?), entity.FindProperty(nameof(AuditLog.SysUserPublicId))!.ClrType);
        Assert.Equal(typeof(Guid?), entity.FindProperty(nameof(AuditLog.TargetEntityPublicId))!.ClrType);
        Assert.Equal(32, entity.FindProperty(nameof(AuditLog.Result))!.GetMaxLength());
        AssertIndex(entity, nameof(AuditLog.Timestamp));
        AssertIndex(entity, nameof(AuditLog.Category), nameof(AuditLog.Timestamp));
        AssertIndex(entity, nameof(AuditLog.Module), nameof(AuditLog.Severity), nameof(AuditLog.Timestamp));
        AssertIndex(entity, nameof(AuditLog.Result), nameof(AuditLog.Timestamp));
        AssertIndex(entity, nameof(AuditLog.Severity), nameof(AuditLog.Timestamp));
        AssertIndex(entity, nameof(AuditLog.CorrelationId));
        AssertIndex(entity, nameof(AuditLog.EventCode));
        AssertIndex(entity, nameof(AuditLog.Username), nameof(AuditLog.Timestamp));
    }

    [Fact]
    public async Task WriterCreatesAnUnmodifiedAuditSnapshot()
    {
        await using var db = CreateDbContext();
        var currentUser = new TestCurrentSysUserService();
        var writer = new AuditWriter(db, currentUser, NullLogger<AuditWriter>.Instance);
        var targetPublicId = Guid.NewGuid();

        await writer.WriteAsync(
            "Update",
            "TestEntity",
            targetPublicId,
            oldValues: new { Name = "Anterior" },
            newValues: new { Name = "Actual" },
            justification: "Prueba de inmutabilidad");

        var stored = await db.AuditLogs.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(currentUser.SysUserPublicId, stored.SysUserPublicId);
        Assert.Equal(currentUser.SysUserId, stored.CreatedBySysUserId);
        Assert.Equal(currentUser.Username, stored.Username);
        Assert.Equal(targetPublicId, stored.TargetEntityPublicId);
        Assert.Equal("TestEntity", stored.TargetEntityType);
        Assert.False(stored.IsDeleted);
        Assert.Null(stored.UpdatedAt);
        Assert.Null(stored.DeletedAt);
    }

    [Fact]
    public async Task ChangeWriterSeparatesComparableSnapshotFromOperationalContext()
    {
        await using var db = CreateDbContext();
        IAuditWriter writer = new AuditWriter(db, new TestCurrentSysUserService(), NullLogger<AuditWriter>.Instance);
        var taskId = Guid.NewGuid();

        await writer.WriteChangeAsync("Update", nameof(Position), Guid.NewGuid(),
            new AuditContractProbe("Puesto anterior", "Conservar"),
            new AuditContractProbe("Puesto nuevo", "Conservar"),
            new { TaskId = taskId, Intent = new { ChangedProperties = new[] { "name" } } });

        var stored = await db.AuditLogs.IgnoreQueryFilters().SingleAsync();
        using var before = JsonDocument.Parse(stored.OldValuesJson);
        using var after = JsonDocument.Parse(stored.NewValuesJson);
        Assert.Equal("Puesto anterior", before.RootElement.GetProperty("snapshot").GetProperty("Name").GetString());
        Assert.False(before.RootElement.TryGetProperty("context", out _));
        Assert.Equal("Puesto nuevo", after.RootElement.GetProperty("snapshot").GetProperty("Name").GetString());
        Assert.Equal(taskId, after.RootElement.GetProperty("context").GetProperty("TaskId").GetGuid());

        var service = new AuditLogApplicationService(new EfApplicationDataSession(db));
        var changes = Assert.IsType<AuditChangePresentation>(await service.ReadChangesAsync(stored.Id));
        var changed = Assert.Single(changes.Changes);
        Assert.Equal("Nombre", changed.Field);
        Assert.Equal("Puesto anterior", changed.Before);
        Assert.Equal("Puesto nuevo", changed.After);
    }

    private sealed record AuditContractProbe(string Name, string Description);

    [Fact]
    public async Task GenericCrudUpdateAuditsOnlyTheEffectiveBusinessDifference()
    {
        await using var db = CreateDbContext();
        IAuditWriter writer = new AuditWriter(db, new TestCurrentSysUserService(), NullLogger<AuditWriter>.Instance);
        var crud = new CrudService<Position>(db, writer);
        var position = await crud.CreateAsync(new Position
        {
            Code = "POS-1",
            Name = "Nombre anterior",
            Description = "Conservar",
            Status = "Active"
        });

        await crud.UpdateByInternalIdAsync(position.Id, new Position
        {
            Code = position.Code,
            Name = "Nombre nuevo",
            Description = position.Description,
            Status = position.Status
        }, updateIntent: new UpdateIntent(["name"], ["name"]));

        var audit = await db.AuditLogs.IgnoreQueryFilters()
            .Where(value => value.Action == "Update" && value.TargetEntityType == nameof(Position))
            .SingleAsync();
        var service = new AuditLogApplicationService(new EfApplicationDataSession(db));
        var changes = Assert.IsType<AuditChangePresentation>(await service.ReadChangesAsync(audit.Id));
        var changed = Assert.Single(changes.Changes);
        Assert.Equal("Nombre", changed.Field);
        Assert.Equal("Nombre anterior", changed.Before);
        Assert.Equal("Nombre nuevo", changed.After);
    }

    [Fact]
    public async Task WriterKeepsWarningOutcomeWithInheritedOperationReason()
    {
        await using var db = CreateDbContext();
        var writer = new AuditWriter(db, new TestCurrentSysUserService(), NullLogger<AuditWriter>.Instance);
        var author = Guid.NewGuid();
        var originTask = Guid.NewGuid();
        var context = new OperationReasonContext("HumanReused", "Human", author,
            "Human", author, originTask, true);

        await writer.WriteOperationReasonAsync("TechnicalPermissionRevoked", nameof(TechnicalPermission),
            Guid.NewGuid(), null, new { Resultado = "VerificationFailed" },
            "Retiro solicitado", context, result: "Warning", source: "Identidades / Identidades");

        var stored = await db.AuditLogs.IgnoreQueryFilters().SingleAsync();
        Assert.Equal("Warning", stored.Result);
        Assert.Equal("Identidades / Identidades", stored.Source);
        Assert.Equal("Retiro solicitado", stored.Justification);
        Assert.Equal(context, OperationReasonContextStorage.Read(stored.OperationReasonContextJson));
    }

    [Fact]
    public async Task ReasonPresentationKeepsHumanAuthorWhenWorkerAppliedTheChange()
    {
        await using var db = CreateDbContext();
        var initiator = new SysUser { PublicId = Guid.NewGuid(), Username = "solicitante" };
        var author = new SysUser { PublicId = Guid.NewGuid(), Username = "autora", IsDeleted = true };
        db.SysUsers.AddRange(initiator, author);
        var originTaskId = Guid.NewGuid();
        var audit = new AuditLog
        {
            Username = "SATAxis.Worker",
            Justification = "Pedido de la persona responsable",
            OperationReasonContextJson = JsonSerializer.Serialize(new OperationReasonContext(
                "HumanReused", "Human", initiator.PublicId, "Human", author.PublicId, originTaskId, true),
                new JsonSerializerOptions(JsonSerializerDefaults.Web))
        };
        var oldAudit = new AuditLog { Justification = "Motivo histórico sin procedencia" };
        db.AuditLogs.AddRange(audit, oldAudit);
        await db.SaveChangesAsync();

        var service = new AuditLogApplicationService(new EfApplicationDataSession(db));
        var presentation = await service.ReadReasonPresentationsAsync([audit, oldAudit]);

        Assert.Contains(audit.Id, presentation.Keys);
        var reason = presentation[audit.Id];
        Assert.Equal("HumanReused", reason.Origin);
        Assert.Equal("solicitante", reason.Initiator);
        Assert.Equal("autora", reason.Author);
        Assert.Equal(originTaskId, reason.OriginTaskId);
        Assert.DoesNotContain(oldAudit.Id, presentation.Keys);
    }

    [Theory]
    [InlineData("Definition")]
    [InlineData("Configuration")]
    public async Task ActionPolicyAuditComparesTheActualOperationSelection(string wrapper)
    {
        await using var db = CreateDbContext();
        var audit = new AuditLog
        {
            Action = "UpdateAttributes", TargetEntityType = nameof(ActionGovernancePolicy),
            OldValuesJson = """{"Name":"Política","OperationTypes":["Activate","Create"]}""",
            NewValuesJson = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [wrapper] = new { Name = "Política", OperationTypes = new[] { "Activate", "Deactivate" } },
                ["UpdateIntent"] = new { RequestedProperties = new[] { "operationTypes" } }
            })
        };
        db.AuditLogs.Add(audit);
        await db.SaveChangesAsync();

        var service = new AuditLogApplicationService(new EfApplicationDataSession(db));
        var projection = Assert.IsType<AuditChangePresentation>(await service.ReadChangesAsync(audit.Id));
        var operations = Assert.Single(projection.Changes);
        Assert.Equal("Operaciones", operations.Field);
        Assert.Equal("Activar\nCrear", operations.Before);
        Assert.Equal("Activar\nDesactivar", operations.After);
    }

    [Fact]
    public async Task AuditListAndExportDescribeTheChangedRecordAndValues()
    {
        await using var db = CreateDbContext();
        var positionId = Guid.NewGuid();
        db.SystemParameters.Add(new SystemParameter
        {
            Key = SystemTimeZoneParameter.Key,
            Value = "America/Argentina/Buenos_Aires"
        });
        db.AuditLogs.Add(new AuditLog
        {
            Username = "auditor",
            Action = "Update",
            Category = "CambioDatos",
            TargetEntityType = nameof(Position),
            TargetEntityPublicId = positionId,
            Result = "Success",
            Justification = "Alinear el nombre con la estructura vigente",
            OldValuesJson = """{"name":"Responsable"}""",
            NewValuesJson = """{"name":"Responsable principal"}"""
        });
        await db.SaveChangesAsync();

        var controller = new AuditLogsController(new AuditLogApplicationService(new EfApplicationDataSession(db)), null!);
        var list = Assert.IsType<OkObjectResult>(await controller.List(includeTechnical: true));
        var item = JsonSerializer.SerializeToElement(list.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            .GetProperty("items")[0];

        Assert.Equal(positionId, item.GetProperty("targetEntityPublicId").GetGuid());
        Assert.Equal(1, item.GetProperty("changeCount").GetInt32());
        Assert.Equal("Nombre: Responsable → Responsable principal", item.GetProperty("changeSummary").GetString());

        var export = await controller.Export(format: "csv", includeTechnical: true);
        using var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(
            new StringReader(Encoding.UTF8.GetString(export.FileContents)));
        parser.SetDelimiters(";");
        parser.HasFieldsEnclosedInQuotes = true;
        var header = parser.ReadFields()!;
        var values = parser.ReadFields()!;

        Assert.Equal(positionId.ToString(), values[Array.IndexOf(header, "Registro")]);
        Assert.Equal("Nombre: Responsable → Responsable principal", values[Array.IndexOf(header, "Cambio")]);
        Assert.Equal("Alinear el nombre con la estructura vigente", values[Array.IndexOf(header, "Motivo")]);

        var report = await new ReportService(db).QueryAsync(new(
            "AUD_ACTIVITY",
            FiltersJson: """{"selectedColumns":"registro,cambio,motivo","search":"Responsable principal","categoria":"CambioDatos","resultado":"Success","sortBy":"cambio","sortDir":"asc"}"""));
        var reportRow = Assert.Single(report.Items);
        Assert.Equal("Responsable principal", reportRow["registro"]);
        Assert.Equal("Nombre: Responsable → Responsable principal", reportRow["cambio"]);
        Assert.Equal("Alinear el nombre con la estructura vigente", reportRow["motivo"]);

        var generated = await new ReportService(db).GenerateAsync(new(
            "AUD_ACTIVITY",
            "CSV",
            FiltersJson: """{"selectedColumns":"registro,cambio,motivo","search":"Responsable principal"}"""));
        Assert.Equal("Completed", generated.Status);
        var file = await db.ReportRuns.SingleAsync(run => run.ReportCode == "AUD_ACTIVITY");
        Assert.Contains("Responsable principal", file.Content);
        Assert.Contains("Nombre: Responsable → Responsable principal", file.Content);
        Assert.Contains("Alinear el nombre con la estructura vigente", file.Content);
    }

    [Fact]
    public async Task GovernedPersonCreationDistinguishesReservationFromAppliedValues()
    {
        await using var db = CreateDbContext();
        var personId = Guid.NewGuid();
        const string inactive = """{"FirstName":"Ana","EmploymentStatus":"Inactive"}""";
        var reservation = new AuditLog { Action = "Create", Category = "CambioDatos", Result = "Success",
            TargetEntityType = nameof(Person), TargetEntityPublicId = personId, CorrelationId = "alta", NewValuesJson = inactive };
        var unrelated = new AuditLog { Action = "Create", Category = "CambioDatos", Result = "Success",
            TargetEntityType = nameof(Person), TargetEntityPublicId = Guid.NewGuid(), CorrelationId = "alta", NewValuesJson = inactive };
        var otherCorrelation = new AuditLog { Action = "Create", Category = "CambioDatos", Result = "Success",
            TargetEntityType = nameof(Person), TargetEntityPublicId = personId, CorrelationId = "otra", NewValuesJson = inactive };
        var applied = new AuditLog { Action = "ApplyPersonCreation", Category = "Actividad", Result = "Success",
            TargetEntityType = nameof(Person), TargetEntityPublicId = personId, CorrelationId = "worker",
            NewValuesJson = """{"Person":{"FirstName":"Ana","EmploymentStatus":"Active"},"OrganizationalAssignments":[]}""" };
        db.AuditLogs.AddRange(reservation, unrelated, otherCorrelation, applied,
            new AuditLog { Action = "RequestPersonCreation", Category = "Actividad", Result = "Success",
                TargetEntityType = nameof(Person), TargetEntityPublicId = personId, CorrelationId = "alta" });
        await db.SaveChangesAsync();

        var service = new AuditLogApplicationService(new EfApplicationDataSession(db));
        var controller = new AuditLogsController(service, null!);
        var list = Assert.IsType<OkObjectResult>(await controller.List(category: "CambioDatos", includeTechnical: true));
        var items = JsonSerializer.SerializeToElement(list.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            .GetProperty("items").EnumerateArray().ToArray();
        var marked = Assert.Single(items.Where(item => item.GetProperty("isPersonCreationReservation").GetBoolean()));
        Assert.Equal(personId, marked.GetProperty("targetEntityPublicId").GetGuid());
        Assert.Equal("alta", marked.GetProperty("correlationId").GetString());
        Assert.Equal(inactive, marked.GetProperty("newValuesJson").GetString());
        var before = Assert.IsType<AuditChangePresentation>(await service.ReadChangesAsync(reservation.Id));
        var after = Assert.IsType<AuditChangePresentation>(await service.ReadChangesAsync(applied.Id));
        Assert.Equal("Values", before.ChangePresentation);
        Assert.Equal("Values", after.ChangePresentation);
        Assert.Contains(before.Changes, change => change.Field == "Estado laboral" && change.After == "Inactivo");
        Assert.Contains(after.Changes, change => change.Field == "Identidad · Estado laboral" && change.After == "Activo");
    }

    [Fact]
    public async Task CreationChangesUseTheProtectedAuditReferenceAndProjectOnlyNewValues()
    {
        await using var db = CreateDbContext();
        db.AuditLogs.Add(new AuditLog
        {
            Action = "Create",
            Category = "CambioDatos",
            TargetEntityType = nameof(PersonOrganizationalAssignment),
            OldValuesJson = """{"description":"Valor anterior ajeno al alta"}""",
            NewValuesJson = """
                {"name":"Asignación","isPrimary":false,"allocationPercentage":0,
                 "closureReason":"ManualClosure","assignmentSource":"TestData","validTo":null,"password":"secreto"}
                """
        });
        await db.SaveChangesAsync();

        var controller = new AuditLogsController(new AuditLogApplicationService(new EfApplicationDataSession(db)), null!);
        var protection = new EphemeralDataProtectionProvider();
        var list = Assert.IsType<OkObjectResult>(await controller.List(includeTechnical: true, dataProtection: protection));
        var item = JsonSerializer.SerializeToElement(list.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            .GetProperty("items")[0];
        var reference = item.GetProperty("changeReference").GetString()!;
        var result = Assert.IsType<OkObjectResult>(await controller.Changes(reference, protection, default));
        var changes = Assert.IsType<AuditChangePresentation>(result.Value);
        Assert.Equal("Values", changes.ChangePresentation);
        Assert.Contains(changes.Changes, change => change.Field == "Principal" && change.After == "No" && change.AfterHasValue);
        Assert.Contains(changes.Changes, change => change.Field == "Asignación (%)" && change.After == "0" && change.AfterHasValue);
        Assert.Contains(changes.Changes, change => change.Field == "Motivo de cierre" && change.After == "Cierre manual");
        Assert.Contains(changes.Changes, change => change.Field == "Origen de la asignación" && change.After == "Datos de prueba");
        Assert.DoesNotContain(changes.Changes, change => change.Field == "Descripción" || change.After.Contains("secreto"));
        Assert.DoesNotContain(changes.Changes, change => change.Field == "Vigencia hasta" && change.AfterHasValue);
        Assert.IsType<NotFoundResult>(await controller.Changes("1", protection, default));
    }

    [Fact]
    public async Task CsvExportPreservesMultilineReasonAndPresentationColumns()
    {
        await using var db = CreateDbContext();
        var user = new SysUser { PublicId = Guid.NewGuid(), Username = "autora" };
        db.SysUsers.Add(user);
        var reason = "Necesidad; explicada con \"detalle\"\ny segunda línea";
        var taskId = Guid.NewGuid();
        db.AuditLogs.Add(new AuditLog
        {
            Timestamp = DateTimeOffset.UtcNow,
            Username = "SATAxis.Worker",
            Action = "Revert",
            TargetEntityType = "BusinessProcess",
            Result = "Success",
            Message = "Propuesta; revertida",
            Justification = reason,
            OperationReasonContextJson = JsonSerializer.Serialize(new OperationReasonContext(
                "HumanReused", "Human", user.PublicId, "Human", user.PublicId, taskId, true),
                new JsonSerializerOptions(JsonSerializerDefaults.Web))
        });
        await db.SaveChangesAsync();

        var controller = new AuditLogsController(new AuditLogApplicationService(new EfApplicationDataSession(db)), null!);
        var result = await controller.Export(format: "csv", includeTechnical: true);
        using var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(
            new StringReader(Encoding.UTF8.GetString(result.FileContents)));
        parser.SetDelimiters(";");
        parser.HasFieldsEnclosedInQuotes = true;
        var header = parser.ReadFields()!;
        var values = parser.ReadFields()!;

        Assert.Equal(header.Length, values.Length);
        Assert.Equal(reason, values[Array.IndexOf(header, "Motivo")]);
        Assert.Equal("Propuesta; revertida", values[Array.IndexOf(header, "Mensaje")]);
        Assert.Equal("HumanReused", values[Array.IndexOf(header, "ProcedenciaMotivo")]);
        Assert.Equal("autora", values[Array.IndexOf(header, "AutorMotivo")]);
        Assert.Equal(taskId.ToString(), values[Array.IndexOf(header, "TareaOrigen")]);
        Assert.True(parser.EndOfData);
    }

    [Fact]
    public void PublicSurfaceHasNoIndividualMutationOrGovernedDelete()
    {
        var methods = typeof(AuditLogsController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        Assert.DoesNotContain(methods, method => method.GetCustomAttributes()
            .Any(attribute => attribute is HttpDeleteAttribute or HttpPutAttribute or HttpPatchAttribute));
        Assert.DoesNotContain(methods, method => method.GetCustomAttributes<HttpPostAttribute>()
            .Any(attribute => (attribute.Template ?? string.Empty).Contains("delete", StringComparison.OrdinalIgnoreCase)));
        Assert.Null(ModelActionExecutionPolicies.Find(nameof(AuditLog), ExecutionOperationTypes.Delete));
    }

    private static void AssertIndex(
        Microsoft.EntityFrameworkCore.Metadata.IEntityType entity,
        params string[] properties
    )
    {
        Assert.Contains(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(properties)
            && string.IsNullOrWhiteSpace(index.GetFilter()));
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"audit-log-lifecycle-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options, new TestCurrentSysUserService());
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId { get; } = Guid.NewGuid();
        public long? SysUserId => 42;
        public string Username => "prueba-auditoria";
        public IReadOnlyList<string> Roles => new[] { "AUDITOR" };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "audit-log-lifecycle-test";
        public string RequestPath => "/tests/audit-log-lifecycle";
        public string HttpMethod => "POST";
    }
}
