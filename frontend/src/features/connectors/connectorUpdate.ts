import { isDeepEqual } from '@/shared/utils/isDeepEqual';
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import { buildPayload } from './connectorModel';
import type { ConnectorForm, ConnectorOperationConfiguration } from './connectorTypes';

export function projectConnectorUpdate(form: ConnectorForm) {
  const { operationalConfigurationJson, ...fields } = buildPayload(form);
  return { ...fields, code: fields.code.trim(), name: fields.name.trim(), configuration: JSON.parse(operationalConfigurationJson) as {
    mode: string; applicationCode: string; accessQuery: string;
    recipientRetentionMode: ConnectorForm['recipientRetentionMode'];
    nativeOperations?: ReturnType<typeof projectConnectorOperations>;
  } };
}

export function buildConnectorPatch(before: ConnectorForm, after: ConnectorForm, rowVersion: string | undefined) {
  const previous = projectConnectorUpdate(before);
  const proposed = projectConnectorUpdate(after);
  if (!isDeepEqual(projectConnectorOperations(before.operationConfigurations), projectConnectorOperations(after.operationConfigurations))) {
    proposed.configuration.nativeOperations = projectConnectorOperations(after.operationConfigurations);
  }
  return buildPartialUpdate(previous, proposed, rowVersion, after.operationReason);
}

export function projectConnectorOperations(operations: ConnectorOperationConfiguration[]) {
  return operations.map(({ operationType, executionMode, commandTemplate, timeoutSeconds, maxRetries, idempotencyMode, status }) =>
    ({ operationType, executionMode, commandTemplate, timeoutSeconds, maxRetries, idempotencyMode, status }))
    .sort((left, right) => left.operationType.localeCompare(right.operationType));
}
