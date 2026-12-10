import type { ConnectorForm } from './connectorTypes';
import type { ConnectorMechanism } from './connectorMechanisms';

const quote = (name: string) => `[${name.replaceAll(']', ']]')}]`;
export type SqlAccountTable = Pick<ConnectorForm, 'accountTableSchema' | 'accountTable' | 'accountIdColumn' | 'accountNameColumn'>;

export function accountLookupExample(form: ConnectorForm, byId: boolean) {
  const table = `${quote(form.accountTableSchema || 'dbo')}.${quote(form.accountTable || 'Usuarios')}`;
  const id = quote(form.accountIdColumn || 'Id');
  const name = quote(form.accountNameColumn || 'Usuario');
  return `SELECT CONVERT(nvarchar(512), ${id}) AS ExternalAccountId,\n       ${name} AS ResolvedAccountName\nFROM ${table}\nWHERE ${byId ? `CONVERT(nvarchar(512), ${id}) = @ExternalAccountId` : `${name} = @UserName`};`;
}

export function accountEnumerationExample(form: ConnectorForm) {
  const table = `${quote(form.accountTableSchema || 'dbo')}.${quote(form.accountTable || 'Usuarios')}`;
  return `SELECT CONVERT(nvarchar(512), ${quote(form.accountIdColumn || 'Id')}) AS ExternalAccountId,\n       ${quote(form.accountNameColumn || 'UserName')} AS AccountName\nFROM ${table};`;
}

export function inventoryQueryExample(accountSource: ConnectorForm['accountSource'], mechanism: ConnectorMechanism, scoped: boolean, accountTable?: SqlAccountTable) {
  const nativeId = "CONCAT(u.principal_id, N':', CONVERT(varchar(256), u.sid, 1), N':', CONVERT(varchar(33), u.create_date, 126))";
  const nativeAccounts = "u.principal_id > 4 AND u.type IN ('S', 'U', 'G', 'E', 'X')";
  const id = accountSource === 'Native' || mechanism.kind === 'SqlDatabaseRole' || mechanism.kind === 'SqlObjectGrant'
    ? nativeId : `CONVERT(nvarchar(512), u.${quote(accountTable?.accountIdColumn || 'Id')})`;
  const name = accountSource === 'Native' ? 'u.name' : `u.${quote(accountTable?.accountNameColumn || 'UserName')}`;
  const filter = scoped ? `\n  AND ${id} IN ({{SATAxisExternalAccountIdParameters}})` : '';
  if (mechanism.kind === 'SqlDatabaseRole')
    return `-- Ejemplo de membresías directas. Ampliar si el alcance incluye roles heredados.\nSELECT u.name AS UserName,\n       ${nativeId} AS ExternalAccountId,\n       r.name AS AccessCode,\n       1 AS DirectPresent, 0 AS InheritedPresent\nFROM sys.database_principals u\nJOIN sys.database_role_members m ON m.member_principal_id = u.principal_id\nJOIN sys.database_principals r ON r.principal_id = m.role_principal_id\nWHERE ${nativeAccounts}${filter};`;
  if (mechanism.kind === 'SqlObjectGrant')
    return `-- Ejemplo de derechos directos sobre tablas completas.\n-- Ampliar si el alcance incluye derechos heredados, de esquema o de base.\nSELECT u.name AS UserName,\n       ${nativeId} AS ExternalAccountId,\n       QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name) AS AccessCode,\n       p.permission_name AS AccessRight,\n       1 AS DirectPresent, 0 AS InheritedPresent\nFROM sys.database_principals u\nJOIN sys.database_permissions p ON p.grantee_principal_id = u.principal_id\nJOIN sys.tables t ON t.object_id = p.major_id\nWHERE ${nativeAccounts}\n  AND p.class = 1 AND p.minor_id = 0 AND t.is_ms_shipped = 0\n  AND p.state IN ('G', 'W')\n  AND p.permission_name IN ('SELECT', 'INSERT', 'UPDATE', 'DELETE', 'REFERENCES')${filter};`;
  const table = `${quote(mechanism.schema || 'dbo')}.${quote(mechanism.table || 'Accesos')}`;
  const account = quote(mechanism.accountColumn || (mechanism.accountKey === 'ExternalId' ? 'AccountId' : 'UserName'));
  const access = quote(mechanism.accessColumn || 'PermissionCode');
  const application = mechanism.applicationColumn ? `, a.${quote(mechanism.applicationColumn)} AS ApplicationCode` : '';
  const status = mechanism.statusColumn ? `a.${quote(mechanism.statusColumn)} = N'${mechanism.activeValue.replaceAll("'", "''")}'` : '1 = 1';
  const accounts = accountSource === 'Native' ? 'sys.database_principals'
    : `${quote(accountTable?.accountTableSchema || 'dbo')}.${quote(accountTable?.accountTable || 'Usuarios')}`;
  const join = mechanism.accountKey === 'ExternalId' ? `CONVERT(nvarchar(512), a.${account}) = ${id}` : `a.${account} = ${name}`;
  const scope = mechanism.kind === 'SqlCustomCommand' ? ', a.[Ambito] AS ExternalScope' : '';
  return `SELECT ${name} AS UserName,\n       ${id} AS ExternalAccountId,\n       a.${access} AS AccessCode${application}${scope}\nFROM ${accounts} u\nJOIN ${table} a ON ${join}\nWHERE ${accountSource === 'Native' ? `${nativeAccounts} AND ` : ''}${status}${filter};`;
}

