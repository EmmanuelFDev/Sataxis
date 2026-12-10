import type { TechnicalAccessItem, TechnicalAccessScopeOption } from '@/features/catalog/technicalAccessTypes';
import type {
  AccessGovernancePolicyCatalogOption,
  AccessGovernancePolicyConnectorOption,
  AccessGovernancePolicyDraft,
} from './accessGovernancePolicyModel';

export type AccessGovernanceScopeFields = Pick<AccessGovernancePolicyDraft, 'technicalPlatformId' | 'businessApplicationId'
  | 'connectorType' | 'connectorId' | 'minimumCriticality' | 'technicalAction'>;
type ScopeCatalogs = {
  applicationMap: ReadonlyMap<string, AccessGovernancePolicyCatalogOption>;
  connectorMap: ReadonlyMap<string, AccessGovernancePolicyConnectorOption>;
  scopes?: readonly TechnicalAccessScopeOption[];
};

const criticalities = [['low', 'bajo'], ['medium', 'medio'], ['high', 'alto'], ['critical', 'crítico', 'critico']];

function criticalityRank(criticality: string) {
  return criticalities.findIndex(labels => labels.includes(criticality.trim().toLowerCase()));
}

export function updateAccessGovernanceScope(
  draft: AccessGovernancePolicyDraft,
  changes: Partial<AccessGovernanceScopeFields>,
  catalogs: ScopeCatalogs,
  target?: TechnicalAccessItem,
): AccessGovernancePolicyDraft {
  const next = { ...draft, ...changes };
  const applicationPlatforms = catalogs.applicationMap.get(next.businessApplicationId)?.technicalPlatformIds;
  if (changes.technicalPlatformId && applicationPlatforms && !applicationPlatforms.includes(changes.technicalPlatformId)) {
    next.businessApplicationId = '';
  }

  const connector = catalogs.connectorMap.get(next.connectorId);
  if (connector && (
    (next.technicalPlatformId && connector.technicalPlatformId !== next.technicalPlatformId)
    || (next.connectorType && connector.type !== next.connectorType)
    || (changes.businessApplicationId && applicationPlatforms && connector.technicalPlatformId
      && !applicationPlatforms.includes(connector.technicalPlatformId))
  )) next.connectorId = '';

  if ((changes.technicalPlatformId || changes.businessApplicationId) && next.connectorType && !next.connectorId) {
    const connectors = [...catalogs.connectorMap.values()];
    const compatible = connectors.some(candidate => candidate.type === next.connectorType
      && (!next.technicalPlatformId || candidate.technicalPlatformId === next.technicalPlatformId)
      && (!next.businessApplicationId || !catalogs.scopes || catalogs.scopes.some(scope =>
        scope.businessApplicationId === next.businessApplicationId && scope.connectorId === candidate.id)));
    if (!compatible) next.connectorType = '';
  }

  if (!target || target.id !== (draft.technicalRoleId || draft.technicalPermissionId) || !target.code) return next;

  const targetConnector = target.connectorId ? catalogs.connectorMap.get(target.connectorId) : undefined;
  const hasPhysicalScope = next.technicalPlatformId || next.businessApplicationId || next.connectorId || next.connectorType;
  const isCompatible = !(target.materializationMode === 'LogicalContainer' && hasPhysicalScope)
    && (!next.technicalPlatformId || target.technicalPlatformId === next.technicalPlatformId)
    && (!next.businessApplicationId || target.businessApplicationId === next.businessApplicationId)
    && (!next.connectorId || target.connectorId === next.connectorId)
    && (!next.connectorType || targetConnector?.type === next.connectorType)
    && (!next.minimumCriticality || criticalityRank(target.criticality) >= criticalityRank(next.minimumCriticality))
    && (!next.technicalAction || (target.kind === 'Permission'
      && (!target.action || target.action.toLowerCase() === next.technicalAction.toLowerCase())));

  return isCompatible ? next : { ...next, technicalRoleId: '', technicalPermissionId: '' };
}

export function selectAccessGovernanceTarget(
  draft: AccessGovernancePolicyDraft,
  kind: 'Role' | 'Permission',
  id: string,
  connectorMap: ScopeCatalogs['connectorMap'],
  item?: TechnicalAccessItem,
): AccessGovernancePolicyDraft {
  if (!id) return { ...draft, [kind === 'Role' ? 'technicalRoleId' : 'technicalPermissionId']: '' };

  const next = {
    ...draft,
    technicalRoleId: kind === 'Role' ? id : '',
    technicalPermissionId: kind === 'Permission' ? id : '',
    technicalAction: kind === 'Role' ? '' : draft.technicalAction,
  };
  if (!item || item.materializationMode === 'LogicalContainer') return next;

  const connectorId = item.connectorId || next.connectorId;
  return {
    ...next,
    technicalPlatformId: item.technicalPlatformId || next.technicalPlatformId,
    businessApplicationId: item.businessApplicationId || next.businessApplicationId,
    connectorId,
    connectorType: connectorMap.get(connectorId)?.type || next.connectorType,
  };
}
