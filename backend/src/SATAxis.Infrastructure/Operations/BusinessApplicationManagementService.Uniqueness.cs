using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class BusinessApplicationManagementService
{
    private const string DuplicateApplicationCodeMessage = "Ya existe una Aplicación con ese código.";
    private const string DuplicateConnectorIdentifierMessage =
        "El identificador externo ya está utilizado por otra Aplicación en este Conector. Ingrese un valor diferente.";

    // Traducir sólo las restricciones conocidas: otros errores SQL deben conservar su diagnóstico.
    private static bool IsUniqueIndexViolation(DbUpdateException error, string indexName)
        => error.GetBaseException() is SqlException sql && sql.Errors.Cast<SqlError>().Any(x =>
            (x.Number is 2601 or 2627) && x.Message.Contains(indexName, StringComparison.Ordinal));
}
