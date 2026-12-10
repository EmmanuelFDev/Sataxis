import type { ConnectorCapabilities } from '@/features/connectors/hooks/useConnectorCapabilities';
import type { ConnectorOperationConfiguration } from '@/features/connectors/connectorTypes';
import type { TechnicalPermissionOperationModel, TechnicalRoleOperationModel } from './functionalAccessTypes';

export function inheritedAccessOperation(capabilities: ConnectorCapabilities, mechanismId: string | null | undefined,
  type: ConnectorOperationConfiguration['operationType']): ConnectorOperationConfiguration | undefined {
  const common = capabilities.operationDefaults?.find(row => row.operationType === type);
  if (!common || !mechanismId) return common;
  const mechanism = capabilities.mechanisms.find(row => row.id === mechanismId);
  if (!mechanism || !mechanism.enabled)
    return { ...common, executionMode: 'Unavailable', commandTemplate: null, maxRetries: 0, source: 'Mechanism' };
  const configured = mechanism.operations.find(row => row.operationType === type);
  const unavailable = ['SqlCustomCommand', 'PlatformPermission'].includes(mechanism.kind)
    || mechanism.kind === 'SqlEntitlementTable' && type === 'Rollback';
  const native = ['SqlServer', 'ActiveDirectoryLdap'].includes(capabilities.connectorType);
  // El mecanismo tiene sus propios valores estándar; no hereda excepciones generales ocultas.
  const result: ConnectorOperationConfiguration = { ...common, source: 'Mechanism',
    executionMode: unavailable || !native ? 'Unavailable' : 'Automatic', commandTemplate: null,
    timeoutSeconds: 60, maxRetries: unavailable || !native ? 0 : 1, idempotencyMode: native ? 'Executor' : 'None', ...configured };
  return { ...result, maxRetries: result.executionMode === 'Unavailable' || result.idempotencyMode !== 'Executor' ? 0 : result.maxRetries };
}

export function withInheritedAccessOperation<T extends TechnicalPermissionOperationModel | TechnicalRoleOperationModel>(
  operation: T, capabilities: ConnectorCapabilities | undefined, mechanismId: string | null | undefined): T {
  const inherited = capabilities && inheritedAccessOperation(capabilities, mechanismId, operation.operationType);
  return !inherited ? operation : { ...operation,
    effectiveExecutionMode: inherited.executionMode, effectiveCommandTemplate: inherited.commandTemplate,
    effectiveTimeoutSeconds: inherited.timeoutSeconds, effectiveMaxRetries: inherited.maxRetries,
    effectiveIdempotencyMode: inherited.idempotencyMode, effectiveSource: inherited.source,
    supportsCommandTemplate: inherited.supportsCommandTemplate, executorKind: inherited.executorKind };
}
