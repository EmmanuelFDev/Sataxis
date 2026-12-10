import type { EntityId } from '@/shared/entityId';

export interface ConnectorNavigationState {
  connectorId: string;
  mode: 'view' | 'edit';
}

export function connectorNavigation(
  connectorId: EntityId,
  mode: ConnectorNavigationState['mode'] = 'view',
) {
  return {
    to: '/connectors',
    state: { connectorId: String(connectorId), mode } satisfies ConnectorNavigationState,
  } as const;
}
