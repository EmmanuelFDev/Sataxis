namespace SATAxis.Domain.Entities;

public static class SysRoleCodes
{
    public const string SuperAdministrator = "SUPER_ADMIN";
    public const string IamAdministrator = "IAM_ADMIN";
    public const string ApplicationOwner = "APPLICATION_OWNER";
    public const string AreaManager = "AREA_MANAGER";
    public const string Certifier = "CERTIFIER";
    public const string Remediator = "REMEDIATOR";
    public const string Auditor = "AUDITOR";
    public const string ConnectorOperator = "CONNECTOR_OPERATOR";
    public const string ReadOnlyUser = "READ_ONLY_USER";

    public const string AdminRoles = SuperAdministrator + "," + IamAdministrator;
    public const string ReadRoles = SuperAdministrator + "," + IamAdministrator + "," + ApplicationOwner + "," + AreaManager + "," + Certifier + "," + Remediator + "," + Auditor + "," + ConnectorOperator + "," + ReadOnlyUser;
}
