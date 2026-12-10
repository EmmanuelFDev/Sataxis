
using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExcelDataReader;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using TechnicalAccessRuntimeCommand = SATAxis.Infrastructure.Services.AccessImpactService.TechnicalAccessRuntimeCommand;

namespace SATAxis.Infrastructure.Services;

public sealed class CertificationEvidencePackageService : ICertificationEvidencePackageService
{
    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;

    public CertificationEvidencePackageService(
        SataxisDbContext db,
        IAuditWriter audit
    )
    {
        _db = db;
        _audit = audit;
    }

    public async Task<CertificationEvidencePackageResultDto> GenerateAsync(
        CertificationEvidencePackageRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (request.Name is { Length: > 320 })
            throw new System.ComponentModel.DataAnnotations.ValidationException("El nombre del paquete admite hasta 320 caracteres.");
        var campaign = await _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters().FirstOrDefaultAsync(x => x.PublicId == request.CampaignId, cancellationToken)
            ?? throw new InvalidOperationException("Campaña inexistente.");
        var run = await _db.CertificationCampaignRuns.AsNoTracking()
            .Where(x => x.CertificationCampaignId == campaign.Id)
            .OrderByDescending(x => x.StartedAt)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("La campaña todavía no posee una ejecución de la cual generar evidencias.");
        var summary = CompactJsonSerializer.Serialize(new { campaign.Code, campaign.Name, generatedAt = DateTimeOffset.UtcNow });
        async Task<(CertificationEvidencePackage Package, int ItemCount)> Persist(CancellationToken ct)
        {
            var package = new CertificationEvidencePackage { CertificationCampaignRunId = run.Id, Name = string.IsNullOrWhiteSpace(request.Name) ? $"Paquete de evidencia {campaign.Name}" : request.Name, ScopeSummaryJson = summary, IntegrityHash = Sha256Hasher.ComputeUpperHex(summary), StorageReference = $"db://certificationcampaignruns/{run.PublicId}" };
            package.PackageNumber = $"EVD-{package.PublicId:N}";
            _db.CertificationEvidencePackages.Add(package);
            await _db.SaveChangesAsync(ct);
            var packageItems = new List<CertificationEvidencePackageItem>();
            CertificationEvidencePackageContentBuilder.AddItem(packageItems, package.Id, "Campaign", campaign.Id, "Campaña", summary);
            await AccountDiscoveryEvidencePackageWriter.AddAsync(_db, package.Id, run.Id, packageItems, ct);
            _db.CertificationEvidencePackageItems.AddRange(packageItems);
            package.IntegrityHash = CertificationEvidencePackageContentBuilder.ComputeIntegrityHash(packageItems);
            package.Status = "Sealed";
            await _db.SaveChangesAsync(ct);
            return (package, packageItems.Count);
        }

        var (savedPackage, itemCount) = _db.Database.IsRelational()
            ? await SataxisEfTransaction.ExecuteAsync(_db, Persist, cancellationToken)
            : await Persist(cancellationToken);
        await _audit.WriteAsync("CertificationEvidencePackageGenerated", nameof(CertificationEvidencePackage), savedPackage.PublicId, newValues: savedPackage, cancellationToken: cancellationToken);
        return new CertificationEvidencePackageResultDto(savedPackage.PublicId, savedPackage.PackageNumber, savedPackage.IntegrityHash, itemCount);
    }
}
