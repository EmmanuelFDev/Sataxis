import { useContext } from 'react';
import { QueryClientContext, type QueryClient, type QueryKey } from '@tanstack/react-query';
import { ArrowUpRight } from 'lucide-react';
import { cn } from '@/lib/utils';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  entityCreateHref,
  entityCreateLabel,
  type EntityListNavigationKind,
} from './entityListNavigation';

export interface EmptyEntityCreateAction {
  entity: EntityListNavigationKind;
  label?: string;
}

export interface EmptyEntityCreateLinkProps {
  action: EmptyEntityCreateAction | EntityListNavigationKind;
  shortLabel?: boolean;
  className?: string;
}

const ENTITY_DOMAIN_QUERY_KEYS: Record<EntityListNavigationKind, readonly QueryKey[]> = {
  actionGovernancePolicy: [DOMAIN_QUERIES.actionGovernancePolicies.keys.domain],
  accessGovernancePolicy: [DOMAIN_QUERIES.accessGovernancePolicies.keys.domain],
  account: [DOMAIN_QUERIES.accounts.keys.domain],
  agileRole: [DOMAIN_QUERIES.agileRoles.keys.domain],
  application: [DOMAIN_QUERIES.businessApplications.keys.domain],
  businessProcess: [DOMAIN_QUERIES.businessProcesses.keys.domain],
  chapter: [DOMAIN_QUERIES.agileChapters.keys.domain, DOMAIN_QUERIES.agileStructures.keys.domain],
  connector: [DOMAIN_QUERIES.connectors.keys.domain],
  costCenter: [DOMAIN_QUERIES.costCenters.keys.domain],
  guild: [DOMAIN_QUERIES.agileGuilds.keys.domain, DOMAIN_QUERIES.agileStructures.keys.domain],
  laborRole: [DOMAIN_QUERIES.laborRoles.keys.domain],
  organizationUnit: [
    DOMAIN_QUERIES.organizationUnits.keys.domain,
    DOMAIN_QUERIES.organizationTree.keys.domain,
  ],
  organizationUnitType: [DOMAIN_QUERIES.organizationUnitTypes.keys.domain],
  person: [DOMAIN_QUERIES.persons.keys.domain],
  position: [
    DOMAIN_QUERIES.positions.keys.domain,
    DOMAIN_QUERIES.organizationUnitPositions.keys.domain,
  ],
  roleConfiguration: [DOMAIN_QUERIES.agileRoleConfigurations.keys.domain],
  scheduledJob: [DOMAIN_QUERIES.scheduledJobs.keys.domain],
  sodRule: [DOMAIN_QUERIES.sodRules.keys.domain],
  squad: [DOMAIN_QUERIES.agileSquads.keys.domain, DOMAIN_QUERIES.agileStructures.keys.domain],
  sysGroup: [DOMAIN_QUERIES.sysGroups.keys.domain, DOMAIN_QUERIES.approvers.keys.domain],
  sysRole: [DOMAIN_QUERIES.sysRoles.keys.domain],
  sysUser: [DOMAIN_QUERIES.sysUsers.keys.domain, DOMAIN_QUERIES.approvers.keys.domain],
  technicalConnection: [DOMAIN_QUERIES.technicalConnections.keys.domain],
  technicalPermission: [DOMAIN_QUERIES.technicalPermissions.keys.domain],
  technicalPlatform: [DOMAIN_QUERIES.technicalPlatforms.keys.domain],
  technicalRole: [DOMAIN_QUERIES.technicalRoles.keys.domain],
  tribe: [DOMAIN_QUERIES.agileTribes.keys.domain, DOMAIN_QUERIES.agileStructures.keys.domain],
};

function scheduleDomainRefreshOnReturn(
  queryClient: QueryClient | undefined,
  entity: EntityListNavigationKind,
) {
  if (!queryClient || typeof window === 'undefined' || typeof document === 'undefined') return;
  const queryKeys = ENTITY_DOMAIN_QUERY_KEYS[entity];
  if (!queryKeys?.length) return;

  let leftTab = false;
  let cleaned = false;

  const cleanup = () => {
    if (cleaned) return;
    cleaned = true;
    window.removeEventListener('blur', handleLeave);
    window.removeEventListener('focus', handleReturn);
    document.removeEventListener('visibilitychange', handleVisibility);
  };

  const handleLeave = () => {
    leftTab = true;
  };

  const handleReturn = () => {
    if (!leftTab) return;
    cleanup();
    for (const queryKey of queryKeys) {
      void queryClient.invalidateQueries({ queryKey });
    }
  };

  const handleVisibility = () => {
    if (document.visibilityState === 'hidden') {
      leftTab = true;
      return;
    }
    if (document.visibilityState === 'visible') {
      handleReturn();
    }
  };

  window.addEventListener('blur', handleLeave);
  window.addEventListener('focus', handleReturn);
  document.addEventListener('visibilitychange', handleVisibility);
}

export function EmptyEntityCreateLink({
  action,
  shortLabel = false,
  className,
}: EmptyEntityCreateLinkProps) {
  const queryClient = useContext(QueryClientContext);
  const entity = typeof action === 'string' ? action : action.entity;
  const fullLabel = typeof action === 'string'
    ? entityCreateLabel(entity)
    : action.label ?? entityCreateLabel(entity);
  const label = shortLabel ? 'Crear' : fullLabel;
  const href = entityCreateHref(entity);

  return (
    <a
      href={href}
      target="_blank"
      rel="noopener noreferrer"
      title={shortLabel ? fullLabel : undefined}
      onMouseDown={(event) => event.stopPropagation()}
      onPointerDown={(event) => event.stopPropagation()}
      onClick={(event) => {
        event.stopPropagation();
        scheduleDomainRefreshOnReturn(queryClient, entity);
      }}
      className={cn(
        'inline-flex items-center gap-0.5 font-medium text-secondary-color underline decoration-zinc-300 underline-offset-2 transition-colors hover:text-primary-color hover:decoration-zinc-500',
        className,
      )}
    >
      <span>{label}</span>
      <ArrowUpRight className="size-3 shrink-0 opacity-75" aria-hidden="true" />
    </a>
  );
}
