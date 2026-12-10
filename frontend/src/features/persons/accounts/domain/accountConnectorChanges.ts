import type {
  AccountConnectorChange,
  AccountConnectorChangeReasons,
} from './accountEditorTypes';

export function uniqueConnectorIds(connectorIds: Iterable<string>): string[] {
  return Array.from(new Set(Array.from(connectorIds).filter(Boolean)));
}

export function buildAccountConnectorChanges(
  originalConnectorIds: readonly string[],
  selectedConnectorIds: readonly string[],
  connectorNames: ReadonlyMap<string, string>,
  reasons: AccountConnectorChangeReasons = {},
): AccountConnectorChange[] {
  const original = new Set(originalConnectorIds);
  const selected = new Set(selectedConnectorIds);

  return [
    ...selectedConnectorIds
      .filter((connectorId) => !original.has(connectorId))
      .map((connectorId) => ({
        action: 'add' as const,
        connectorId,
        connectorName: connectorNames.get(connectorId) ?? connectorId,
        reason: reasons[connectorId]?.reason ?? '',
      })),
    ...originalConnectorIds
      .filter((connectorId) => !selected.has(connectorId))
      .map((connectorId) => ({
        action: 'remove' as const,
        connectorId,
        connectorName: connectorNames.get(connectorId) ?? connectorId,
        reason: reasons[connectorId]?.reason ?? '',
      })),
  ];
}

export function retainReasonsForChanges(
  changes: readonly AccountConnectorChange[],
  reasons: AccountConnectorChangeReasons,
): AccountConnectorChangeReasons {
  const connectorIds = new Set(changes.map((change) => change.connectorId));
  return Object.fromEntries(
    Object.entries(reasons).filter(([connectorId]) => connectorIds.has(connectorId)),
  );
}
