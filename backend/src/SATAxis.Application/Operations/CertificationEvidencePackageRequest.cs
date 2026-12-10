using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record CertificationEvidencePackageRequest(
    Guid CampaignId,
    [MaxLength(320, ErrorMessage = "El nombre admite hasta 320 caracteres.")] string Name = ""
);
