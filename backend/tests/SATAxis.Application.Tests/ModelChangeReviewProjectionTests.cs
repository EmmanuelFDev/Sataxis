using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Domain.Common;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class ModelChangeReviewProjectionTests
{
    [Theory]
    [InlineData("Tribe")]
    [InlineData("Squad")]
    [InlineData("Chapter")]
    [InlineData("Guild")]
    public async Task TypedAgileStructureReferenceDoesNotProduceAnAdditionalHiddenChange(string kind)
    {
        await using var db = Context();
        // Esta prueba de presentación no depende de relaciones SQL ni de políticas de alta.
        PublicEntity structure = kind switch
        {
            "Tribe" => new AgileTribe { Code = "CTX", Name = "Estructura visible" },
            "Squad" => new AgileSquad { Code = "CTX", Name = "Estructura visible" },
            "Chapter" => new AgileChapter { Code = "CTX", Name = "Estructura visible" },
            _ => new AgileGuild { Code = "CTX", Name = "Estructura visible" }
        };
        db.Add(structure); await db.SaveChangesAsync();
        var empty = JsonSerializer.SerializeToElement(new { });
        var selected = JsonSerializer.SerializeToElement(new Dictionary<string, object?>
        {
            ["structureType"] = kind, ["structureId"] = structure.Id, [kind + "Id"] = structure.Id
        });
        foreach (var removal in new[] { false, true })
        {
            var changes = await ModelChangeReviewProjection.ReadAsync(db, removal ? selected : empty, removal ? empty : selected, default);
            Assert.Equal(2, changes.Count);
            var reference = Assert.Single(changes, change => change.Field == kind);
            Assert.Contains("Estructura visible", removal ? reference.Before : reference.After);
            Assert.DoesNotContain(changes, change => change.Field == "Otros datos");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnrepresentedAgileStructureIdKeepsItsProtectedChange(bool conflictingTypedReference)
    {
        await using var db = Context();
        var empty = JsonSerializer.SerializeToElement(new { });
        var values = new Dictionary<string, object?> { ["StructureType"] = "Guild", ["StructureId"] = 74295L };
        if (conflictingTypedReference) values["GuildId"] = 7L;
        var after = JsonSerializer.SerializeToElement(values);
        var changes = await ModelChangeReviewProjection.ReadAsync(db, empty, after, default);
        Assert.Single(changes, change => change.Field == "Otros datos");
        Assert.DoesNotContain("74295", JsonSerializer.Serialize(changes));
    }

    [Fact]
    public async Task ChangingOnlyTheDerivedStructureIdDoesNotHideAnInconsistentSnapshot()
    {
        await using var db = Context();
        var before = JsonSerializer.SerializeToElement(new { StructureType = "Guild", StructureId = 7L, GuildId = 7L });
        var after = JsonSerializer.SerializeToElement(new { StructureType = "Guild", StructureId = 74295L, GuildId = 7L });
        var change = Assert.Single(await ModelChangeReviewProjection.ReadAsync(db, before, after, default));
        Assert.Equal("Otros datos", change.Field);
        Assert.DoesNotContain("74295", change.Before + change.After);
    }

    [Theory]
    [InlineData("Published", "Publicado")]
    [InlineData("Loaded", "Cargado")]
    [InlineData("Obsolete", "Obsoleto")]
    [InlineData("Archived", "Archivado")]
    [InlineData("Revoked", "Revocado")]
    [InlineData("Expired", "Vencido")]
    [InlineData("Running", "En ejecución")]
    [InlineData("Failed", "Fallido")]
    [InlineData("PendingApproval", "Pendiente de aprobación")]
    [InlineData("PendingVerification", "Pendiente de verificación")]
    [InlineData("PendingExecution", "Pendiente de ejecución")]
    [InlineData("Verified", "Verificado")]
    public async Task LifecycleStatusesAreTranslatedWithoutRewritingTheRegisteredSnapshot(string status, string expected)
    {
        // Sólo se comprueba presentación: este caso no depende de semántica relacional.
        await using var db = Context();
        var before = JsonSerializer.SerializeToElement(new { Status = "Draft", Name = "Draft" });
        var after = JsonSerializer.SerializeToElement(new { Status = status, Name = status });

        var changes = await ModelChangeReviewProjection.ReadAsync(db, before, after, default);

        Assert.Contains(changes, change => change.Field == "Estado" && change.Before == "Borrador" && change.After == expected);
        Assert.Contains(changes, change => change.Field == "Nombre" && change.Before == "Draft" && change.After == status);
        Assert.Equal(status, ModelChangeReviewProjection.Text(ModelChangeReviewProjection.Property(after, "Status")));
    }

    [Fact]
    public async Task MatrixPublicationShowsTheEffectiveAndProposedHeadersWithoutRawHashesOrUnrelatedApplicationChanges()
    {
        await using var db = Context();
        var before = JsonSerializer.SerializeToElement(new { matrixId = Guid.NewGuid(), versionId = Guid.NewGuid(), versionNumber = 1,
            rowCount = 2, contentHash = "HASH_ANTERIOR", status = "Published", isBaseline = true,
            definition = new { name = "Vigente", description = "Anterior", effectiveTo = (string?)null } });
        var after = JsonSerializer.SerializeToElement(new { matrixId = Guid.NewGuid(), versionId = Guid.NewGuid(), versionNumber = 2,
            rowCount = 3, contentHash = "HASH_PROPUESTO", status = "Published", isBaseline = true,
            definition = new { name = "Propuesta", description = "Nueva", effectiveTo = "2027-01-01T00:00:00Z" } });
        var changes = await ModelChangeReviewProjection.ReadAsync(db, before, after, default);
        Assert.Contains(changes, x => x.Field == "Nombre" && x.Before == "Vigente" && x.After == "Propuesta");
        Assert.Contains(changes, x => x.Field == "Descripción" && x.Before == "Anterior" && x.After == "Nueva");
        Assert.Contains(changes, x => x.Field == "Versión" && x.Before == "1" && x.After == "2");
        Assert.Contains(changes, x => x.Field == "Cantidad de filas" && x.Before == "2" && x.After == "3");
        Assert.Contains(changes, x => x.Field == "Vigencia hasta");
        Assert.Equal(5, changes.Count);
        Assert.DoesNotContain("HASH_", JsonSerializer.Serialize(changes));
        Assert.DoesNotContain(changes, x => x.Field == "Otros datos" || x.Field == "Conectores");
    }

    [Fact]
    public async Task UserAndTemplateReviewsShowSelectedGroupsAndFieldDefinitionsWithoutVersions()
    {
        await using var db = Context();
        var group = new SysGroup { Code = "OPERADORES", Name = "Operadores", IsActive = true };
        db.Add(group); await db.SaveChangesAsync();
        var before = JsonSerializer.SerializeToElement(new { displayName = "Anterior", sysGroupIds = Array.Empty<Guid>(),
            fields = Array.Empty<object>(), sysGroupCollectionVersion = "VERSION_ANTERIOR", creationPending = true });
        var after = JsonSerializer.SerializeToElement(new { displayName = "Propuesto", sysGroupIds = new[] { group.PublicId },
            fields = new[] { new { internalName = "centro", displayName = "Centro de costo", fieldType = "Text", isRequired = true, sortOrder = 2, description = "Referencia contable" } },
            sysGroupCollectionVersion = "VERSION_NUEVA", creationPending = false });
        var changes = await ModelChangeReviewProjection.ReadAsync(db, before, after, default);
        Assert.Contains(changes, x => x.Field == "Nombre visible" && x.Before == "Anterior" && x.After == "Propuesto");
        Assert.Contains(changes, x => x.Field == "Grupos de acceso del Sistema" && x.After.Contains("Operadores"));
        Assert.Contains(changes, x => x.Field == "Campos de la Plantilla" && x.After.Contains("Centro de costo") && x.After.Contains("Referencia contable"));
        var serialized = JsonSerializer.Serialize(changes);
        Assert.DoesNotContain("VERSION_", serialized);
        Assert.DoesNotContain("creationPending", serialized);
        Assert.DoesNotContain(group.PublicId.ToString(), serialized);
    }

    [Fact]
    public async Task SecurityReviewShowsRoleNamesAndMenuActionsWithoutCollectionVersions()
    {
        await using var db = Context();
        var first = new SysRole { Code = "LECTURA", Name = "Consulta", IsActive = true };
        var second = new SysRole { Code = "GESTION", Name = "Gestión", IsActive = true };
        db.SysRoles.AddRange(first, second); await db.SaveChangesAsync();
        var before = JsonSerializer.SerializeToElement(new { sysRoleIds = new[] { first.PublicId }, groupSource = "Internal",
            sysRoleCollectionVersion = "VERSION_ANTERIOR", sysMenuPermissionsJson = "{\"version\":1,\"permissions\":[]}" });
        var after = JsonSerializer.SerializeToElement(new { sysRoleIds = new[] { second.PublicId }, groupSource = "ActiveDirectory",
            sysRoleCollectionVersion = "VERSION_NUEVA", sysMenuPermissionsJson = "{\"version\":1,\"permissions\":[{\"menuKey\":\"sysusers\",\"view\":true,\"create\":false,\"edit\":true,\"delete\":false}]}" });
        var changes = await ModelChangeReviewProjection.ReadAsync(db, before, after, default);
        Assert.Contains(changes, x => x.Field == "Roles de acceso del Sistema" && x.Before.Contains("Consulta") && x.After.Contains("Gestión"));
        Assert.Contains(changes, x => x.Field == "Origen del Grupo" && x.Before == "Interno" && x.After == "Active Directory");
        Assert.Contains(changes, x => x.Field == "Permisos de menú" && x.Before == "Sin permisos explícitos" && x.After == "Usuarios del Sistema: Ver, Editar");
        var serialized = JsonSerializer.Serialize(changes);
        Assert.DoesNotContain("VERSION_", serialized);
        Assert.DoesNotContain(first.PublicId.ToString(), serialized);
        Assert.DoesNotContain("Otros datos", serialized);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SecurityMembershipReviewShowsUsersAndPeopleWithoutExposingTechnicalMetadata(bool internalReferences)
    {
        // Presentación de snapshots: no pretende acreditar restricciones ni concurrencia del proveedor.
        await using var db = Context();
        var person = new Person { FirstName = "Ana", LastName = "Prueba", EmployeeNumber = "QA" };
        db.Persons.Add(person); await db.SaveChangesAsync();
        var previous = new SysUser { Username = "anterior", DisplayName = "Alias que no identifica una Persona", IsActive = true };
        var next = new SysUser { Username = "nueva", PersonId = person.Id, DisplayName = "Alias distinto", IsActive = true };
        db.SysUsers.AddRange(previous, next); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        object[] oldIds = internalReferences ? [previous.Id] : [previous.PublicId];
        object[] newIds = internalReferences ? [next.Id] : [next.PublicId];
        var before = JsonSerializer.SerializeToElement(new { sysUserIds = oldIds, sysUserCollectionVersion = "VERSION_ANTERIOR" });
        var after = JsonSerializer.SerializeToElement(new { sysUserIds = newIds, sysUserCollectionVersion = "VERSION_NUEVA" });

        var change = Assert.Single(await ModelChangeReviewProjection.ReadAsync(db, before, after, default));
        Assert.Equal("Usuarios del Sistema", change.Field);
        Assert.Equal("anterior", change.Before);
        Assert.Equal("nueva\nAna Prueba", change.After);
        Assert.DoesNotContain("VERSION_", JsonSerializer.Serialize(change));
        Assert.DoesNotContain("Alias", JsonSerializer.Serialize(change));
        Assert.DoesNotContain(next.PublicId.ToString(), JsonSerializer.Serialize(change));
        Assert.DoesNotContain("Otros datos", JsonSerializer.Serialize(change));

        var empty = JsonSerializer.SerializeToElement(new { sysUserIds = Array.Empty<Guid>(), sysUserCollectionVersion = "VERSION_VACIA" });
        var removal = Assert.Single(await ModelChangeReviewProjection.ReadAsync(db, after, empty, default));
        Assert.Equal("nueva\nAna Prueba", removal.Before);
        Assert.Equal("Ninguno", removal.After);
        Assert.False(removal.AfterHasValue);
    }

    [Fact]
    public async Task SecurityMembershipVersionsAndOrderDoNotCreateChangesAndMissingUsersStayExplicit()
    {
        await using var db = Context();
        var first = Guid.NewGuid(); var second = Guid.NewGuid();
        var before = JsonSerializer.SerializeToElement(new { sysUserIds = new[] { first, second }, sysUserCollectionVersion = "VERSION_ANTERIOR" });
        var reordered = JsonSerializer.SerializeToElement(new { SysUserIds = new[] { second, first }, SysUserCollectionVersion = "VERSION_NUEVA" });
        Assert.Empty(await ModelChangeReviewProjection.ReadAsync(db, before, reordered, default));
        var empty = JsonSerializer.SerializeToElement(new { sysUserIds = Array.Empty<Guid>() });
        var change = Assert.Single(await ModelChangeReviewProjection.ReadAsync(db, empty, before, default));
        Assert.Equal("Referencia no disponible\n\nReferencia no disponible", change.After);
        Assert.DoesNotContain(first.ToString(), JsonSerializer.Serialize(change));
        Assert.DoesNotContain("VERSION_", JsonSerializer.Serialize(change));
    }

    private static SataxisDbContext Context() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task ReadsTheProposedApplicationProfileRatherThanTheRepeatedBaseline()
    {
        await using var db = Context();
        var baseline = new { profile = new { code = "APP", name = "Aplicación anterior", description = "Original", status = "Active", criticality = "Medium" }, connectors = new object[0] };
        var before = JsonSerializer.SerializeToElement(new { baseline, definition = (object?)null });
        var after = JsonSerializer.SerializeToElement(new { baseline, definition = new
        {
            application = new { code = "APP", name = "Aplicación propuesta", description = "Original", status = "Inactive", criticality = "High", connectorIds = new Guid[0] },
            permissions = new object[0], roles = new object[0]
        }});
        var changes = await ModelChangeReviewProjection.ReadAsync(db, before, after, default);
        Assert.Contains(changes, x => x.Field == "Nombre" && x.Before == "Aplicación anterior" && x.After == "Aplicación propuesta");
        Assert.Contains(changes, x => x.Field == "Estado" && x.Before == "Activo" && x.After == "Inactivo");
        Assert.Contains(changes, x => x.Field == "Criticidad" && x.Before == "Media" && x.After == "Alta");
        Assert.DoesNotContain(changes, x => x.Field == "Descripción" || x.Field == "Código");
        Assert.Equal("Aplicación anterior", ModelChangeReviewProjection.Text(ModelChangeReviewProjection.Property(
            ModelChangeReviewProjection.Profile(before, false), "name")));
    }

    [Fact]
    public async Task ResolvesReferencesAndCollectionsWithoutPublishingInternalIdentifiers()
    {
        await using var db = Context();
        var first = new LaborRole { Id = 712345, Code = "A", Name = "Analista", Status = "Active" };
        var second = new LaborRole { Id = 812345, Code = "B", Name = "Supervisor", Status = "Active" };
        db.LaborRoles.AddRange(first, second); await db.SaveChangesAsync();
        var before = JsonSerializer.SerializeToElement(new { LaborRoleIds = new[] { first.PublicId }, Name = "Posición" });
        var after = JsonSerializer.SerializeToElement(new { LaborRoleIds = new[] { second.PublicId }, Name = "Posición" });
        var change = Assert.Single(await ModelChangeReviewProjection.ReadAsync(db, before, after, default));
        Assert.Equal("Roles Laborales", change.Field); Assert.Contains("Analista", change.Before); Assert.Contains("Supervisor", change.After);
        Assert.DoesNotContain("712345", JsonSerializer.Serialize(change));
        Assert.DoesNotContain(first.PublicId.ToString(), JsonSerializer.Serialize(change));
    }

    [Fact]
    public async Task OmitsCredentialsCiphertextAndTechnicalMetadataWhileIndicatingTheirChange()
    {
        await using var db = Context();
        using var before = JsonDocument.Parse("""{"name":"Conexión","credentials":{"password":"VALOR_SECRETO_ANTERIOR"},"configuration":{"host":"anterior","password":"SECRETO_CONFIG_ANTERIOR"},"rowVersion":"VERSION_ANTERIOR","protectedCredentials":"CIFRADO_ANTERIOR","id":123456}""");
        using var after = JsonDocument.Parse("""{"name":"Conexión","credentials":{"password":"VALOR_SECRETO_NUEVO"},"configuration":{"host":"nuevo","password":"SECRETO_CONFIG_NUEVO"},"rowVersion":"VERSION_NUEVA","protectedCredentials":"CIFRADO_NUEVO","id":654321}""");
        var changes = await ModelChangeReviewProjection.ReadAsync(db, before.RootElement, after.RootElement, default);
        Assert.Contains(changes, x => x.Field == "Credenciales");
        Assert.Contains(changes, x => x.Field == "Configuración · Servidor" && x.Before == "anterior" && x.After == "nuevo");
        Assert.Contains(changes, x => x.Field == "Configuración · Otros datos");
        var json = JsonSerializer.Serialize(changes);
        foreach (var marker in new[] { "VALOR_SECRETO", "SECRETO_CONFIG", "CIFRADO", "VERSION_", "123456", "654321" }) Assert.DoesNotContain(marker, json);
        using var opaqueBefore = JsonDocument.Parse("""{"definition":"SCRIPT_ANTERIOR"}""");
        using var opaqueAfter = JsonDocument.Parse("""{"definition":"SCRIPT_NUEVO"}""");
        var opaqueChange = Assert.Single(await ModelChangeReviewProjection.ReadAsync(db, opaqueBefore.RootElement, opaqueAfter.RootElement, default));
        Assert.Equal("Otros datos", opaqueChange.Field); Assert.DoesNotContain("SCRIPT_", JsonSerializer.Serialize(opaqueChange));
    }

    [Fact]
    public async Task DoesNotInventAChangeFromArrayOrderOrPropertyCasing()
    {
        await using var db = Context();
        using var before = JsonDocument.Parse("""{"Name":"Igual","Operations":[{"OperationType":"Grant","TimeoutSeconds":20},{"OperationType":"Revoke","TimeoutSeconds":10}]}""");
        using var after = JsonDocument.Parse("""{"name":"Igual","operations":[{"timeoutSeconds":10,"operationType":"Revoke"},{"timeoutSeconds":20,"operationType":"Grant"}]}""");
        Assert.Empty(await ModelChangeReviewProjection.ReadAsync(db, before.RootElement, after.RootElement, default));
    }

    [Fact]
    public async Task ApplicationChildChangesUseTheirFrozenDefinitionAndDoNotCompareAgainstTheLiveModel()
    {
        await using var db = Context();
        var permissionId = Guid.NewGuid();
        var baseline = new { profile = new { name = "APP" }, connectors = new object[0],
            permissions = new[] { new { id = permissionId, rowVersion = "AQ==",
                definition = new { name = "Consultar", description = "Antes" } } }, roles = new object[0] };
        var before = JsonSerializer.SerializeToElement(new { baseline, definition = (object?)null });
        var after = JsonSerializer.SerializeToElement(new { baseline, definition = new { application = new { name = "APP", connectorIds = new Guid[0] },
            permissions = new[] {
                new { id = (Guid?)permissionId, operation = "Save", definition = new { name = "Consultar", description = "Después" } },
                new { id = (Guid?)null, operation = "Save", definition = new { name = "Exportar", description = "" } }
            }, roles = new object[0] } });
        var changes = await ModelChangeReviewProjection.ReadAsync(db, before, after, default);
        Assert.Contains(changes, x => x.Field == "Permiso Técnico Consultar · Descripción" && x.Before == "Antes" && x.After == "Después" && !x.IsNewValue);
        var created = Assert.Single(changes, x => x.IsNewValue);
        Assert.Equal("Permiso Técnico Exportar · Nombre", created.Field);
        Assert.Equal("", created.Before);
        Assert.Equal("Exportar", created.After);
        Assert.DoesNotContain(changes, x => x.Field == "Permiso Técnico Consultar · Nombre");
    }

    [Fact]
    public async Task TechnicalAccessValuesUseFieldLabelsWithoutTranslatingCodesOrReferences()
    {
        await using var db = Context();
        using var after = JsonDocument.Parse("""
            {"code":"AdGroupMembership","action":"AdGroupMembership","materializationMode":"PlatformEntitlement",
             "defaultTargetScope":"RoleOnly","resource":{"resourceType":"ActiveDirectoryGroup",
             "externalReferenceType":"SamAccountName","externalReference":"SamAccountName"},
             "operations":[{"operationType":"Rollback","executionMode":"InheritConnector","configurationSource":"Inherited"}]}
            """);
        var changes = await ModelChangeReviewProjection.ReadAsync(db, default, after.RootElement, default);
        Assert.Contains(changes, x => x.Field == "Código" && x.After == "AdGroupMembership");
        Assert.Contains(changes, x => x.Field == "Acción" && x.After == "Grupo de Active Directory");
        Assert.Contains(changes, x => x.Field == "Materialización" && x.After == "Acceso físico de la plataforma");
        Assert.Contains(changes, x => x.Field == "Ámbito predeterminado" && x.After == "Sólo el Rol Técnico");
        Assert.Contains(changes, x => x.Field == "Recurso Técnico · Tipo de recurso" && x.After == "Grupo de Active Directory");
        Assert.Contains(changes, x => x.Field == "Recurso Técnico · Tipo de referencia externa" && x.After.Contains("Nombre de cuenta"));
        Assert.Contains(changes, x => x.Field == "Recurso Técnico · Referencia externa" && x.After == "SamAccountName");
        Assert.Contains(changes, x => x.Field == "Operaciones" && x.After.Contains("Reversión") && x.After.Contains("Heredar del Conector"));
    }

    [Theory]
    [InlineData("{}", "{\"Name\":\"Nueva\"}", "Sin valor", "Nueva")]
    [InlineData("{\"Description\":\"Anterior\"}", "{\"Description\":null}", "Anterior", "Sin valor")]
    public async Task ShowsCreationAndClearedValues(string before, string after, string oldValue, string newValue)
    {
        await using var db = Context(); using var first = JsonDocument.Parse(before); using var second = JsonDocument.Parse(after);
        var change = Assert.Single(await ModelChangeReviewProjection.ReadAsync(db, first.RootElement, second.RootElement, default));
        Assert.Equal(oldValue, change.Before); Assert.Equal(newValue, change.After);
    }

    [Fact]
    public async Task MarksAnEmptyCollectionAsAbsentForCreationPresentation()
    {
        await using var db = Context();
        using var before = JsonDocument.Parse("{}");
        using var after = JsonDocument.Parse("""{"PersonIds":[]}""");
        var change = Assert.Single(await ModelChangeReviewProjection.ReadAsync(db, before.RootElement, after.RootElement, default));
        Assert.Equal("Identidades", change.Field);
        Assert.False(change.AfterHasValue);
    }

    [Fact]
    public async Task PersonEmploymentChangesAreVisibleAlongWithTheProfileChange()
    {
        await using var db = Context();
        var person = new Person { FirstName = "Ana", LastName = "Prueba", EmployeeNumber = "123", Notes = "Antes" };
        var before = JsonSerializer.SerializeToElement(PersonUpdateSnapshot.Capture(person));
        person.FirstName = "Ana María"; person.EmploymentType = "Contractor"; person.DocumentNumber = "12345678";
        person.HireDate = DateTimeOffset.Parse("2026-01-01T00:00:00Z"); person.Notes = "Después";
        var after = JsonSerializer.SerializeToElement(PersonUpdateSnapshot.Capture(person));
        var changes = await ModelChangeReviewProjection.ReadAsync(db, before, after, default);
        Assert.Equal(5, changes.Count);
        foreach (var field in new[] { "Nombres", "Tipo de contratación", "Documento", "Fecha de ingreso", "Notas" })
            Assert.Contains(changes, x => x.Field == field && x.Before != x.After);
    }

    [Fact]
    public async Task UnrecognizedFieldsAreReportedEvenWhenThereAreAlsoReadableChanges()
    {
        await using var db = Context();
        using var before = JsonDocument.Parse("""{"Name":"Antes","AdditionalDefinition":"PRIVADO_ANTERIOR"}""");
        using var after = JsonDocument.Parse("""{"Name":"Después","AdditionalDefinition":"PRIVADO_NUEVO"}""");
        var changes = await ModelChangeReviewProjection.ReadAsync(db, before.RootElement, after.RootElement, default);
        Assert.Contains(changes, x => x.Field == "Nombre");
        Assert.Contains(changes, x => x.Field == "Otros datos" && x.After.Contains("sin comparación legible"));
        Assert.DoesNotContain("PRIVADO_", JsonSerializer.Serialize(changes));
    }

    [Fact]
    public async Task EnumTranslationsDoNotRewriteNamesCodesOrFreeText()
    {
        await using var db = Context();
        using var before = JsonDocument.Parse("""{"Name":"Active","Code":"High","Description":"Annual","Status":"Active"}""");
        using var after = JsonDocument.Parse("""{"Name":"Inactive","Code":"Medium","Description":"Monthly","Status":"Inactive"}""");
        var changes = await ModelChangeReviewProjection.ReadAsync(db, before.RootElement, after.RootElement, default);
        Assert.Contains(changes, x => x.Field == "Nombre" && x.Before == "Active" && x.After == "Inactive");
        Assert.Contains(changes, x => x.Field == "Código" && x.Before == "High" && x.After == "Medium");
        Assert.Contains(changes, x => x.Field == "Descripción" && x.Before == "Annual" && x.After == "Monthly");
        Assert.Contains(changes, x => x.Field == "Estado" && x.Before == "Activo" && x.After == "Inactivo");
    }

    [Fact]
    public async Task OperationSnapshotsDoNotClaimThatAnUnchangedProtectedTemplateWasModified()
    {
        await using var db = Context();
        using var before = JsonDocument.Parse("""{"Operations":[{"OperationType":"Grant","TimeoutSeconds":10,"CommandTemplate":"PRIVADO"}]}""");
        using var after = JsonDocument.Parse("""{"Operations":[{"OperationType":"Grant","TimeoutSeconds":20,"CommandTemplate":"PRIVADO"}]}""");
        var change = Assert.Single(await ModelChangeReviewProjection.ReadAsync(db, before.RootElement, after.RootElement, default));
        Assert.Contains("10", change.Before); Assert.Contains("20", change.After);
        Assert.Contains("Contenido técnico protegido", change.Before);
        Assert.DoesNotContain("modificad", change.Before + change.After);
        Assert.DoesNotContain("PRIVADO", change.Before + change.After);
    }
}
