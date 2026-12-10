namespace SATAxis.Infrastructure.Services;

internal enum AccessImpactExecutorKind
{
    Unavailable,
    ActiveDirectoryLdap,
    SqlServer,
    Odbc,
    PowerShell,
    CommandLine,
    SapRoles
}
