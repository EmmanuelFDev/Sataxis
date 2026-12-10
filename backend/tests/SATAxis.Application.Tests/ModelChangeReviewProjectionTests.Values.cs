using System.Text.Json;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class ModelChangeReviewProjectionTests
{
    [Theory]
    [InlineData("recipients", "applicationId")]
    [InlineData("roleRelations", "contributingTechnicalRoleId")]
    public void AccountDestinationsAndContributingRolesUseTheirActualSnapshotIdentifiers(string collection, string identifier)
    {
        var item = new Dictionary<string, object> { [identifier] = Guid.NewGuid(), ["status"] = "Active" };
        if (collection == "recipients") item["connectorId"] = Guid.NewGuid();
        var before = JsonSerializer.SerializeToElement(new Dictionary<string, object> { [collection] = new[] { item } });
        item["status"] = "Inactive";
        var after = JsonSerializer.SerializeToElement(new Dictionary<string, object> { [collection] = new[] { item } });
        var change = Assert.Single(ModelChangeReviewProjection.Read(ChangeReferenceNames.Empty, before, after));
        var previous = Assert.Single(change.BeforeValue!.Items);
        var proposed = Assert.Single(change.AfterValue!.Items);
        Assert.NotNull(previous.Key);
        Assert.Equal(previous.Key, proposed.Key);
    }

    [Theory]
    [InlineData("access-change-approve", "decide", "Decidir aprobaciones", 3)]
    [InlineData("access-change-tasks", "dispatch", "Enviar al Worker", 3)]
    [InlineData("access-change-tasks", "retryDispatch", "Reintentar envío", 3)]
    [InlineData("access-change-tasks", "withdraw", "Retirar solicitud", 3)]
    public void SpecificPermissionActionsAreLegibleAndStructured(string menu, string action, string expected, int version)
    {
        var permission = new Dictionary<string, object> { ["menuKey"] = menu, ["view"] = menu == "access-change-tasks", ["create"] = false, ["edit"] = false, ["delete"] = false };
        if (menu == "access-change-approve") permission["decide"] = true;
        else foreach (var key in new[] { "dispatch", "retryDispatch", "withdraw" }) permission[key] = key == action;
        var json = JsonSerializer.Serialize(new { version, permissions = new[] { permission } });
        var change = Assert.Single(ModelChangeReviewProjection.Read(ChangeReferenceNames.Empty,
            JsonSerializer.SerializeToElement(new { }), JsonSerializer.SerializeToElement(new { sysMenuPermissionsJson = json })));
        Assert.Contains(expected, change.After);
        Assert.DoesNotContain(menu + ":", change.After);
        Assert.Contains(expected, Assert.Single(Assert.Single(change.AfterValue!.Items).Properties).Value);
        Assert.Equal(json, JsonSerializer.SerializeToElement(new { sysMenuPermissionsJson = json }).GetProperty("sysMenuPermissionsJson").GetString());
    }

    [Fact]
    public void LegacyMenuV2PreservesOnlyItsRecordedCrudActions()
    {
        const string json = "{\"version\":2,\"permissions\":[{\"menuKey\":\"sysusers\",\"view\":true,\"create\":false,\"edit\":true,\"delete\":false}]}";
        var change = Assert.Single(ModelChangeReviewProjection.Read(ChangeReferenceNames.Empty,
            JsonSerializer.SerializeToElement(new { }), JsonSerializer.SerializeToElement(new { sysMenuPermissionsJson = json })));
        Assert.Equal("Usuarios del Sistema: Ver, Editar", change.After);
        Assert.Equal("Ver, Editar", Assert.Single(Assert.Single(change.AfterValue!.Items).Properties).Value);
    }

    [Fact]
    public void StructuredRecordsKeepIdentityAndNeverParseNamesOrExposeProtectedProperties()
    {
        var account = Guid.NewGuid(); var app = Guid.NewGuid(); var connector = Guid.NewGuid();
        var first = JsonSerializer.SerializeToElement(new { destinations = new[] { new { accountId = account, businessApplicationId = app,
            connectorId = connector, name = "A: B; C · D", status = "Active", password = "NO_PUBLICAR" } } });
        var second = JsonSerializer.SerializeToElement(new { destinations = new[] { new { accountId = account, businessApplicationId = app,
            connectorId = connector, name = "Otro nombre", status = "Inactive", password = "OTRO_SECRETO" } } });
        var change = Assert.Single(ModelChangeReviewProjection.Read(ChangeReferenceNames.Empty, first, second));
        var before = Assert.Single(change.BeforeValue!.Items); var after = Assert.Single(change.AfterValue!.Items);
        Assert.Equal(before.Key, after.Key); Assert.NotNull(before.Key);
        Assert.Equal("Records", change.AfterValue.Kind);
        Assert.Contains(after.Properties, property => property.Label == "Estado" && property.Value == "Inactivo");
        Assert.True(after.HasProtectedContent);
        Assert.DoesNotContain("NO_PUBLICAR", JsonSerializer.Serialize(change));
        Assert.DoesNotContain("OTRO_SECRETO", JsonSerializer.Serialize(change));
        Assert.Contains("A: B; C · D", change.Before); // La cadena original sigue disponible.
    }

    [Theory]
    [InlineData("AutomaticUniqueCandidate", "Selección automática: único candidato")]
    [InlineData("IncidentResolution", "Resolución del requisito de Cuenta")]
    public void RecipientSelectionSourceUsesBusinessLabels(string source, string expected)
    {
        var change = Assert.Single(ModelChangeReviewProjection.Read(ChangeReferenceNames.Empty,
            JsonSerializer.SerializeToElement(new { }), JsonSerializer.SerializeToElement(new { selectionSource = source })));
        Assert.Equal(expected, change.After);
    }
}
