using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SATAxis.Application.Certification;

namespace SATAxis.Infrastructure.Services;

/// <summary>Presentación de Desvíos usada antes de filtrar y ordenar su página SQL.</summary>
internal static partial class CertificationRunFindingPresenter
{
    internal static CertificationRunFinding Project(CertificationAccessDeviationView value,string? accessKind)
    {
        var category=accessKind switch { "PlatformAccount"=>"account","TechnicalRole" or "TechnicalPermission"=>"access",_=>"unresolved" };
        var criticality=Criticality(value.Severity);
        var criticalityLabel=criticality switch { "None"=>"Sin criticidad","Low"=>"Baja","Medium"=>"Media","High"=>"Alta",_=>"Crítica" };
        var status=Translate(value.Status);
        var access=!string.IsNullOrEmpty(value.AccessDisplayName)?value.AccessDisplayName
            :!string.IsNullOrEmpty(value.AccountName)?value.AccountName:"Elemento sin identificar";
        var accessLabel=category=="access"&&!string.IsNullOrEmpty(value.AccessCode)&&!access.Contains(value.AccessCode,StringComparison.Ordinal)
            ?$"{access} ({value.AccessCode})":access;
        var title=ResultLabel(category,string.IsNullOrEmpty(value.FindingType)?value.Type:value.FindingType)+": "+accessLabel;
        var explanation=Explanation(string.IsNullOrEmpty(value.Description)?value.Justification:value.Description);
        var recommendation=string.IsNullOrEmpty(value.Recommendation)?"Revisar el desvío y su evidencia.":Translate(value.Recommendation);
        var application=string.IsNullOrEmpty(value.ApplicationName)?"Sin Aplicación identificada":value.ApplicationName;
        var search=NormalizeSearch(string.Join(' ',new[] {value.DeviationNumber,value.PersonDisplayName,value.EmployeeNumber,
            value.AccountName,access,value.AccessCode,application,title,explanation,recommendation,criticalityLabel,status,CategoryLabel(category)}));
        return new(value,category,criticalityLabel,status,title,explanation,recommendation,application,search);
    }

    internal static string NormalizeSearch(string value)
        => new string(value.Normalize(NormalizationForm.FormD).Where(character=>character is <'\u0300' or >'\u036f').ToArray())
            .ToLower(CultureInfo.GetCultureInfo("es")).Trim();

    internal static string Criticality(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "none" or "ninguno" or "ninguna" or "0"=>"None",
        "low" or "baja" or "bajo" or "1"=>"Low",
        "high" or "alta" or "alto" or "3"=>"High",
        "critical" or "crítica" or "critica" or "crítico" or "critico" or "4"=>"Critical",
        _=>"Medium"
    };

    internal static int StatusGroup(string status) => status switch
    { "Open" or "InReview" or "PendingRemediation"=>1,"Remediated" or "FalsePositive" or "AcceptedRisk" or "Closed"=>2,_=>0 };

    internal static string CategoryLabel(string category) => category switch
    { "access"=>"Desvíos de accesos","account"=>"Desvíos de Cuentas",_=>"Tipo sin identificar" };

    private static string ResultLabel(string category,string result)
    {
        var subject=category=="account"?"Cuenta":category=="access"?"Acceso":"Elemento";
        // La presentación vigente oculta las referencias a prohibidos/huérfanos,
        // manteniendo sus resultados y cálculos. Mismo contrato de las vistas actuales.
        return result.ToLowerInvariant() switch
        {
            "missing" or "missingrequiredaccess"=>subject+" faltante",
            "excess" or "unauthorizedaccess"=>subject+" excedente",
            "unmapped" or "unmappedaccess"=>subject+" sin mapear",
            _=>category=="unresolved"?"Desvío registrado":"Desvío de "+(category=="account"?"Cuenta":"acceso")
        };
    }

    private static string Translate(string value) => value switch
    {
        ""=>"-","Open"=>"Abierto","InReview"=>"En revisión","PendingRemediation"=>"Pendiente de remediación",
        "Remediated"=>"Remediado","FalsePositive"=>"Falso positivo","AcceptedRisk"=>"Riesgo aceptado","Closed"=>"Cerrado",
        "Maintain"=>"Mantener el acceso","GrantOrValidate"=>"Otorgar o validar el acceso",
        "RevokeOrJustify"=>"Revocar o justificar el acceso","Revoke"=>"Revocar el acceso",
        "DisableAccount"=>"Deshabilitar la cuenta","WaitForEvidence"=>"Esperar evidencia","Investigate"=>"Investigar",
        "ResolveExternalIdentity"=>"Verificar identidad externa","ResolveRecipientAccount"=>"Definir la Cuenta receptora del acceso",
        "ResolveExternalAccountAndRecapture"=>"Resolver o restablecer la Cuenta y volver a consultar",
        "ReviewAccountDiscovery"=>"Revisar la cobertura de descubrimiento",
        "PlatformConnector"=>"conector de plataforma","PlatformAccount"=>"cuenta de plataforma",
        "FormalPositionRole"=>"posición y rol laboral","FormalContextualRole"=>"rol laboral contextual",
        "FormalAdditionalRole"=>"rol laboral adicional","PersonAgileRoleAssignment"=>"asignación de Rol Agile",
        "AuthorizedException"=>"excepción autorizada","ObservedRoleAssignment"=>"asignación de rol observada",
        "ObservedPermissionAssignment"=>"asignación de permiso observada","DirectAssignment"=>"asignación directa",
        "LaborRole"=>"Rol Laboral","AgileRole"=>"rol Agile",_=>value
    };

    private static string Explanation(string value)
        => SourceLabelPattern().Replace(value,match=>match.Groups[1].Value+Translate(match.Groups[2].Value));

    [GeneratedRegex(@"(^|(?:Esperado por |requerido por |definido por |mediante |Política: |Evidencia: |prohibido: |; ))(PlatformConnector|PlatformAccount|FormalPositionRole|FormalContextualRole|FormalAdditionalRole|PersonAgileRoleAssignment|AuthorizedException|ObservedRoleAssignment|ObservedPermissionAssignment|DirectAssignment|LaborRole|AgileRole)(?=:\s)",RegexOptions.CultureInvariant)]
    private static partial Regex SourceLabelPattern();
}
