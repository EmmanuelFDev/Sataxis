namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    // Misma regla que ReportUserPresentation.Format para poder filtrar y ordenar en SQL.
    private static string ReportSqlUserPresentation(string username, string personName, string fallback)
    {
        static string SingleLine(string expression) => $"TRIM({ReportSqlLiteral(SqlWhitespace)} FROM REPLACE(REPLACE(COALESCE({expression},N''),NCHAR(13),N' '),NCHAR(10),N' '))";
        var user = SingleLine(username);
        var person = SingleLine(personName);
        return $"CASE WHEN {user}=N'' THEN {ReportSqlLiteral(fallback)} WHEN {person}=N'' OR {ReportSqlUpper(person)}={ReportSqlUpper(user)} THEN {user} ELSE {user}+NCHAR(10)+{person} END";
    }
}
