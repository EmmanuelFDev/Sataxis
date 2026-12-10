using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class PersonFunctionPolicySqlTests
{
    private const string Prefix = "SATAxisPersonFunctionsTest_";

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task CreatedAssignmentsReadTheNameOfTheirActualStructureIncludingRenames()
    {
        await WithDatabaseAsync(async options =>
        {
            foreach (var kind in new[] { "Tribe", "Squad", "Chapter", "Guild" })
            {
                Guid personPublicId, structurePublicId, rolePublicId, assignmentPublicId;
                long structureId;
                var structureType = kind switch
                {
                    "Tribe" => typeof(AgileTribe), "Squad" => typeof(AgileSquad),
                    "Chapter" => typeof(AgileChapter), _ => typeof(AgileGuild)
                };
                await using (var db = new SataxisDbContext(options))
                {
                    var person = new Person { EmployeeNumber = $"NAME-{kind}", FirstName = "Persona", LastName = kind };
                    var role = new AgileRole { Code = $"NAME-{kind}", Name = "Rol de prueba", Status = "Activo" };
                    var parent = new AgileTribe { Code = $"NAME-{kind}-PARENT", Name = "Tribe padre", Status = "Activo" };
                    if (kind == "Squad")
                    {
                        db.Add(parent);
                        await db.SaveChangesAsync();
                    }
                    PublicEntity structure = kind switch
                    {
                        "Tribe" => new AgileTribe { Code = "NAME-TR", Name = "Tribe de prueba", Status = "Activo" },
                        "Squad" => new AgileSquad { Code = "NAME-SQ", Name = "Squad de prueba", Status = "Activo", TribeId = parent.Id },
                        "Chapter" => new AgileChapter { Code = "NAME-CH", Name = "Chapter de prueba", Status = "Activo" },
                        _ => new AgileGuild { Code = "NAME-GU", Name = "Guild de prueba", Status = "Activo" }
                    };
                    db.AddRange(person, role, structure);
                    await db.SaveChangesAsync();
                    personPublicId = person.PublicId; rolePublicId = role.PublicId;
                    structurePublicId = structure.PublicId; structureId = structure.Id;
                    db.Add(new AgileStructureRoleConfiguration
                    {
                        AgileRoleId = role.Id, StructureType = kind, Status = "Activo",
                        TribeId = kind == "Tribe" ? structure.Id : null, SquadId = kind == "Squad" ? structure.Id : null,
                        ChapterId = kind == "Chapter" ? structure.Id : null, GuildId = kind == "Guild" ? structure.Id : null
                    });
                    await db.SaveChangesAsync();
                    var service = new AgileEnterpriseService(db, new AccessChangeTaskApplicationService(db, new TestCurrentSysUser()));
                    var created = await service.CreatePersonAgileRoleAssignmentAsync(new SavePersonAgileRoleAssignmentRequest(
                        personPublicId, kind, structurePublicId, rolePublicId, "Permanente", null, null, "Prueba de nombre de estructura"));
                    assignmentPublicId = created.Id;
                    Assert.Equal($"{kind} de prueba", created.StructureName);
                }
                await using (var db = new SataxisDbContext(options))
                {
                    var structure = await db.FindAsync(structureType, structureId);
                    db.Entry(structure!).Property("Name").CurrentValue = $"{kind} renombrado";
                    await db.SaveChangesAsync();
                }
                await using (var db = new SataxisDbContext(options))
                {
                    var service = new AgileEnterpriseService(db, new AccessChangeTaskApplicationService(db, new TestCurrentSysUser()));
                    var page = await service.SearchPersonAgileRoleAssignmentsAsync(personPublicId, kind, structurePublicId, null, 1, 30);
                    var item = Assert.Single(page.Items);
                    Assert.Equal(assignmentPublicId, item.Id);
                    Assert.Equal(structurePublicId, item.StructureId);
                    Assert.Equal(kind, item.StructureType);
                    Assert.Equal($"{kind} renombrado", item.StructureName);

                    var byRole = await service.SearchPersonAgileRoleAssignmentsAsync(null, null, null, null, 1, 30, agileRoleId: rolePublicId);
                    Assert.Contains(byRole.Items, x => x.Id == assignmentPublicId);

                    foreach (var fullName in new[] { $"Persona {kind}", $"{kind} Persona" })
                    {
                        var combined = await service.SearchPersonAgileRoleAssignmentsAsync(
                            null, null, null, fullName, 1, 1, sortBy: "person", sortDir: "desc", agileRoleId: rolePublicId);
                        Assert.Equal(assignmentPublicId, Assert.Single(combined.Items).Id);
                        var wrongName = await service.SearchPersonAgileRoleAssignmentsAsync(
                            null, null, null, "Persona inexistente", 1, 1, agileRoleId: rolePublicId);
                        Assert.Empty(wrongName.Items);
                    }

                    var byWrongRole = await service.SearchPersonAgileRoleAssignmentsAsync(null, null, null, null, 1, 30, agileRoleId: Guid.NewGuid());
                    Assert.Empty(byWrongRole.Items);
                }
            }
        });
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task StrictModeAllowsOneAuthorityAndOneRoleInEachAgileStructureInBothOrders()
    {
        await WithDatabaseAsync(async options =>
        {
            foreach (var kind in new[] { "Tribe", "Squad", "Chapter", "Guild" })
            foreach (var roleFirst in new[] { false, true })
            {
                long personId, structureId, roleId, secondRoleId;
                string ownerField;
                await using (var db = new SataxisDbContext(options))
                {
                    var code = $"PAIR-{kind}-{roleFirst}";
                    var person = new Person { EmployeeNumber = code };
                    var role = new AgileRole { Code = code, Name = "Rol inicial" };
                    var secondRole = new AgileRole { Code = code + "-2", Name = "Segundo rol" };
                    db.AddRange(person, role, secondRole);
                    await db.SaveChangesAsync();
                    personId = person.Id; roleId = role.Id; secondRoleId = secondRole.Id;
                    var parent = new AgileTribe { Code = code + "-PARENT", Name = "Tribe superior" };
                    if (kind == "Squad")
                    {
                        db.Add(parent);
                        await db.SaveChangesAsync();
                    }
                    BaseEntity structure = kind switch
                    {
                        "Tribe" => new AgileTribe { Code = code, Name = code },
                        "Squad" => new AgileSquad { Code = code, Name = code, TribeId = parent.Id },
                        "Chapter" => new AgileChapter { Code = code, Name = code },
                        _ => new AgileGuild { Code = code, Name = code }
                    };
                    ownerField = kind switch
                    {
                        "Tribe" => nameof(AgileTribe.TribeOwnerPersonId),
                        "Squad" => nameof(AgileSquad.ProductOwnerPersonId),
                        "Chapter" => nameof(AgileChapter.ChapterLeadPersonId),
                        _ => nameof(AgileGuild.CommunityLeadPersonId)
                    };
                    db.Add(structure);
                    await db.SaveChangesAsync();
                    structureId = structure.Id;
                    Assert.True(personId > 0 && roleId > 0 && structureId > 0);
                    var assignment = AssignmentInStructure(personId, kind, structureId, roleId);
                    if (roleFirst) db.Add(assignment);
                    else db.Entry(structure).Property(ownerField).CurrentValue = personId;
                    await db.SaveChangesAsync();
                    if (roleFirst) db.Entry(structure).Property(ownerField).CurrentValue = personId;
                    else db.Add(assignment);
                    await db.SaveChangesAsync();
                }
                await using (var verification = new SataxisDbContext(options))
                {
                    Assert.Single(await verification.PersonAgileRoleAssignments.Where(x => x.PersonId == personId).ToListAsync());
                    Assert.Equal(0, (await new PersonFunctionPolicyService(verification).PreviewExclusiveAsync()).TotalConflicts);
                    var structureType = kind switch
                    {
                        "Tribe" => typeof(AgileTribe), "Squad" => typeof(AgileSquad),
                        "Chapter" => typeof(AgileChapter), _ => typeof(AgileGuild)
                    };
                    var saved = await verification.FindAsync(structureType, structureId);
                    Assert.NotNull(saved);
                    Assert.Equal(personId, verification.Entry(saved!).Property(ownerField).CurrentValue);
                    verification.Add(AssignmentInStructure(personId, kind, structureId, secondRoleId));
                    await Assert.ThrowsAsync<PersonFunctionConflictException>(() => verification.SaveChangesAsync());
                }
                await using (var verification = new SataxisDbContext(options))
                    Assert.Single(await verification.PersonAgileRoleAssignments.Where(x => x.PersonId == personId).ToListAsync());
            }
            await using (var db = new SataxisDbContext(options))
            {
                var parameter = new SystemParameter { Key = PersonFunctionPolicyParameters.AllowMultiple, Value = "true" };
                db.Add(parameter);
                await db.SaveChangesAsync();
                parameter.Value = "false";
                await db.SaveChangesAsync();
            }
            await using var final = new SataxisDbContext(options);
            Assert.Equal(8, await final.PersonAgileRoleAssignments.CountAsync());
            Assert.Equal("false", await final.SystemParameters.Where(x => x.Key == PersonFunctionPolicyParameters.AllowMultiple).Select(x => x.Value).SingleAsync());
        });
    }

    private static PersonAgileRoleAssignment AssignmentInStructure(long personId, string kind, long structureId, long roleId) => new()
    {
        PersonId = personId, StructureType = kind, AgileRoleId = roleId, Status = "Pendiente de ejecución",
        TribeId = kind == "Tribe" ? structureId : null,
        SquadId = kind == "Squad" ? structureId : null,
        ChapterId = kind == "Chapter" ? structureId : null,
        GuildId = kind == "Guild" ? structureId : null
    };

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task InitialSchemaEnforcesBothModesIntervalsAndAtomicPolicyChanges()
    {
        await WithDatabaseAsync(async options =>
        {
            long personId, tribeId, squadId, roleId;
            await using (var db = new SataxisDbContext(options))
            {
                var indexes = await db.Database.SqlQueryRaw<int>("""
                    SELECT COUNT(*) AS [Value] FROM sys.indexes
                    WHERE object_id=OBJECT_ID(N'sataxis.PersonAgileRoleAssignment')
                      AND name IN (N'IX_PersonAgileRoleAssignment_PersonTribeRole',N'IX_PersonAgileRoleAssignment_PersonSquadRole',
                                   N'IX_PersonAgileRoleAssignment_PersonChapterRole',N'IX_PersonAgileRoleAssignment_PersonGuildRole')
                      AND is_unique=0
                    """).SingleAsync();
                Assert.Equal(4, indexes);
                var person = new Person { EmployeeNumber = "FUNC-001", FirstName = "Persona", LastName = "Prueba", Email = "funciones@example.invalid" };
                var tribe = new AgileTribe { Code = "TR-FUNC", Name = "Tribu de prueba" };
                var role = new AgileRole { Code = "ROL-FUNC", Name = "Rol de prueba" };
                db.AddRange(person, tribe, role);
                await db.SaveChangesAsync();
                personId = person.Id; tribeId = tribe.Id; roleId = role.Id;
                Assert.True(personId > 0 && tribeId > 0 && roleId > 0);
                var squad = new AgileSquad { Code = "SQ-FUNC", Name = "Squad de prueba", TribeId = tribeId, ProductOwnerPersonId = personId };
                db.Add(squad);
                await db.SaveChangesAsync();
                squadId = squad.Id;
                Assert.True(squadId > 0);
            }
            await using (var db = new SataxisDbContext(options))
            {
                var tribe = await db.AgileTribes.SingleAsync();
                tribe.TribeOwnerPersonId = personId;
                await Assert.ThrowsAsync<PersonFunctionConflictException>(() => db.SaveChangesAsync());
            }
            await using (var db = new SataxisDbContext(options))
            {
                var squad = await db.AgileSquads.SingleAsync();
                squad.TechnicalLeadPersonId = personId;
                Assert.Throws<PersonFunctionConflictException>(() => db.SaveChanges());
            }
            await using (var db = new SataxisDbContext(options))
            {
                Assert.Null((await db.AgileTribes.SingleAsync()).TribeOwnerPersonId);
                Assert.Null((await db.AgileSquads.SingleAsync()).TechnicalLeadPersonId);
                db.SystemParameters.Add(new SystemParameter { Key = PersonFunctionPolicyParameters.AllowMultiple, Value = "true", ValueType = "Boolean", Group = "Governance" });
                await db.SaveChangesAsync();
                var squad = await db.AgileSquads.SingleAsync();
                squad.TechnicalLeadPersonId = personId;
                (await db.AgileTribes.SingleAsync()).TribeOwnerPersonId = personId;
                db.PersonAgileRoleAssignments.Add(Assignment(personId, squadId, roleId, new DateTime(2030, 1, 1), new DateTime(2030, 1, 10)));
                await db.SaveChangesAsync();
                db.PersonAgileRoleAssignments.Add(Assignment(personId, squadId, roleId, new DateTime(2030, 1, 11), null));
                await db.SaveChangesAsync();
            }
            await using (var db = new SataxisDbContext(options))
            {
                db.PersonAgileRoleAssignments.Add(Assignment(personId, squadId, roleId, new DateTime(2030, 1, 10), new DateTime(2030, 1, 11, 0, 0, 1)));
                var error = await Assert.ThrowsAsync<PersonFunctionConflictException>(() => db.SaveChangesAsync());
                Assert.Contains("vigencias superpuestas", error.Message);
                Assert.Contains("2030-01-10", error.Message);
                Assert.Contains("Squad de prueba", error.Message);
            }
            await using (var db = new SataxisDbContext(options))
            {
                (await db.SystemParameters.SingleAsync(x => x.Key == PersonFunctionPolicyParameters.AllowMultiple)).Value = "false";
                (await db.Persons.SingleAsync()).FirstName = "No debe guardarse";
                await Assert.ThrowsAsync<PersonFunctionConflictException>(() => db.SaveChangesAsync());
            }
            await using (var db = new SataxisDbContext(options))
            {
                Assert.Equal("true", await db.SystemParameters.Where(x => x.Key == PersonFunctionPolicyParameters.AllowMultiple).Select(x => x.Value).SingleAsync());
                Assert.Equal("Persona", (await db.Persons.SingleAsync()).FirstName);
                Assert.Equal(2, await db.PersonAgileRoleAssignments.CountAsync());
                (await db.AgileTribes.SingleAsync()).TribeOwnerPersonId = null;
                (await db.AgileSquads.SingleAsync()).TechnicalLeadPersonId = null;
                foreach (var assignment in await db.PersonAgileRoleAssignments.ToListAsync()) assignment.Status = "Cancelado";
                (await db.SystemParameters.SingleAsync(x => x.Key == PersonFunctionPolicyParameters.AllowMultiple)).Value = "false";
                await db.SaveChangesAsync();
            }
            await using (var db = new SataxisDbContext(options))
                Assert.Equal("false", await db.SystemParameters.Where(x => x.Key == PersonFunctionPolicyParameters.AllowMultiple).Select(x => x.Value).SingleAsync());
        });
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task ConcurrentParentAndChildOwnersCannotBothCommit()
    {
        await WithDatabaseAsync(async options =>
        {
            long personId;
            await using (var db = new SataxisDbContext(options))
            {
                var person = new Person { EmployeeNumber = "FUNC-RACE", FirstName = "Persona", LastName = "Concurrente", Email = "race@example.invalid" };
                var tribe = new AgileTribe { Code = "TR-RACE", Name = "Tribu concurrente" };
                db.AddRange(person, tribe);
                await db.SaveChangesAsync();
                personId = person.Id;
                db.Add(new AgileSquad { Code = "SQ-RACE", Name = "Squad concurrente", TribeId = tribe.Id });
                await db.SaveChangesAsync();
            }
            await using var first = new SataxisDbContext(options);
            await using var second = new SataxisDbContext(options);
            (await first.AgileTribes.SingleAsync()).TribeOwnerPersonId = personId;
            (await second.AgileSquads.SingleAsync()).ProductOwnerPersonId = personId;
            var results = await Task.WhenAll(TrySaveAsync(first), TrySaveAsync(second));
            Assert.Single(results.Where(x => x));
            await using var verification = new SataxisDbContext(options);
            var owners = await verification.AgileTribes.CountAsync(x => x.TribeOwnerPersonId == personId)
                + await verification.AgileSquads.CountAsync(x => x.ProductOwnerPersonId == personId);
            Assert.Equal(1, owners);
        });
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task HierarchyMovesAndPendingAuthoritiesAreValidatedBeforeCommit()
    {
        await WithDatabaseAsync(async options =>
        {
            long personId, firstId, secondId, tribeId, squadId, roleId, queueId;
            await using (var db = new SataxisDbContext(options))
            {
                var person = new Person { EmployeeNumber = "FUNC-HIERARCHY" };
                var tribe = new AgileTribe { Code = "TR-PENDING", Name = "Tribu pendiente" };
                var role = new AgileRole { Code = "R-PENDING", Name = "Rol pendiente" };
                var queue = new ExecutionQueueItem { Status = "Pending" };
                var unitType = new OrganizationUnitType { Code = "OU-TYPE", Name = "Tipo de unidad" };
                db.AddRange(person, tribe, role, queue, unitType);
                await db.SaveChangesAsync();
                personId = person.Id; tribeId = tribe.Id; roleId = role.Id; queueId = queue.Id;
                var first = new OrganizationUnit { Code = "OU-1", Name = "Primera", OrganizationUnitTypeId = unitType.Id, ResponsiblePersonId = personId };
                var second = new OrganizationUnit { Code = "OU-2", Name = "Segunda", OrganizationUnitTypeId = unitType.Id, ResponsiblePersonId = personId };
                db.AddRange(first, second);
                await db.SaveChangesAsync();
                firstId = first.Id; secondId = second.Id;
                var squad = new AgileSquad { Code = "SQ-PENDING", Name = "Squad pendiente", TribeId = tribeId };
                db.Add(squad);
                await db.SaveChangesAsync();
                squadId = squad.Id;
                db.Add(new AccessChangeEntitySnapshot
                {
                    EntityType = "AgileTribe", EntityId = tribeId, ExecutionQueueItemId = queueId,
                    BeforeJson = "{}", AfterJson = JsonSerializer.Serialize(new { Name = "Tribu propuesta", OwnerPersonId = personId, Status = "Activo" })
                });
                await db.SaveChangesAsync();
            }
            foreach (var (childId, parentId) in new[] { (firstId, secondId), (secondId, firstId) })
            {
                await using var db = new SataxisDbContext(options);
                (await db.OrganizationUnits.SingleAsync(x => x.Id == childId)).ParentOrganizationUnitId = parentId;
                await Assert.ThrowsAsync<PersonFunctionConflictException>(() => db.SaveChangesAsync());
            }
            await using (var db = new SataxisDbContext(options))
            {
                db.PersonAgileRoleAssignments.Add(new PersonAgileRoleAssignment
                {
                    PersonId = personId, SquadId = squadId, AgileRoleId = roleId, StructureType = "Squad", Status = "Pendiente de ejecución"
                });
                await Assert.ThrowsAsync<PersonFunctionConflictException>(() => db.SaveChangesAsync());
            }
            await using (var db = new SataxisDbContext(options))
            {
                Assert.All(await db.OrganizationUnits.ToListAsync(), unit => Assert.Null(unit.ParentOrganizationUnitId));
                Assert.Empty(await db.PersonAgileRoleAssignments.ToListAsync());
                (await db.ExecutionQueueItems.SingleAsync(x => x.Id == queueId)).Status = "Cancelled";
                await db.SaveChangesAsync();
                db.PersonAgileRoleAssignments.Add(new PersonAgileRoleAssignment
                {
                    PersonId = personId, SquadId = squadId, AgileRoleId = roleId, StructureType = "Squad", Status = "Pendiente de ejecución"
                });
                await db.SaveChangesAsync();
            }
            await using var verification = new SataxisDbContext(options);
            Assert.Single(await verification.PersonAgileRoleAssignments.ToListAsync());
        });
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task ConcurrentPolicyDisableAndNewFunctionCannotCommitAnInvalidState()
    {
        await WithDatabaseAsync(async options =>
        {
            long personId;
            await using (var db = new SataxisDbContext(options))
            {
                var person = new Person { EmployeeNumber = "FUNC-POLICY-RACE" };
                db.Add(person);
                db.SystemParameters.Add(new SystemParameter { Key = PersonFunctionPolicyParameters.AllowMultiple, Value = "true" });
                await db.SaveChangesAsync();
                personId = person.Id;
                var tribe = new AgileTribe { Code = "TR-POLICY-RACE", Name = "Tribu", TribeOwnerPersonId = personId };
                db.Add(tribe);
                await db.SaveChangesAsync();
                db.Add(new AgileSquad { Code = "SQ-POLICY-RACE", Name = "Squad", TribeId = tribe.Id });
                await db.SaveChangesAsync();
            }
            await using var setting = new SataxisDbContext(options);
            await using var assignment = new SataxisDbContext(options);
            (await setting.SystemParameters.SingleAsync(x => x.Key == PersonFunctionPolicyParameters.AllowMultiple)).Value = "false";
            (await assignment.AgileSquads.SingleAsync()).ProductOwnerPersonId = personId;
            var results = await Task.WhenAll(TrySaveAsync(setting), TrySaveAsync(assignment));
            Assert.Single(results, saved => saved);
            await using var verification = new SataxisDbContext(options);
            var multiple = (await verification.SystemParameters.SingleAsync(x => x.Key == PersonFunctionPolicyParameters.AllowMultiple)).Value == "true";
            var secondOwner = (await verification.AgileSquads.SingleAsync()).ProductOwnerPersonId;
            Assert.True(multiple || secondOwner is null);
        });
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task RawAssignmentWriterSupportsDistinctRolesAndPeriodsWithoutDuplicatingIdempotentLoads()
    {
        await WithDatabaseAsync(async options =>
        {
            await using (var db = new SataxisDbContext(options))
            {
                var person = new Person { EmployeeNumber = "FUNC-RAW" };
                var chapter = new AgileChapter { Code = "CH-RAW", Name = "Chapter", Status = "Activo" };
                var first = new AgileRole { Code = "RAW-1", Name = "Primero", Status = "Activo" };
                var second = new AgileRole { Code = "RAW-2", Name = "Segundo", Status = "Activo" };
                db.AddRange(person, chapter, first, second);
                db.SystemParameters.Add(new SystemParameter { Key = PersonFunctionPolicyParameters.AllowMultiple, Value = "true" });
                await db.SaveChangesAsync();
                db.AddRange(new AgileStructureRoleConfiguration { ChapterId = chapter.Id, AgileRoleId = first.Id, StructureType = "Chapter", Status = "Activo" },
                    new AgileStructureRoleConfiguration { ChapterId = chapter.Id, AgileRoleId = second.Id, StructureType = "Chapter", Status = "Activo" });
                await db.SaveChangesAsync();
            }
            async Task WriteAsync(string role, string from, string to)
            {
                await using var db = new SataxisDbContext(options);
                await new AgileGovernanceStore(db).ExecuteAsync(AgileCommand.UpsertAssignment, new Dictionary<string, object?>
                {
                    ["@employeeNumber"] = "FUNC-RAW", ["@personDisplayName"] = "Persona de prueba",
                    ["@structureType"] = "Chapter", ["@structureCode"] = "CH-RAW", ["@agileRoleCode"] = role,
                    ["@startDate"] = from, ["@endDate"] = to, ["@status"] = "Activo"
                });
            }
            await WriteAsync("RAW-1", "2030-01-01T09:17:43-03:00", "2030-01-10T18:31:17-03:00");
            await WriteAsync("RAW-1", "2030-01-01T09:17:43-03:00", "2030-01-10T18:31:17-03:00");
            await WriteAsync("RAW-2", "2030-01-01T09:17:43-03:00", "2030-01-10T18:31:17-03:00");
            await WriteAsync("RAW-1", "2030-01-10T18:31:17-03:00", "");
            await Assert.ThrowsAsync<PersonFunctionConflictException>(() => WriteAsync("RAW-1", "2030-01-10T18:31:16-03:00", "2030-01-10T18:31:18-03:00"));
            await using var verification = new SataxisDbContext(options);
            Assert.Equal(3, await verification.PersonAgileRoleAssignments.CountAsync());
            Assert.Equal(2, await verification.PersonAgileRoleAssignments.Select(x => x.AgileRoleId).Distinct().CountAsync());
            Assert.Equal(DateTimeOffset.Parse("2030-01-10T18:31:17-03:00"),
                await verification.PersonAgileRoleAssignments.Where(x => x.EndDate == null).Select(x => x.StartDate).SingleAsync());
            var writer = new AgileGovernanceStore(verification);
            await writer.ExecuteAsync(AgileCommand.UpsertRole, new Dictionary<string, object?>
            {
                ["@code"] = "RAW-1", ["@name"] = "Primero", ["@description"] = "Prueba de instante",
                ["@status"] = "Activo", ["@validFrom"] = "2029-01-01T09:17:43-03:00", ["@validTo"] = "2031-01-01T18:31:17-03:00"
            });
            foreach (var from in new[] { "2029-01-01T09:17:43-03:00", "2029-01-01T10:17:44-03:00" })
            {
                await writer.ExecuteAsync(AgileCommand.UpsertTribe, new Dictionary<string, object?>
                {
                    ["@code"] = "RAW-TR", ["@name"] = "Tribu", ["@description"] = "Prueba",
                    ["@owner"] = "", ["@sponsor"] = "", ["@ownerPersonId"] = null, ["@status"] = "Activo",
                    ["@startDate"] = from, ["@endDate"] = "2031-01-01T18:31:17-03:00"
                });
            }
            verification.ChangeTracker.Clear();
            Assert.Equal(DateTimeOffset.Parse("2029-01-01T09:17:43-03:00"),
                await verification.AgileRoles.Where(x => x.Code == "RAW-1").Select(x => x.ValidFrom).SingleAsync());
            Assert.Equal(DateTimeOffset.Parse("2029-01-01T10:17:44-03:00"),
                await verification.AgileTribes.Select(x => x.StartDate).SingleAsync());
        });
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task ApiReturnsTheCreatedAssignmentBeyondTheFirstHundredRows()
    {
        await WithDatabaseAsync(async options =>
        {
            Guid personPublicId, chapterPublicId, lastRolePublicId;
            await using (var db = new SataxisDbContext(options))
            {
                var person = new Person { EmployeeNumber = "FUNC-PAGE", FirstName = "Persona", LastName = "Paginada" };
                var chapter = new AgileChapter { Code = "CH-PAGE", Name = "Chapter paginado", Status = "Activo" };
                var roles = Enumerable.Range(1, 102).Select(index => new AgileRole
                {
                    Code = $"PAGE-{index:000}", Name = $"Rol {index:000}", Status = "Activo"
                }).ToArray();
                db.AddRange(person, chapter);
                db.AgileRoles.AddRange(roles);
                db.SystemParameters.Add(new SystemParameter { Key = PersonFunctionPolicyParameters.AllowMultiple, Value = "true" });
                await db.SaveChangesAsync();
                personPublicId = person.PublicId; chapterPublicId = chapter.PublicId; lastRolePublicId = roles[^1].PublicId;
                db.AgileStructureRoleConfigurations.AddRange(roles.Select(role => new AgileStructureRoleConfiguration
                {
                    ChapterId = chapter.Id, AgileRoleId = role.Id, StructureType = "Chapter", Status = "Activo"
                }));
                await db.SaveChangesAsync();
                db.PersonAgileRoleAssignments.AddRange(roles.Take(101).Select(role => new PersonAgileRoleAssignment
                {
                    PersonId = person.Id, ChapterId = chapter.Id, AgileRoleId = role.Id, StructureType = "Chapter", Status = "Activo"
                }));
                await db.SaveChangesAsync();
            }
            await using (var db = new SataxisDbContext(options))
            {
                var service = new AgileEnterpriseService(db, new AccessChangeTaskApplicationService(db, new TestCurrentSysUser()));
                var created = await service.CreatePersonAgileRoleAssignmentAsync(new SavePersonAgileRoleAssignmentRequest(
                    personPublicId, "Chapter", chapterPublicId, lastRolePublicId, "Permanente", null, null, "Prueba de paginación"));
                Assert.Equal(lastRolePublicId, created.AgileRoleId);
                Assert.NotNull(created.ExecutionQueueItemId);
                var lastPage = await service.SearchPersonAgileRoleAssignmentsAsync(personPublicId, "Chapter", chapterPublicId, null, 2, 100);
                Assert.Equal(102, lastPage.Total);
                Assert.Equal(2, lastPage.Items.Count);
                Assert.Contains(lastPage.Items, item => item.Id == created.Id);
                var structures = await service.SearchStructuresAsync("Chapter", null, 1, 30);
                Assert.Equal(1, Assert.Single(structures.Items).MemberCount);
            }
            await using var verification = new SataxisDbContext(options);
            Assert.Equal(102, await verification.PersonAgileRoleAssignments.CountAsync());
        });
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task SqlExpectedAccessKeepsEverySourceUntilItsLastAssignmentIsClosed()
    {
        await WithDatabaseAsync(async options =>
        {
            long personId, technicalRoleId, permissionId;
            long[] assignmentIds;
            await using (var db = new SataxisDbContext(options))
            {
                // Catálogo ficticio. Este caso consulta SQL, no ejecuta ningún Conector ni lee AD.
                var person = new Person { EmployeeNumber = "FUNC-SOURCES", FirstName = "Persona", LastName = "Fuentes" };
                var chapter = new AgileChapter { Code = "CH-SOURCES", Name = "Chapter", Status = "Activo" };
                var first = new AgileRole { Code = "SOURCE-1", Name = "Primero", Status = "Activo" };
                var second = new AgileRole { Code = "SOURCE-2", Name = "Segundo", Status = "Activo" };
                var platform = new TechnicalPlatform { Code = "PLATFORM-SOURCES", Name = "Plataforma ficticia" };
                var application = new BusinessApplication { Code = "APP-SOURCES", Name = "Aplicación ficticia" };
                db.AddRange(person, chapter, first, second, platform, application);
                db.SystemParameters.Add(new SystemParameter { Key = PersonFunctionPolicyParameters.AllowMultiple, Value = "true" });
                await db.SaveChangesAsync();
                personId = person.Id;
                var connection = new TechnicalConnection { Code = "CONNECTION-SOURCES", Name = "Conexión ficticia", TechnicalPlatformId = platform.Id };
                var resource = new TechnicalAccessResource { Code = "RESOURCE-SOURCES", TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id };
                db.TechnicalConnections.Add(connection);
                await db.SaveChangesAsync();
                resource.TechnicalConnectionId = connection.Id;
                db.TechnicalAccessResources.Add(resource);
                await db.SaveChangesAsync();
                var connector = new Connector { Code = "CONNECTOR-SOURCES", Name = "Conector ficticio", TechnicalConnectionId = connection.Id };
                db.Add(connector);
                await db.SaveChangesAsync();
                var role = new TechnicalRole { Code = "TECH-SHARED", Name = "Rol compartido" };
                var permission = new TechnicalPermission { Code = "PERM-SHARED", Name = "Permiso compartido", ConnectorId = connector.Id, BusinessApplicationId = application.Id, TechnicalAccessResourceId = resource.Id };
                var configurations = new[] { first, second }.Select(agileRole => new AgileStructureRoleConfiguration
                {
                    AgileRoleId = agileRole.Id, ChapterId = chapter.Id, StructureType = "Chapter", Status = "Activo"
                }).ToArray();
                db.AddRange(role, permission, new BusinessApplicationConnector { ConnectorId = connector.Id, BusinessApplicationId = application.Id });
                db.AgileStructureRoleConfigurations.AddRange(configurations);
                await db.SaveChangesAsync();
                technicalRoleId = role.Id; permissionId = permission.Id;
                var assignments = new[] { first, second }.Select(agileRole => new PersonAgileRoleAssignment
                {
                    PersonId = personId, ChapterId = chapter.Id, AgileRoleId = agileRole.Id, StructureType = "Chapter", Status = "Activo"
                }).ToArray();
                db.PersonAgileRoleAssignments.AddRange(assignments);
                db.AgileStructureRoleTechnicalRoles.AddRange(configurations.Select(configuration => new AgileStructureRoleTechnicalRole
                {
                    AgileStructureRoleConfigurationId = configuration.Id, TechnicalRoleId = technicalRoleId
                }));
                db.AgileStructureRoleTechnicalPermissions.AddRange(configurations.Select(configuration => new AgileStructureRoleTechnicalPermission
                {
                    AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permissionId
                }));
                await db.SaveChangesAsync();
                assignmentIds = assignments.Select(assignment => assignment.Id).ToArray();
            }
            for (var closed = 0; closed <= 2; closed++)
            {
                if (closed > 0)
                {
                    await using var update = new SataxisDbContext(options);
                    var assignment = await update.PersonAgileRoleAssignments.SingleAsync(x => x.Id == assignmentIds[closed - 1]);
                    assignment.Status = "Removido";
                    assignment.RemovalRequestedAt = DateTimeOffset.UtcNow;
                    assignment.RemovalCompletedAt = assignment.RemovalRequestedAt;
                    assignment.RemovalReason = "Cierre de fuente en prueba aislada";
                    await update.SaveChangesAsync();
                    await update.SaveChangesAsync(); // Repetir el cierre no duplica ni elimina otras fuentes.
                }
                await using var verification = new SataxisDbContext(options);
                var access = await new EffectiveAccessCalculationService(verification).CalculateAsync(personId, DateTimeOffset.UtcNow);
                Assert.NotNull(access);
                if (closed == 2)
                {
                    Assert.DoesNotContain(access.Roles, role => role.AccessId == technicalRoleId && role.Expected);
                    Assert.DoesNotContain(access.Permissions, permission => permission.AccessId == permissionId && permission.Expected);
                }
                else
                {
                    var role = Assert.Single(access.Roles, value => value.AccessId == technicalRoleId && value.Expected);
                    var permission = Assert.Single(access.Permissions, value => value.AccessId == permissionId && value.Expected);
                    Assert.Equal(2 - closed, role.ExpectedOrigins.Count);
                    Assert.Equal(2 - closed, permission.ExpectedOrigins.Count);
                    Assert.Equal(assignmentIds.Skip(closed).Order(), role.ExpectedOrigins.Select(origin => origin.PersonAgileRoleAssignmentId!.Value).Order());
                    Assert.Equal(assignmentIds.Skip(closed).Order(), permission.ExpectedOrigins.Select(origin => origin.PersonAgileRoleAssignmentId!.Value).Order());
                }
            }
        });
    }

    private sealed class TestCurrentSysUser : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "prueba-funciones";
        public IReadOnlyList<string> Roles => [];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "person-functions-test";
        public string RequestPath => "/tests/personfunctions";
        public string HttpMethod => "POST";
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task ConcurrentSquadMoveAndTribeOwnerCannotBothCommit()
    {
        await WithDatabaseAsync(async options =>
        {
            long personId, targetId;
            await using (var db = new SataxisDbContext(options))
            {
                var person = new Person { EmployeeNumber = "FUNC-MOVE-RACE" };
                var source = new AgileTribe { Code = "TR-SOURCE", Name = "Origen" };
                var target = new AgileTribe { Code = "TR-TARGET", Name = "Destino" };
                db.AddRange(person, source, target);
                await db.SaveChangesAsync();
                personId = person.Id; targetId = target.Id;
                db.Add(new AgileSquad { Code = "SQ-MOVE", Name = "Squad", TribeId = source.Id, ProductOwnerPersonId = personId });
                await db.SaveChangesAsync();
            }
            await using var owner = new SataxisDbContext(options);
            await using var move = new SataxisDbContext(options);
            (await owner.AgileTribes.SingleAsync(x => x.Id == targetId)).TribeOwnerPersonId = personId;
            (await move.AgileSquads.SingleAsync()).TribeId = targetId;
            var results = await Task.WhenAll(TrySaveAsync(owner), TrySaveAsync(move));
            Assert.Single(results, saved => saved);
            await using var verification = new SataxisDbContext(options);
            var squad = await verification.AgileSquads.SingleAsync();
            var tribe = await verification.AgileTribes.SingleAsync(x => x.Id == targetId);
            Assert.True(squad.TribeId != targetId || tribe.TribeOwnerPersonId is null);
        });
    }

    private static async Task<bool> TrySaveAsync(SataxisDbContext db)
    {
        try { await db.SaveChangesAsync(); return true; }
        catch (PersonFunctionConflictException) { return false; }
    }

    private static PersonAgileRoleAssignment Assignment(long personId, long squadId, long roleId, DateTime? start, DateTime? end) => new()
    {
        PersonId = personId, SquadId = squadId, AgileRoleId = roleId, StructureType = "Squad",
        AssignmentMode = "Temporal", StartDate = start, EndDate = end, Status = "Pendiente de ejecución"
    };

    private static async Task WithDatabaseAsync(Func<DbContextOptions<SataxisDbContext>, Task> test)
    {
        var name = Prefix + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder { DataSource = "localhost", InitialCatalog = name, IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10 }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connection, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
        var created = false;
        try
        {
            await MasterAsync(name, $"CREATE DATABASE [{name}]");
            created = true;
            await using (var db = new SataxisDbContext(options))
            {
                await db.Database.MigrateAsync();
                // Los servicios de asignaciones usan el calendario del sistema, no la zona del equipo de pruebas.
                db.SystemParameters.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
                await db.SaveChangesAsync();
            }
            await test(options);
        }
        finally
        {
            if (created)
            {
                using var pool = new SqlConnection(connection);
                SqlConnection.ClearPool(pool);
                await MasterAsync(name, $"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]");
            }
        }
    }

    private static async Task MasterAsync(string name, string sql)
    {
        if (!name.StartsWith(Prefix, StringComparison.Ordinal) || !Guid.TryParseExact(name[Prefix.Length..], "N", out _))
            throw new InvalidOperationException("El nombre de la base temporal de prueba no es seguro.");
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder { DataSource = "localhost", InitialCatalog = "master", IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10 }.ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 120 };
        await command.ExecuteNonQueryAsync();
    }
}
