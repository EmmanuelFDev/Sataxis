export type OperationExecutionSettings = {
  timeoutSeconds: number;
  maxRetries: number;
  idempotencyMode: string;
};

export function hasNativeIdempotency(type: string, operationType: string, command?: string | null, mechanismKind?: string | null) {
  if (type === 'ActiveDirectoryLdap' || type === 'Active Directory') return operationType !== 'Rollback';
  if (type !== 'SqlServer' && type !== 'SQL Server' && type !== 'SQL') return false;
  if (command?.trim() || mechanismKind === 'SqlCustomCommand' || mechanismKind === 'PlatformPermission') return false;
  return operationType !== 'Rollback' || mechanismKind === 'SqlDatabaseRole' || mechanismKind === 'SqlObjectGrant';
}

// Cambiar el código requiere confirmar otra vez que puede repetirse sin acumular efectos.
export function changedOperationCommand(commandTemplate: string | null) {
  return { commandTemplate, idempotencyMode: 'None', maxRetries: 0 };
}