export function mechanismSqlExample(mechanism: ConnectorMechanism, operation: string, accessRight = 'SELECT', scopedAccess = false) {
  if (mechanism.kind === 'SqlDatabaseRole' || mechanism.kind === 'SqlObjectGrant') {
    const role = mechanism.kind === 'SqlDatabaseRole';
    const right = ['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'REFERENCES'].includes(accessRight) ? accessRight : 'SELECT';
    if (operation === 'Query' || operation === 'Verify') {
      const source = role
        ? 'sys.database_role_members WHERE USER_NAME(member_principal_id) = @ResolvedAccountName AND USER_NAME(role_principal_id) = @ResourceExternalReference'
        : `sys.database_permissions WHERE grantee_principal_id = USER_ID(@ResolvedAccountName) AND class = 1 AND major_id = OBJECT_ID(@ResourceExternalReference) AND minor_id = 0 AND permission_name = N'${right}' AND state IN ('G', 'W')`;
      return `SELECT CAST(CASE WHEN EXISTS (\n  SELECT 1 FROM ${source}\n) THEN 1 ELSE 0 END AS bit);`;
    }
    const resource = role ? 'QUOTENAME(@ResourceExternalReference)'
      : "QUOTENAME(PARSENAME(@ResourceExternalReference, 2)) + N'.' + QUOTENAME(PARSENAME(@ResourceExternalReference, 1))";
    const grant = role ? `N'ALTER ROLE ' + ${resource} + N' ADD MEMBER ' + QUOTENAME(@ResolvedAccountName)`
      : `N'GRANT ${right} ON OBJECT::' + ${resource} + N' TO ' + QUOTENAME(@ResolvedAccountName)`;
    const revoke = role ? `N'ALTER ROLE ' + ${resource} + N' DROP MEMBER ' + QUOTENAME(@ResolvedAccountName)`
      : `N'REVOKE ${right} ON OBJECT::' + ${resource} + N' FROM ' + QUOTENAME(@ResolvedAccountName)`;
    return operation === 'Grant' || operation === 'Revoke'
      ? `DECLARE @Sql nvarchar(max) = ${operation === 'Grant' ? grant : revoke};\nEXEC sys.sp_executesql @Sql;`
      : `DECLARE @Sql nvarchar(max);\nIF @ExpectedPermissionPresent = 1\n  SET @Sql = ${grant};\nELSE\n  SET @Sql = ${revoke};\nEXEC sys.sp_executesql @Sql;`;
  }
  const table = `${quote(mechanism.schema || 'dbo')}.${quote(mechanism.table || 'Accesos')}`;
  const account = quote(mechanism.accountColumn || 'Usuario');
  const access = quote(mechanism.accessColumn || 'Permiso');
  const key = mechanism.accountKey === 'ExternalId' ? '@ExternalAccountId' : '@ResolvedAccountName';
  const application = mechanism.applicationColumn ? quote(mechanism.applicationColumn) : '';
  const scoped = mechanism.kind === 'SqlCustomCommand' && scopedAccess;
  const applicationParameter = mechanism.kind === 'SqlEntitlementTable' ? '@ExternalApplicationIdentifier' : '@ApplicationCode';
  const predicate = `${account} = ${key} AND ${access} = @ResourceExternalReference${application ? ` AND ${application} = ${applicationParameter}` : ''}${scoped ? ` AND ISNULL([Ambito], N'') = @ResourceExternalScope` : ''}`;
  const columns = `${account}, ${access}${application ? `, ${application}` : ''}${scoped ? ', [Ambito]' : ''}`;
  const values = `${key}, @ResourceExternalReference${application ? `, ${applicationParameter}` : ''}${scoped ? ', @ResourceExternalScope' : ''}`;
  const status = mechanism.statusColumn ? quote(mechanism.statusColumn) : '';
  const minimum = mechanism.kind === 'SqlEntitlementTable' && Boolean(mechanism.minimumAccessReference?.trim());
  const accountPredicate = `${account} = ${key}${application ? ` AND ${application} = ${applicationParameter}` : ''}`;
  const grant = minimum ? `UPDATE ${table} SET ${access} = @ResourceExternalReference WHERE ${accountPredicate};` : status
    ? `IF EXISTS (SELECT 1 FROM ${table} WHERE ${predicate})\n  UPDATE ${table} SET ${status} = @MechanismActiveValue WHERE ${predicate};\nELSE\n  INSERT INTO ${table} (${columns}, ${status}) VALUES (${values}, @MechanismActiveValue);`
    : `IF NOT EXISTS (SELECT 1 FROM ${table} WHERE ${predicate})\n  INSERT INTO ${table} (${columns}) VALUES (${values});`;
  const revoke = minimum ? `UPDATE ${table} SET ${access} = @MechanismMinimumAccessReference WHERE ${predicate};` : status ? `UPDATE ${table} SET ${status} = @MechanismRevokedValue WHERE ${predicate};`
    : `DELETE FROM ${table} WHERE ${predicate};`;
  if (operation === 'Query' || operation === 'Verify')
    return `SELECT CAST(CASE WHEN EXISTS (\n  SELECT 1 FROM ${table}\n  WHERE ${predicate}${status ? ` AND ${status} = @MechanismActiveValue` : ''}\n) THEN 1 ELSE 0 END AS bit);`;
  return operation === 'Grant' ? grant : operation === 'Revoke' ? revoke
    : `IF @ExpectedPermissionPresent = 1\nBEGIN\n  ${grant}\nEND\nELSE\nBEGIN\n  ${revoke}\nEND`;
}
