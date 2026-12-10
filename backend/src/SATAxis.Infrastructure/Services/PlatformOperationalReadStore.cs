using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.ReadModels;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

public sealed class PlatformOperationalReadStore : IPlatformOperationalReadStore
{
    private static readonly IReadOnlyDictionary<string, string> AllowedOptionalTables =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["AgileTribes"] = "AgileTribe",
            ["AgileSquads"] = "AgileSquad",
            ["AgileChapters"] = "AgileChapter",
            ["AgileGuilds"] = "AgileGuild",
            ["AgileRoles"] = "AgileRole",
            ["PersonAgileRoleAssignments"] = "PersonAgileRoleAssignment"
        };

    private readonly SataxisDbContext _db;

    public PlatformOperationalReadStore(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> GetPersonAgileRoleAssignmentsAsync(
        long personId,
        string employeeNumber,
        CancellationToken cancellationToken = default
    )
    {
        if (!await TableExistsAsync("PersonAgileRoleAssignment", cancellationToken))
        {
            return Array.Empty<IReadOnlyDictionary<string, object?>>();
        }

        var sql = $@"
SELECT TOP (80)
    a.PersonId, a.EmployeeNumber, a.PersonDisplayName, formal.OrganizationUnitName,
    formal.PositionName, COALESCE(a.TribeName,membershipTribe.Name,N'') AS TribeName, a.SquadName, a.ChapterName, a.GuildName,
    AgileRoleName, StartDate, EndDate,
    Status, DerivedTechnicalPermissionCount, ExpectedTechnicalPermissionCount, UnexpectedTechnicalPermissionCount,
    SoDConflictCount
FROM sataxis.PersonAgileRoleAssignment a
JOIN sataxis.Person person ON person.Id=a.PersonId AND person.IsDeleted=0
LEFT JOIN sataxis.AgileSquad membershipSquad ON membershipSquad.Id=a.SquadId AND membershipSquad.IsDeleted=0
LEFT JOIN sataxis.AgileTribe membershipTribe ON membershipTribe.Id=membershipSquad.TribeId AND membershipTribe.IsDeleted=0
OUTER APPLY (
    SELECT TOP (1) ou.Name AS OrganizationUnitName, p.Name AS PositionName
    FROM sataxis.PersonOrganizationalAssignment poa
    JOIN sataxis.OrganizationUnitPosition oup ON oup.Id=poa.OrganizationUnitPositionId AND oup.IsDeleted=0
    JOIN sataxis.OrganizationUnit ou ON ou.Id=oup.OrganizationUnitId AND ou.IsDeleted=0
    JOIN sataxis.Position p ON p.Id=oup.PositionId AND p.IsDeleted=0
    WHERE poa.PersonId=a.PersonId AND {PersonOrganizationalAssignmentQueries.CurrentOperationalSqlPredicate}
    ORDER BY CASE WHEN poa.IsPrimary=1 THEN 0 ELSE 1 END, poa.ValidFrom DESC, poa.Id DESC
) formal
WHERE a.IsDeleted = 0 AND (a.PersonId = @personId OR a.EmployeeNumber = @employeeNumber)
ORDER BY TribeName, SquadName, AgileRoleName;";

        return await QueryAsync(sql, command =>
        {
            AddParameter(command, "@personId", personId);
            AddParameter(command, "@employeeNumber", employeeNumber ?? string.Empty);
        }, cancellationToken);
    }

    public async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> GetPersonAgileRoleAssignmentsAsync(
        IReadOnlyCollection<long> personIds,
        IReadOnlyCollection<string> employeeNumbers,
        CancellationToken cancellationToken = default
    )
    {
        if ((personIds.Count == 0 && employeeNumbers.Count == 0)
            || !await TableExistsAsync("PersonAgileRoleAssignment", cancellationToken))
        {
            return Array.Empty<IReadOnlyDictionary<string, object?>>();
        }

        var clauses = new List<string>();
        var parameters = new List<(string Name, object Value)>();
        var index = 0;
        foreach (var personId in personIds.Distinct())
        {
            var name = "@person" + index++;
            clauses.Add("PersonId = " + name);
            parameters.Add((name, personId));
        }

        index = 0;
        foreach (var employeeNumber in employeeNumbers.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var name = "@employee" + index++;
            clauses.Add("EmployeeNumber = " + name);
            parameters.Add((name, employeeNumber));
        }

        if (clauses.Count == 0)
        {
            return Array.Empty<IReadOnlyDictionary<string, object?>>();
        }

        var sql = $@"
SELECT TOP (2000)
    a.PersonId, a.EmployeeNumber, a.PersonDisplayName, formal.OrganizationUnitName,
    formal.PositionName, COALESCE(a.TribeName,membershipTribe.Name,N'') AS TribeName, a.SquadName, a.ChapterName, a.GuildName,
    AgileRoleName, StartDate, EndDate,
    Status, DerivedTechnicalPermissionCount, ExpectedTechnicalPermissionCount, UnexpectedTechnicalPermissionCount,
    SoDConflictCount
FROM sataxis.PersonAgileRoleAssignment a
JOIN sataxis.Person person ON person.Id=a.PersonId AND person.IsDeleted=0
LEFT JOIN sataxis.AgileSquad membershipSquad ON membershipSquad.Id=a.SquadId AND membershipSquad.IsDeleted=0
LEFT JOIN sataxis.AgileTribe membershipTribe ON membershipTribe.Id=membershipSquad.TribeId AND membershipTribe.IsDeleted=0
OUTER APPLY (
    SELECT TOP (1) ou.Name AS OrganizationUnitName, p.Name AS PositionName
    FROM sataxis.PersonOrganizationalAssignment poa
    JOIN sataxis.OrganizationUnitPosition oup ON oup.Id=poa.OrganizationUnitPositionId AND oup.IsDeleted=0
    JOIN sataxis.OrganizationUnit ou ON ou.Id=oup.OrganizationUnitId AND ou.IsDeleted=0
    JOIN sataxis.Position p ON p.Id=oup.PositionId AND p.IsDeleted=0
    WHERE poa.PersonId=a.PersonId AND {PersonOrganizationalAssignmentQueries.CurrentOperationalSqlPredicate}
    ORDER BY CASE WHEN poa.IsPrimary=1 THEN 0 ELSE 1 END, poa.ValidFrom DESC, poa.Id DESC
) formal
WHERE a.IsDeleted = 0 AND (" + string.Join(" OR ", clauses.Select(x => "a." + x)) + @")
ORDER BY TribeName, SquadName, PersonDisplayName;";

        return await QueryAsync(sql, command =>
        {
            foreach (var parameter in parameters)
            {
                AddParameter(command, parameter.Name, parameter.Value);
            }
        }, cancellationToken);
    }

    public async Task<long> CountOptionalTableAsync(
        string logicalTable,
        CancellationToken cancellationToken = default
    )
    {
        if (!AllowedOptionalTables.TryGetValue(logicalTable, out var tableName))
        {
            throw new ArgumentOutOfRangeException(nameof(logicalTable), "Tabla operativa no admitida.");
        }
        if (!await TableExistsAsync(tableName, cancellationToken))
        {
            return 0;
        }

        var connection = _db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT COUNT_BIG(1) FROM sataxis.[{tableName}]";
            return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    private async Task<bool> TableExistsAsync(
        string tableName,
        CancellationToken cancellationToken
    )
    {
        var connection = _db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT CASE WHEN OBJECT_ID(@name, N'U') IS NULL THEN 0 ELSE 1 END";
            AddParameter(command, "@name", SataxisDbContext.DefaultSchema + "." + tableName);
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) == 1;
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    private async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> QueryAsync(
        string sql,
        Action<DbCommand> configure,
        CancellationToken cancellationToken
    )
    {
        var connection = _db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.CommandType = CommandType.Text;
            configure(command);
            var rows = new List<IReadOnlyDictionary<string, object?>>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < reader.FieldCount; i++)
                {
                    row[reader.GetName(i)] = await reader.IsDBNullAsync(i, cancellationToken) ? null : reader.GetValue(i);
                }
                rows.Add(row);
            }
            return rows;
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static void AddParameter(
        DbCommand command,
        string name,
        object? value
    )
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }
}
