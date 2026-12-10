import type { PersonAccountRecipientItem } from '@/features/persons/accounts/domain/personAccountRecipientTypes';
import type { RecipientAssociationPresentation } from './recipientAssociationPresentation';

type AccountAssociation = Pick<PersonAccountRecipientItem, 'businessApplicationId' | 'connectorId' | 'status' | 'access' | 'presentation'>;

export function summarizeAccountAssociations(items: readonly AccountAssociation[], associations?: readonly RecipientAssociationPresentation[], expectedCalculationAvailable?: boolean | null) {
  const linked = items.filter(item => item.status !== 'Deleted');
  const active = linked.filter(item => !item.status || item.status === 'Active' || item.status === 'Activo');
  const grouped = associations ?? linked.map(item => ({ businessApplicationId: String(item.businessApplicationId),
    group: item.presentation?.group ?? (item.access?.some(access => access.expected) ? 'Expected'
      : item.access?.some(access => access.observed) ? 'ObservedOnly' : 'Pending') }));
  const expectedAvailable = expectedCalculationAvailable !== false && (associations ? associations.every(item => item.expectedRoleCount != null && item.expectedPermissionCount != null)
    : linked.every(item => item.presentation ? item.presentation.expectedRoleCount != null && item.presentation.expectedPermissionCount != null : item.access !== undefined));
  return {
    expectedApplicationCount: expectedAvailable ? new Set(grouped.filter(item => item.group === 'Expected').map(item => String(item.businessApplicationId))).size : null,
    observedOnlyApplicationCount: new Set(grouped.filter(item => item.group === 'ObservedOnly').map(item => String(item.businessApplicationId))).size,
    retainedLinkCount: grouped.filter(item => item.group === 'Retained').length,
    connectorCount: new Set(linked.map(item => String(item.connectorId))).size,
    applicationCount: new Set(linked.map(item => String(item.businessApplicationId))).size,
    activeConnectorCount: new Set(active.map(item => String(item.connectorId))).size,
    activeApplicationCount: new Set(active.map(item => String(item.businessApplicationId))).size,
  };
}

export function formatAccountAssociationSummary(items: readonly AccountAssociation[], associations?: readonly RecipientAssociationPresentation[], expectedCalculationAvailable?: boolean | null): string {
  const summary = summarizeAccountAssociations(items, associations, expectedCalculationAvailable);
  const connectors = summary.connectorCount === 0
    ? 'Sin conectores vinculados'
    : `${summary.connectorCount} ${summary.connectorCount === 1 ? 'conector vinculado' : 'conectores vinculados'}`
      + (summary.activeConnectorCount === summary.connectorCount ? ''
        : ` (${summary.activeConnectorCount} con vínculo activo)`);
  const applications = summary.expectedApplicationCount == null ? 'Acceso esperado sin calcular'
    : `${summary.expectedApplicationCount} aplicaciones con acceso esperado`;
  return `${connectors} · ${applications} · ${summary.observedOnlyApplicationCount} con acceso detectado sin esperado · ${summary.retainedLinkCount} vínculos conservados`;
}
