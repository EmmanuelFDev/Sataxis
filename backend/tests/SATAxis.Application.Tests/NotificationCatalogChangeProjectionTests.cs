using System.Text.Json;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class NotificationCatalogChangeProjectionTests
{
    private static readonly Guid Person = Guid.Parse("d5f42513-e050-44fd-b029-4fe12b8a28ff");
    private static readonly Guid Connector = Guid.Parse("85f5a650-882d-4819-bcf2-8db7d5e33d43");
    private static readonly Guid Unit = Guid.Parse("2fada51a-8e53-484d-9df8-00729fbae25a");

    [Theory]
    [InlineData(nameof(AgileTribe), "TribeOwnerPersonId")]
    [InlineData(nameof(AgileChapter), "ChapterLeadPersonId")]
    [InlineData(nameof(AgileGuild), "CommunityLeadPersonId")]
    public void CanonicalOwnerReferenceSurvivesANameOnlyEdit(string entityType, string legacyField)
    {
        var before = new { Name = "Nombre anterior", OwnerPersonId = Person };
        var after = new Dictionary<string, object> { ["Name"] = "Nombre nuevo", [legacyField] = 42 };
        var names = ChangeReferenceNames.Read(JsonSerializer.Serialize(new[]
        {
            new { EntityType = nameof(SATAxis.Domain.Entities.Person), InternalId = 42, PublicId = Person, Name = "Responsable de prueba" }
        }));
        var change = Assert.Single(Changes(entityType, before, after, names));
        Assert.Equal("Nombre", change.Field);
        Assert.Equal("Nombre nuevo", change.After);
    }

    [Theory]
    [InlineData(nameof(Position))]
    [InlineData(nameof(LaborRole))]
    public void PartialHistoryDoesNotTurnOmittedAttributesIntoNewValues(string entityType)
    {
        var before = new { Name = "Anterior" };
        var after = new { Name = "Nuevo", Code = "EXISTENTE", Status = "Active" };
        Assert.Equal("Nombre", Assert.Single(Changes(entityType, before, after, useKnownFieldsOnly: true)).Field);
    }

    [Fact]
    public void RelationshipRemovalAndEmptyCollectionAreShownWithoutInternalIdentifiers()
    {
        var names = ChangeReferenceNames.Read(JsonSerializer.Serialize(new[]
        {
            new { EntityType = nameof(SATAxis.Domain.Entities.Connector), InternalId = 42, PublicId = Connector, Name = "Conector previo" }
        }));
        var change = Assert.Single(Changes(nameof(BusinessApplicationConnector),
            new { ConnectorIds = new[] { Connector } }, new { ConnectorIds = Array.Empty<Guid>() }, names));
        Assert.Equal("Conectores", change.Field);
        Assert.Equal("Conector previo", change.Before);
        Assert.Equal("Ninguno", change.After);
        Assert.False(change.AfterHasValue);
    }

    [Fact]
    public void RelationshipAliasAndOrderAreIgnoredButItsEffectiveChangeIsVisible()
    {
        var names = ChangeReferenceNames.Read(JsonSerializer.Serialize(new[]
        {
            new { EntityType = nameof(OrganizationUnit), InternalId = 42, PublicId = Unit, Name = "Unidad superior de prueba" }
        }));
        var before = new { ParentId = (Guid?)Unit, LaborRoleIds = new[] { Connector, Person } };
        var after = new { ParentOrganizationUnitId = 42, LaborRoleIds = new[] { Person, Connector } };
        Assert.Empty(Changes(nameof(OrganizationUnit), before, after, names));

        var moved = Assert.Single(Changes(nameof(OrganizationUnit), before,
            new { ParentOrganizationUnitId = (Guid?)null, before.LaborRoleIds }, names));
        Assert.Equal("Unidad superior", moved.Field);
        Assert.Equal("Unidad superior de prueba", moved.Before);
        Assert.False(moved.AfterHasValue);
    }

    [Fact]
    public void AppliedAggregateShowsConnectorLinksAndTheChangedTechnicalChild()
    {
        var names = ChangeReferenceNames.Read(JsonSerializer.Serialize(new[]
        {
            new { EntityType = nameof(SATAxis.Domain.Entities.Connector), InternalId = 42, PublicId = Connector, Name = "Conector previo" }
        }));
        var before = new { Baseline = new { Profile = new { Name = "Aplicación" },
            Connectors = new[] { new { ConnectorId = Connector, ExternalApplicationIdentifier = "CLAVE" } },
            Roles = new[] { new { Id = Person, Definition = new { Name = "Rol de prueba", Description = "Anterior" } } } } };
        var after = new { Baseline = new { before.Baseline.Profile,
            Connectors = Array.Empty<object>(),
            Roles = new[] { new { Id = Person, Definition = new { Name = "Rol de prueba", Description = "Nueva" } } } } };

        var changes = Changes(nameof(BusinessApplication), before, after, names);
        Assert.Contains(changes, change => change.Field == "Conectores" && !change.AfterHasValue);
        Assert.Contains(changes, change => change.Field == "Rol Técnico Rol de prueba · Descripción" && change.After == "Nueva");
        Assert.DoesNotContain(changes, change => change.Field is "Nombre" or "Otros datos");
    }

    [Fact]
    public void OperationSettingsAndProtectedChangesDoNotPublishPrivateValues()
    {
        var before = new { IsEnabled = true, Notes = "contenido reservado inicial",
            Operations = new[] { new { OperationType = "Query", TimeoutSeconds = 30, CommandTemplate = "comando reservado inicial" } } };
        var after = new { IsEnabled = false, Notes = "contenido reservado final",
            Operations = new[] { new { OperationType = "Query", TimeoutSeconds = 60, CommandTemplate = "comando reservado final" } } };
        var changes = NotificationCatalogChangeProjection.WithProtectedChanges(
            Changes(nameof(TechnicalRole), before, after), before, after);

        Assert.Contains(changes, change => change.Field == "Operaciones" && change.After.Contains("60"));
        Assert.Contains(changes, change => change.Field == "Habilitado" && change.After == "No");
        Assert.Contains(changes, change => change.Field == "Notas");
        Assert.Contains(changes, change => change.Field == "Comandos de operaciones protegidos");
        Assert.DoesNotContain("reservado", JsonSerializer.Serialize(changes));
    }

    [Fact]
    public void EmptyingProtectedValueIsDifferentFromOmittingIt()
    {
        var before = new { Notes = "contenido reservado" };
        Assert.Empty(NotificationCatalogChangeProjection.WithProtectedChanges([], before, new { }));

        var removed = Assert.Single(NotificationCatalogChangeProjection.WithProtectedChanges([], before, new { Notes = (string?)null }));
        Assert.Equal("Contenido protegido", removed.Before);
        Assert.Equal("Sin valor", removed.After);
        Assert.False(removed.AfterHasValue);
    }

    private static IReadOnlyList<SATAxis.Application.Notifications.NotificationChangeDto> Changes(
        string entityType, object before, object after, ChangeReferenceNames? names = null, bool useKnownFieldsOnly = false)
        => NotificationCatalogChangeProjection.Compare(names ?? ChangeReferenceNames.Empty,
            NotificationCatalogChangeProjection.Snapshot(before, entityType),
            NotificationCatalogChangeProjection.Snapshot(after, entityType), useKnownFieldsOnly);
}
