using System.IO.Compression;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Data;
using SqlServerSerialQuery = SATAxis.Infrastructure.Querying.SqlServerSerialQuery;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task<List<CertificationRunSummarySource>> ReadRunListPageAsync(
        IQueryable<CertificationRunSummarySource> query, CancellationToken ct)
    {
        if (!_db.Database.IsSqlServer()) return await query.ToListAsync(ct);

        // Se comprime sólo el transporte; el parser recibe exactamente el documento original.
        var packed = query.Select(row => new RunListSqlRow
        {
            Id = row.Id,
            PublicId = row.PublicId,
            CampaignId = row.CampaignId,
            CampaignName = row.CampaignName,
            CampaignCode = row.CampaignCode,
            CampaignDeleted = row.CampaignDeleted,
            RunNumber = row.RunNumber,
            Status = row.Status,
            StatusLabel = row.StatusLabel,
            StartedAt = row.StartedAt,
            FinishedAt = row.FinishedAt,
            TotalItems = row.TotalItems,
            CompliantCount = row.CompliantCount,
            MissingCount = row.MissingCount,
            ExcessCount = row.ExcessCount,
            OrphanCount = row.OrphanCount,
            ForbiddenCount = row.ForbiddenCount,
            RemediationCount = row.RemediationCount,
            EvaluationVersion = row.EvaluationVersion,
            ErrorMessage = row.ErrorMessage,
            EvaluatedCount = row.EvaluatedCount,
            NotEvaluableCount = row.NotEvaluableCount,
            EvidenceStatus = row.EvidenceStatus,
            AvailableEvidenceSourceCount = row.AvailableEvidenceSourceCount,
            UnavailableEvidenceSourceCount = row.UnavailableEvidenceSourceCount,
            SystemTimeZoneIdSnapshot = row.SystemTimeZoneIdSnapshot,
            VerifiedAt = row.VerifiedAt,
            VerificationComment = row.VerificationComment,
            RowVersion = row.RowVersion,
            ScheduledOccurrenceAt = row.ScheduledOccurrenceAt,
            RecurrenceRevision = row.RecurrenceRevision,
            RetryOfCertificationCampaignRunId = row.RetryOfCertificationCampaignRunId,
            ScopeSnapshotGzip = SataxisDbContext.CompressSnapshotForList(row.ScopeSnapshotJson),
            SummaryGzip = SataxisDbContext.CompressSnapshotForList(row.SummaryJson),
            AccessCount = row.AccessCount,
            CompliantAccessCount = row.CompliantAccessCount,
            DeviationCount = row.DeviationCount,
        }).TagWith("SATAxis:CertificationRunList73");
        var records = await SqlServerSerialQuery.ListAsync(_db, packed, ct);
        var rows = new List<CertificationRunSummarySource>(records.Count);
        foreach (var record in records)
        {
            var scope = await InflateSnapshotAsync(record.ScopeSnapshotGzip, ct);
            var summary = await InflateSnapshotAsync(record.SummaryGzip, ct);
            rows.Add(record.ToSummarySource(scope, summary));
        }
        return rows;
    }

    private static async Task<string> InflateSnapshotAsync(byte[] payload, CancellationToken ct)
    {
        using var compressed = new MemoryStream(payload, writable: false);
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
        using var utf16 = new MemoryStream();
        await gzip.CopyToAsync(utf16, ct);
        if ((utf16.Length & 1) != 0)
            throw new InvalidDataException("El snapshot comprimido no contiene texto UTF-16 completo.");
        ct.ThrowIfCancellationRequested();
        // COMPRESS(nvarchar) conserva unidades UTF-16 LE. No usar un decoder que
        // sustituya surrogates: también se preservan los documentos históricos inválidos.
        return string.Create(checked((int)utf16.Length / 2), utf16, static (chars, buffer) =>
        {
            var bytes = buffer.GetBuffer();
            for (var index = 0; index < chars.Length; index++)
                chars[index] = (char)(bytes[index * 2] | bytes[index * 2 + 1] << 8);
        });
    }

    private sealed class RunListSqlRow
    {
        public long Id { get; set; }
        public Guid PublicId { get; set; }
        public Guid CampaignId { get; set; }
        public string CampaignName { get; set; } = "";
        public string CampaignCode { get; set; } = "";
        public bool CampaignDeleted { get; set; }
        public string RunNumber { get; set; } = "";
        public string Status { get; set; } = "";
        public string StatusLabel { get; set; } = "";
        public DateTimeOffset StartedAt { get; set; }
        public DateTimeOffset? FinishedAt { get; set; }
        public int TotalItems { get; set; }
        public int CompliantCount { get; set; }
        public int MissingCount { get; set; }
        public int ExcessCount { get; set; }
        public int OrphanCount { get; set; }
        public int ForbiddenCount { get; set; }
        public int RemediationCount { get; set; }
        public string EvaluationVersion { get; set; } = "";
        public string ErrorMessage { get; set; } = "";
        public int EvaluatedCount { get; set; }
        public int NotEvaluableCount { get; set; }
        public string EvidenceStatus { get; set; } = "";
        public int AvailableEvidenceSourceCount { get; set; }
        public int UnavailableEvidenceSourceCount { get; set; }
        public string SystemTimeZoneIdSnapshot { get; set; } = "";
        public DateTimeOffset? VerifiedAt { get; set; }
        public string VerificationComment { get; set; } = "";
        public byte[] RowVersion { get; set; } = [];
        public DateTimeOffset? ScheduledOccurrenceAt { get; set; }
        public int? RecurrenceRevision { get; set; }
        public long? RetryOfCertificationCampaignRunId { get; set; }
        public byte[] ScopeSnapshotGzip { get; set; } = [];
        public byte[] SummaryGzip { get; set; } = [];
        public int AccessCount { get; set; }
        public int CompliantAccessCount { get; set; }
        public int DeviationCount { get; set; }

        internal CertificationRunSummarySource ToSummarySource(string scope, string summary) => new()
        {
            Id = Id,
            PublicId = PublicId,
            CampaignId = CampaignId,
            CampaignName = CampaignName,
            CampaignCode = CampaignCode,
            CampaignDeleted = CampaignDeleted,
            RunNumber = RunNumber,
            Status = Status,
            StatusLabel = StatusLabel,
            StartedAt = StartedAt,
            FinishedAt = FinishedAt,
            TotalItems = TotalItems,
            CompliantCount = CompliantCount,
            MissingCount = MissingCount,
            ExcessCount = ExcessCount,
            OrphanCount = OrphanCount,
            ForbiddenCount = ForbiddenCount,
            RemediationCount = RemediationCount,
            EvaluationVersion = EvaluationVersion,
            ErrorMessage = ErrorMessage,
            EvaluatedCount = EvaluatedCount,
            NotEvaluableCount = NotEvaluableCount,
            EvidenceStatus = EvidenceStatus,
            AvailableEvidenceSourceCount = AvailableEvidenceSourceCount,
            UnavailableEvidenceSourceCount = UnavailableEvidenceSourceCount,
            SystemTimeZoneIdSnapshot = SystemTimeZoneIdSnapshot,
            VerifiedAt = VerifiedAt,
            VerificationComment = VerificationComment,
            RowVersion = RowVersion,
            ScheduledOccurrenceAt = ScheduledOccurrenceAt,
            RecurrenceRevision = RecurrenceRevision,
            RetryOfCertificationCampaignRunId = RetryOfCertificationCampaignRunId,
            ScopeSnapshotJson = scope,
            SummaryJson = summary,
            AccessCount = AccessCount,
            CompliantAccessCount = CompliantAccessCount,
            DeviationCount = DeviationCount,
        };
    }
}
