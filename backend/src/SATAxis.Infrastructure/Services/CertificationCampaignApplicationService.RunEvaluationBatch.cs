using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private sealed record RunEvaluationReadRow(CertificationEvaluation Evaluation, CertificationPersonContextSnapshot? Person);

    private async Task<PersonRunHeader?> FindReadRunHeaderAsync(Guid runId, CancellationToken ct)
    {
        var administrator = await CanReadAcrossCompaniesAsync(ct);
        var companyId = administrator ? null : await ResolveActorCompanyIdAsync(ct);
        if (!administrator && !companyId.HasValue) return null;
        return await (from run in _db.CertificationCampaignRuns.AsNoTracking()
            join campaign in _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
                on run.CertificationCampaignId equals campaign.Id
            where !run.IsDeleted && run.PublicId == runId && (administrator || campaign.CompanyId == companyId)
            select new PersonRunHeader(run.Id, campaign.CompanyId, run.StartedAt)).FirstOrDefaultAsync(ct);
    }

    private async Task<PersonQueryTables> PrepareRunContextLookupAsync(PersonRunHeader header, CancellationToken ct)
    {
        var tables = PersonQueryTables.Create();
        try
        {
            await CreatePersonQueryTablesAsync(tables, ct);
            var historical = await PreparePersonContextsAsync(tables, header, ct);
            // Validar la captura completa por ventanas antes de seleccionar contextos.
            // Un JSON histórico inválido conserva el fallback canónico de toda la captura.
            historical=await PreparePersonQueryKeysAsync(tables, header, new(), historical, ct);
            return tables with {Historical=historical};
        }
        catch
        {
            await DropPersonQueryTablesAsync(tables);
            throw;
        }
    }

    private async Task<IReadOnlyDictionary<long, RunEvaluationReadRow>> ReadRunEvaluationBatchAsync(
        PersonRunHeader header, long[] itemIds, PersonQueryTables contexts,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> scope,
        IReadOnlyList<CertificationEvidenceSourceResult> sources, CancellationToken ct,bool identityOnly=false,bool accessMetadata=false)
    {
        if(itemIds.Length==0) return new Dictionary<long,RunEvaluationReadRow>();
        var source=await ReadRunProjectionSourceBatchAsync(header,itemIds,contexts,scope,sources,ct,identityOnly:identityOnly,accessMetadata:accessMetadata);
        var projected=CertificationRunItemViewProjector.Project(source).Evaluations.ToDictionary(item=>item.CertificationItemId!.Value);
        var byPerson=source.PersonContexts!.ToDictionary(person=>person.PersonId);
        return source.Items.ToDictionary(item=>item.Id,item=>new RunEvaluationReadRow(projected[item.PublicId],
            item.PersonId.HasValue?byPerson.GetValueOrDefault(item.PersonId.Value):null));
    }

    private async Task<CertificationRunItemProjectionSource> ReadRunProjectionSourceBatchAsync(
        PersonRunHeader header,long[] itemIds,PersonQueryTables contexts,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> scope,
        IReadOnlyList<CertificationEvidenceSourceResult> sources,CancellationToken ct,
        IReadOnlyList<AccessDeviation>? deviations=null,bool identityOnly=false,bool accessMetadata=false)
    {
        if (itemIds.Length > 128) throw new ArgumentException("La ventana de evaluaciones admite hasta 128 ítems.");
        if (itemIds.Length == 0) throw new ArgumentException("Debe indicar al menos un Ítem en la ventana de proyección.");
        using var budget = ReportReadBudget.Current is null ? ReportReadBudget.Begin() : null;
        var itemQuery = _db.CertificationItems.AsNoTracking()
            .Where(item => item.CertificationCampaignRunId == header.Id && itemIds.Contains(item.Id));
        // Las filas de Desvíos no necesitan los cuerpos de evidencia, capacidades
        // ni orígenes de la evaluación. Su proyector conserva los campos históricos.
        if(identityOnly||accessMetadata) itemQuery=itemQuery.Select(item=>new CertificationItem
        {
            Id=item.Id,PublicId=item.PublicId,CertificationCampaignRunId=item.CertificationCampaignRunId,
            SequenceNumber=item.SequenceNumber,CanonicalAccessKey=item.CanonicalAccessKey,AccessKind=item.AccessKind,
            AccessCode=item.AccessCode,AccessDisplayName=item.AccessDisplayName,PersonId=item.PersonId,AccountId=item.AccountId,
            TechnicalPlatformId=item.TechnicalPlatformId,BusinessApplicationId=item.BusinessApplicationId,
            TechnicalRoleId=item.TechnicalRoleId,TechnicalPermissionId=item.TechnicalPermissionId,
            AccessComparisonResult=item.AccessComparisonResult,IsExpectedAccess=item.IsExpectedAccess,IsObservedAccess=item.IsObservedAccess,
            AccessEvaluationEvidenceJson=item.AccessEvaluationEvidenceJson,
            EvaluationExplanation=accessMetadata?item.EvaluationExplanation:"",
            Criticality=accessMetadata?item.Criticality:"Medium"
        });
        else if(deviations is not null) itemQuery=itemQuery.Select(item=>new CertificationItem
        {
            Id=item.Id,PublicId=item.PublicId,CertificationCampaignRunId=item.CertificationCampaignRunId,
            SequenceNumber=item.SequenceNumber,CanonicalAccessKey=item.CanonicalAccessKey,AccessKind=item.AccessKind,
            AccessCode=item.AccessCode,AccessDisplayName=item.AccessDisplayName,PersonId=item.PersonId,AccountId=item.AccountId,
            TechnicalPlatformId=item.TechnicalPlatformId,BusinessApplicationId=item.BusinessApplicationId,
            TechnicalRoleId=item.TechnicalRoleId,TechnicalPermissionId=item.TechnicalPermissionId
        });
        var items=await itemQuery.OrderBy(item=>item.SequenceNumber).ThenBy(item=>item.Id).ToListAsync(ct);
        var personIds = items.Where(item => item.PersonId.HasValue).Select(item => item.PersonId!.Value).Distinct().ToArray();
        var accountIds = items.Where(item => item.AccountId.HasValue).Select(item => item.AccountId!.Value).Distinct().ToArray();
        var platformIds = items.Where(item => item.TechnicalPlatformId.HasValue).Select(item => item.TechnicalPlatformId!.Value).Distinct().ToArray();
        var applicationIds = items.Where(item => item.BusinessApplicationId.HasValue).Select(item => item.BusinessApplicationId!.Value).Distinct().ToArray();
        var persons = await _db.Persons.AsNoTracking().Where(row => personIds.Contains(row.Id))
            .Select(row => new Person { Id = row.Id, PublicId = row.PublicId, FirstName = row.FirstName,
                LastName = row.LastName, EmployeeNumber = row.EmployeeNumber }).ToDictionaryAsync(row => row.Id, ct);
        var accounts = await _db.Accounts.AsNoTracking().Where(row => accountIds.Contains(row.Id))
            .Select(row => new Account { Id = row.Id, Username = row.Username }).ToDictionaryAsync(row => row.Id, ct);
        var platforms = await _db.TechnicalPlatforms.AsNoTracking().Where(row => platformIds.Contains(row.Id))
            .Select(row => new TechnicalPlatform { Id = row.Id, Code = row.Code, Name = row.Name }).ToDictionaryAsync(row => row.Id, ct);
        var applications = await _db.BusinessApplications.AsNoTracking().Where(row => applicationIds.Contains(row.Id))
            .Select(row => new BusinessApplication { Id = row.Id, PublicId=row.PublicId,Code = row.Code, Name = row.Name }).ToDictionaryAsync(row => row.Id, ct);
        var roles=new Dictionary<long,TechnicalRole>();var permissions=new Dictionary<long,TechnicalPermission>();
        if(deviations is not null)
        {
            var roleIds=items.Where(item=>item.TechnicalRoleId.HasValue).Select(item=>item.TechnicalRoleId!.Value).Distinct().ToArray();
            var permissionIds=items.Where(item=>item.TechnicalPermissionId.HasValue).Select(item=>item.TechnicalPermissionId!.Value).Distinct().ToArray();
            roles=await _db.TechnicalRoles.AsNoTracking().Where(row=>roleIds.Contains(row.Id))
                .Select(row=>new TechnicalRole{Id=row.Id,Name=row.Name}).ToDictionaryAsync(row=>row.Id,ct);
            permissions=await _db.TechnicalPermissions.AsNoTracking().Where(row=>permissionIds.Contains(row.Id))
                .Select(row=>new TechnicalPermission{Id=row.Id,Name=row.Name}).ToDictionaryAsync(row=>row.Id,ct);
        }
        var people = await ReadRunContextSubsetAsync(contexts, personIds, ct);
        return new CertificationRunItemProjectionSource
        {
            Run = new CertificationCampaignRun { Id = header.Id }, EvidenceSourceResults = sources,
            Items = items, AccessDeviations = deviations??[], AccessRemediationTasks = [], Persons = persons, Accounts = accounts,
            TechnicalPlatforms = platforms, Applications = applications,
            Roles = roles, Permissions = permissions,
            TechnicalScopeApplications = scope, PersonResults = [], PersonContexts = people
        };
    }

    private async Task<IReadOnlyList<CertificationPersonContextSnapshot>> ReadRunContextSubsetAsync(PersonQueryTables lookup,
        long[] personIds, CancellationToken ct)
    {
        if (personIds.Length == 0) return [];
        var result = new List<CertificationPersonContextSnapshot>(personIds.Length);
        await using var command = PersonQueryCommand($"""
            WITH selected AS(
                SELECT k.PersonId,MIN(k.Ordinal) Ordinal FROM {lookup.Keys} k
                WHERE k.PersonId IN(SELECT Id FROM OPENJSON(@ids) WITH(Id bigint '$')) GROUP BY k.PersonId
            )
            SELECT c.Body FROM selected JOIN {lookup.Contexts} c ON c.Ordinal=selected.Ordinal ORDER BY selected.Ordinal;
            """, ("@ids", JsonSerializer.Serialize(personIds)));
        await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct);
        while (await reader.ReadAsync(ct)) result.Add(
            JsonSerializer.Deserialize<CertificationPersonContextSnapshot>(reader.GetString(0), PersonQueryJson)
                ?? throw new InvalidOperationException("No se pudo leer el contexto histórico de la evaluación."));
        return result;
    }

    private async Task<IReadOnlyList<CertificationHierarchyTechnicalApplication>> ReadRunTechnicalApplicationsAsync(
        long runId, CancellationToken ct)
    {
        using var budget = ReportReadBudget.Begin();
        await using var command = PersonQueryCommand("""
            SELECT TOP(1) N'{"technicalScopeApplications":'+CASE WHEN j.[type]=4 THEN j.[value] ELSE N'[]' END+N'}'
            FROM sataxis.CertificationCampaignRun r
            CROSS APPLY OPENJSON(CASE WHEN ISJSON(r.ScopeSnapshotJson)=1 THEN r.ScopeSnapshotJson ELSE N'{}' END) j
            WHERE r.Id=@run AND UPPER(j.[key]) COLLATE Latin1_General_100_BIN2=N'TECHNICALSCOPEAPPLICATIONS';
            """, ("@run", runId));
        await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct);
        return await reader.ReadAsync(ct)
            ? CertificationHierarchySnapshotReader.ReadTechnicalApplications(reader.GetString(0)) : [];
    }
}
