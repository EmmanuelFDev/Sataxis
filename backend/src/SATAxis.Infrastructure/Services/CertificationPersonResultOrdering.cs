using System.Globalization;
using SATAxis.Application.Certification;

namespace SATAxis.Infrastructure.Services;

internal static class CertificationPersonResultOrdering
{
    private static readonly CompareInfo Spanish = CultureInfo.GetCultureInfo("es-AR").CompareInfo;

    internal sealed record QueryKey(int Rank,bool MissingA,byte[]? A,bool MissingB,byte[]? B,DateTimeOffset? Instant);

    // Estas claves permiten ordenar en SQL con el mismo comparador de la vista,
    // sin sustituir es-AR por una collation aproximadamente equivalente.
    internal static QueryKey CreateQueryKey(CertificationPersonResult row,string? field)
    {
        var key=field?.ToLowerInvariant();
        string? a=null,b=null; DateTimeOffset? instant=null;
        var rank=key=="status" ? 0 : Rank(row.Metrics.Status);
        bool missingA;
        if(key=="capturedat")
        {
            missingA=!row.HistoricalContextAvailable;
            if(!missingA) instant=row.Person.CapturedAt;
        }
        else
        {
            if(key=="formal")
            {
                var assignment=PrimaryFormal(row.Person);
                a=assignment is null ? null : assignment.PositionName.Length>0 ? assignment.PositionName : "Sin asignación formal";
                b=assignment is null ? null : string.Join(" > ",assignment.OrganizationPath.Select(x=>x.Name));
            }
            else if(key=="status") a=Label(row.Metrics.Status);
            else { a=row.Person.PersonName; b=row.Person.EmployeeNumber; }
            missingA=string.IsNullOrWhiteSpace(a);
        }
        static byte[]? Bytes(string? text)=>string.IsNullOrWhiteSpace(text) ? null
            : Spanish.GetSortKey(text,CompareOptions.IgnoreCase|CompareOptions.IgnoreNonSpace).KeyData;
        return new(rank,missingA,Bytes(a),string.IsNullOrWhiteSpace(b),Bytes(b),instant);
    }

    private static CertificationFormalAssignmentContext? PrimaryFormal(CertificationPersonContextSnapshot person)
        =>person.FormalAssignments.FirstOrDefault(x=>x.IsPrimary)??person.FormalAssignments.FirstOrDefault();

    public static List<CertificationPersonResult> Order(IEnumerable<CertificationPersonResult> rows, string? field, string? direction)
    {
        var descending = string.Equals(direction, "desc", StringComparison.OrdinalIgnoreCase);
        var key = field?.ToLowerInvariant();
        var comparer = Comparer<CertificationPersonResult>.Create((left, right) =>
        {
            // Los grupos se conservan completos antes de cortar la página.
            var group = key == "status"
                ? CompareText(Label(left.Metrics.Status), Label(right.Metrics.Status), descending)
                : Rank(left.Metrics.Status).CompareTo(Rank(right.Metrics.Status));
            if (group != 0) return group;
            int result;
            if (key == "formal")
            {
                var a = PrimaryFormal(left.Person);
                var b = PrimaryFormal(right.Person);
                result = CompareText(a is null ? null : a.PositionName.Length > 0 ? a.PositionName : "Sin asignación formal",
                    b is null ? null : b.PositionName.Length > 0 ? b.PositionName : "Sin asignación formal", descending);
                if (result == 0) result = CompareText(a is null ? null : string.Join(" > ", a.OrganizationPath.Select(x => x.Name)),
                    b is null ? null : string.Join(" > ", b.OrganizationPath.Select(x => x.Name)), descending);
            }
            else if (key == "capturedat")
            {
                DateTimeOffset? a = left.HistoricalContextAvailable ? left.Person.CapturedAt : null;
                DateTimeOffset? b = right.HistoricalContextAvailable ? right.Person.CapturedAt : null;
                result = a is null || b is null ? (a is null ? 1 : 0).CompareTo(b is null ? 1 : 0)
                    : a.Value.CompareTo(b.Value) * (descending ? -1 : 1);
            }
            else if (key == "status") result = 0;
            else
            {
                result = CompareText(left.Person.PersonName, right.Person.PersonName, key != "status" && descending);
                if (result == 0) result = CompareText(left.Person.EmployeeNumber, right.Person.EmployeeNumber, key != "status" && descending);
            }
            return result != 0 ? result : left.Person.PersonId.CompareTo(right.Person.PersonId);
        });
        return rows.OrderBy(x => x, comparer).ToList();
    }

    private static int CompareText(string? a, string? b, bool descending)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
            return string.IsNullOrWhiteSpace(a).CompareTo(string.IsNullOrWhiteSpace(b));
        return Spanish.Compare(a, b, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) * (descending ? -1 : 1);
    }

    private static int Rank(string status) => status switch
    {
        CertificationPersonResultStatuses.CertifiedWithoutFindings => 0,
        CertificationPersonResultStatuses.NoApplicableAccess => 1,
        CertificationPersonResultStatuses.CoverageIncomplete => 2,
        CertificationPersonResultStatuses.WithFindings => 3,
        _ => 4
    };

    private static string Label(string status) => status switch
    {
        CertificationPersonResultStatuses.CertifiedWithoutFindings => "Certificadas sin desvíos",
        CertificationPersonResultStatuses.NoApplicableAccess => "Sin accesos aplicables",
        CertificationPersonResultStatuses.CoverageIncomplete => "Cobertura incompleta",
        CertificationPersonResultStatuses.WithFindings => "Con desvíos",
        _ => status
    };
}
