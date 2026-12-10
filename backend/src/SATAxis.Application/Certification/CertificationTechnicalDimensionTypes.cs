using System.Text.Json;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Certification;

public static class CertificationTechnicalDimensionTypes
{
    public const string TechnicalPlatform = "TechnicalPlatform";
    public const string Application = "Application";
    public const string Connector = "Connector";
    public const string TechnicalRole = "TechnicalRole";
    public const string TechnicalPermission = "TechnicalPermission";

    public static bool IsSupported(string type) => type is TechnicalPlatform or Application or Connector or TechnicalRole or TechnicalPermission;
}
