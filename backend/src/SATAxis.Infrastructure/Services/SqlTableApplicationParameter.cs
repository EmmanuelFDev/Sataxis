using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Services;

internal static class SqlTableApplicationParameter
{
    internal static SqlParameter Create(string value, string type)
    {
        var normalized = SqlTableApplicationIdentifier.Normalize(value, type, required: false);
        var sqlType = type switch { "Int32" => SqlDbType.Int, "Int64" => SqlDbType.BigInt, _ => SqlDbType.NVarChar };
        object parameterValue = normalized.Length == 0 ? DBNull.Value : type switch
        {
            "Int32" => int.Parse(normalized, CultureInfo.InvariantCulture),
            "Int64" => long.Parse(normalized, CultureInfo.InvariantCulture),
            _ => normalized
        };
        return new SqlParameter("@ExternalApplicationIdentifier", sqlType)
        { Size = sqlType == SqlDbType.NVarChar ? 128 : 0, Value = parameterValue };
    }
}
