using Microsoft.Extensions.Configuration;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class PersonExportSqlReportTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData(0)]
    [InlineData(3000)]
    public async Task CompleteCsvAndWorkbookPreserveOrdinalsWhenThePersonWindowShrinks(int noteLength)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var owner = new SysUser { Username = "export-persons", Email = "export-persons@example.test", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador de prueba", IsActive = true };
        db.AddRange(owner, role, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = owner.Id, SysRoleId = role.Id });
        db.AddRange(
            new SysRoleResourcePermission { SysRoleId = role.Id, PermissionKey = PersonPermissions.Read },
            new SysRoleResourcePermission { SysRoleId = role.Id, PermissionKey = ReportCenterPermissions.Read },
            new SysRoleResourcePermission { SysRoleId = role.Id, PermissionKey = ReportCenterPermissions.Export });
        var note = noteLength == 0 ? "" : new string('x', noteLength - 6) + ";final";
        for (var index = 0; index < 1025; index++)
            db.Add(new Person { EmployeeNumber = $"PE-{index:D4}", FirstName = $"Persona {index:D4}", LastName = "Prueba",
                Email = $"persona-{index}@example.test", Notes = note });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var basePath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "sataxis-person-export"));
        var root = Path.Combine(basePath, Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var service = new ReportService(db, artifactStore: store, personCrud: new CrudService<Person>(db, null!),
                personBoundary: new PersonPublicBoundaryService(db));
            const string filters = """{"selectedColumns":"legajo,notas","sortBy":"legajo","sortDir":"asc"}""";
            var expectedNote = noteLength == 0 ? "—" : note;
            foreach (var format in new[] { "CSV", "EXCEL" })
            {
                var queueId = Guid.NewGuid();
                var run = new ReportRun { RunNumber = "PERSON-" + Guid.NewGuid().ToString("N"), ReportCode = "LIST_PERSONS",
                    Format = format, FiltersJson = filters, ExportRequestId = Guid.NewGuid(), ExportQueueItemPublicId = queueId,
                    ExportRequestedBySysUserPublicId = owner.PublicId, ExportPurpose = ReportExportPurposes.List };
                db.Add(run); await db.SaveChangesAsync();
                await service.GenerateExportAsync(run.PublicId, queueId, _ => Task.CompletedTask);
                Assert.Equal("Completed", run.Status);
                if (format == "CSV")
                {
                    await using var stream = await store.OpenReadAsync(run.Content);
                    using var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(stream!, System.Text.Encoding.UTF8)
                        { HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
                    parser.SetDelimiters(";"); Assert.Equal(2, parser.ReadFields()!.Length);
                    var count = 0;
                    while (!parser.EndOfData)
                    {
                        Assert.Equal(new[] { $"PE-{count:D4}", expectedNote }, parser.ReadFields()); count++;
                    }
                    Assert.Equal(1025, count);
                }
                else
                {
                    var preview = await new ReportWorkbookPreviewService(store).ReadAsync(run, 0, 11, 100);
                    Assert.Equal(1026, preview.Total); Assert.Equal(26, preview.Rows.Count);
                    Assert.Equal(new[] { "PE-1024", expectedNote }, preview.Rows[^1]);
                }
            }
        }
        finally
        {
            var resolved = Path.GetFullPath(root);
            Assert.StartsWith(basePath + Path.DirectorySeparatorChar, resolved, StringComparison.OrdinalIgnoreCase);
            if (Directory.Exists(resolved)) Directory.Delete(resolved, true);
        }
    }
}
