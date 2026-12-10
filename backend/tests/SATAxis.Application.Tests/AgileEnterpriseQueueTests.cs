using System.Reflection;
using System.Text.Json;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AgileEnterpriseQueueTests
{
    [Fact]
    public void AgileStructureSnapshotsUseTheSameStableStateForRequestAndReadModel()
    {
        var requestBuilder = typeof(AgileEnterpriseService)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(x => x.Name == "BuildStructureSnapshot"
                         && x.GetParameters()[0].ParameterType == typeof(string));
        var modelBuilder = typeof(AgileEnterpriseService)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(x => x.Name == "BuildStructureSnapshot"
                         && x.GetParameters()[0].ParameterType == typeof(AgileStructureModel));
        var tribeId = Guid.NewGuid();
        var productOwnerId = Guid.NewGuid();
        var technicalLeadId = Guid.NewGuid();
        var functionalOwnerId = Guid.NewGuid();
        var request = new SaveAgileStructureRequest(
            " SQ-PAGOS ",
            " Squad Pagos ",
            "Descripción que Squad no persiste",
            "Procesar pagos",
            "Activo",
            new DateTimeOffset(2026, 8, 20, 15, 45, 0, TimeSpan.FromHours(-3)),
            new DateTimeOffset(2026, 12, 31, 21, 0, 0, TimeSpan.FromHours(-3)),
            tribeId,
            null,
            productOwnerId,
            technicalLeadId,
            functionalOwnerId,
            null,
            "fila-volátil",
            null)
        {
            InternalTribeId = 4,
            InternalProductOwnerPersonId = 5,
            InternalTechnicalLeadPersonId = 6,
            InternalFunctionalOwnerPersonId = 7
        };
        var model = new AgileStructureModel(
            Guid.NewGuid(),
            "Squad",
            "SQ-PAGOS",
            "Squad Pagos",
            string.Empty,
            "Procesar pagos",
            "Activo",
            request.ValidFrom,
            request.ValidTo,
            tribeId,
            "Tribe con nombre derivado",
            null,
            string.Empty,
            productOwnerId,
            "Responsable de producto",
            technicalLeadId,
            "Líder técnico",
            functionalOwnerId,
            "Responsable funcional",
            null,
            string.Empty,
            999,
            88,
            77,
            "otra-fila-volátil",
            42,
            4,
            null,
            5,
            6,
            7,
            null);

        var fromRequest = requestBuilder.Invoke(null, new object?[] { "Squad", 42L, request, "Activo", false });
        var fromModel = modelBuilder.Invoke(null, new object?[] { model, false });

        Assert.Equal(JsonSerializer.Serialize(fromModel), JsonSerializer.Serialize(fromRequest));
    }

    [Fact]
    public void TribeSnapshotCarriesBusinessProcessInternalIdsToTheWorker()
    {
        var requestBuilder = typeof(AgileEnterpriseService)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(x => x.Name == "BuildStructureSnapshot"
                         && x.GetParameters()[0].ParameterType == typeof(string));
        var request = new SaveAgileStructureRequest(
            "TR-VENTAS",
            "Tribe Ventas",
            "",
            "",
            "Activo",
            null,
            null,
            null,
            Guid.NewGuid(),
            null,
            null,
            null,
            null,
            "Vinculación de procesos",
            null)
        {
            InternalOwnerPersonId = 4,
            InternalBusinessProcessIds = [11, 12]
        };

        var snapshot = requestBuilder.Invoke(null, new object?[] { "Tribe", 42L, request, "Activo", false });
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(snapshot));
        var processIds = document.RootElement.GetProperty("BusinessProcessIds")
            .EnumerateArray()
            .Select(value => value.GetInt64())
            .ToArray();

        Assert.Equal(new long[] { 11, 12 }, processIds);
    }

    [Fact]
    public void PersonAgileAssignmentCreateAndRemovalShareTheSameActiveSnapshot()
    {
        var valueBuilder = typeof(AgileEnterpriseService)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(x => x.Name == "BuildPersonAgileRoleAssignmentSnapshot"
                         && x.GetParameters()[0].ParameterType == typeof(long));
        var rowBuilder = typeof(AgileEnterpriseService)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(x => x.Name == "BuildPersonAgileRoleAssignmentSnapshot"
                         && x.GetParameters()[0].ParameterType != typeof(long));
        var validFrom = new DateTimeOffset(2026, 8, 20, 15, 45, 0, TimeSpan.FromHours(-3));
        var validTo = new DateTimeOffset(2026, 12, 31, 21, 0, 0, TimeSpan.FromHours(-3));
        var row = new Dictionary<string, object?>
        {
            ["Id"] = 73L,
            ["PersonId"] = 11L,
            ["StructureType"] = "Squad",
            ["TribeId"] = null,
            ["SquadId"] = 22L,
            ["ChapterId"] = null,
            ["GuildId"] = null,
            ["AgileRoleId"] = 31L,
            ["AssignmentMode"] = "Temporal",
            ["StartDate"] = validFrom,
            ["EndDate"] = validTo,
            ["Status"] = "Activo"
        };

        var created = valueBuilder.Invoke(null, new object?[]
        {
            73L, 11L, "Squad", null, 22L, null, null, 31L, "Temporal", validFrom, validTo, "Activo"
        });
        var beforeRemoval = rowBuilder.Invoke(null, new object?[] { row, null });
        var afterRemoval = rowBuilder.Invoke(null, new object?[] { row, "Removido" });

        Assert.Equal(JsonSerializer.Serialize(created), JsonSerializer.Serialize(beforeRemoval));
        using var activeDocument = JsonDocument.Parse(JsonSerializer.Serialize(created));
        using var removedDocument = JsonDocument.Parse(JsonSerializer.Serialize(afterRemoval));
        Assert.False(activeDocument.RootElement.GetProperty("IsDeleted").GetBoolean());
        Assert.True(removedDocument.RootElement.GetProperty("IsDeleted").GetBoolean());
    }

    [Theory]
    [InlineData(false, null, "Activo", true, "AssignRelation")]
    [InlineData(true, "Activo", "Activo", true, "ChangeTechnicalComposition")]
    [InlineData(true, "Activo", "Activo", false, "UpdateAttributes")]
    [InlineData(true, "Activo", "Inactivo", true, "Deactivate")]
    [InlineData(true, "Inactivo", "Activo", true, "Activate")]
    public void StructureRoleConfigurationClassifiesNewRelationBeforeItsTechnicalComposition(
        bool configurationExists,
        string? previousStatus,
        string resultingStatus,
        bool hasTechnicalChange,
        string expectedOperationType
    )
    {
        var resolver = typeof(AgileEnterpriseService).GetMethod(
            "ResolveStructureRoleConfigurationOperationType",
            BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("No se encontró el clasificador de la configuración del Rol Agile.");

        var operationType = resolver.Invoke(null, new object?[] { configurationExists, previousStatus, resultingStatus, hasTechnicalChange });

        Assert.Equal(expectedOperationType, operationType);
    }

    [Fact]
    public void AgileStructureRoleConfigurationDoesNotExposeRestorationContract()
    {
        Assert.Null(typeof(PrepareEntityAccessChangeTaskRequest).GetProperty("RestorationSourceTaskId"));
        Assert.Null(typeof(PrepareEntityAccessChangeTaskRequest).GetProperty("RestorationCandidates"));
        Assert.Null(typeof(SATAxis.Domain.Entities.PersonAgileRoleAssignment).GetProperty("RestoredFromPersonAgileRoleAssignmentId"));
    }
}
