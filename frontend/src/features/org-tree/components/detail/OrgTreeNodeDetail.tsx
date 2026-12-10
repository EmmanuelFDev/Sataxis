import { OrgTreePositionsTable } from './OrgTreePositionsTable';
import { OrgTreeLaborRolesTable } from './OrgTreeLaborRolesTable';
import { OrgTreeTechnicalAccessTable } from './OrgTreeTechnicalAccessTable';
import { OrgTreeAgileAssignmentsTable } from './OrgTreeAgileAssignmentsTable';
import { useOrgTreeRoleTypeNavigation } from '../../hooks/useOrgTreeRoleTypeNavigation';
import { Button } from '@/components/ui/button';
import { OrgTreePersonsTable } from './OrgTreePersonsTable';
import { OrgTreeAccountsTable } from './OrgTreeAccountsTable';
import { PillGroup, type PillFilterGroup } from '@/shared/ui/FilterBar/PillGroup';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { Switch } from '@/shared/ui/Switch/Switch';
import {
  AlertCircle,
  Network,
  RefreshCw
} from 'lucide-react';
import { cn } from '@/lib/utils';
import { useMemo, useState } from 'react';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import type { OrgTreeDetailTab } from '../../api/orgTreeDetailContracts';
import type { OrgTreeNode } from '../../domain/orgTreeTypes';
import { useOrgTreeCatalogCountsQuery } from '../../hooks/queries/useOrgTreeCatalogCountsQuery';
import { useResourcePermission } from '@/features/auth/AuthContext';

import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { useOrgTreeDetailTabNavigation } from '../../hooks/useOrgTreeDetailTabNavigation';

export interface OrgTreeNodeDetailProps {
  node: OrgTreeNode | null;
}

interface OrgTreeTabContainerProps {
  children: React.ReactNode;
  className?: string;
}

function OrgTreeTabContainer({ children, className }: OrgTreeTabContainerProps) {
  return (
    <div className={cn('flex-1 min-h-0 w-full px-0 flex flex-col overflow-hidden pt-2', className)}>
      {children}
    </div>
  );
}

export function OrgTreeNodeDetail({ node }: OrgTreeNodeDetailProps) {
  const { activeTab: requestedTab, selectTab, includeDescendants, selectDescendants } = useOrgTreeDetailTabNavigation();
  const canReadPersons = useResourcePermission('Person.Read');
  const canReadPositions = useResourcePermission('Position.Read');
  const canReadLaborRoles = useResourcePermission('LaborRole.Read');
  const canReadAccounts = useResourcePermission('Account.Read');
  const canReadTechnicalRoles = useResourcePermission('TechnicalRole.Read');
  const canReadTechnicalPermissions = useResourcePermission('TechnicalPermission.Read');
  const availableTabs: Record<OrgTreeDetailTab, boolean> = {
    persons: canReadPersons, positions: canReadPositions, laborRoles: canReadLaborRoles, accounts: canReadAccounts,
    roles: canReadTechnicalRoles || canReadTechnicalPermissions, tribes: canReadPersons,
  };
  const activeTab = availableTabs[requestedTab] ? requestedTab
    : (Object.keys(availableTabs) as OrgTreeDetailTab[]).find(tab => availableTabs[tab]);
  const scopedIncludeDescendants = node?.sourceType === 'organizationUnit' ? includeDescendants : true;
  const scopedNodeKey = node ? (scopedIncludeDescendants ? node.key : `${node.key}:direct`) : null;
  const { selectedRoleType, selectRoleType } = useOrgTreeRoleTypeNavigation();
  const roleType = canReadTechnicalRoles && canReadTechnicalPermissions
    ? selectedRoleType : canReadTechnicalRoles ? 'technical' : 'permissions';
  const [positionTableCount, setPositionTableCount] = useState<{ nodeKey: string; total: number } | null>(null);
  const [laborRoleTableCount, setLaborRoleTableCount] = useState<{ nodeKey: string; total: number } | null>(null);
  const [technicalRoleTableCount, setTechnicalRoleTableCount] = useState<{ nodeKey: string; total: number } | null>(null);
  const [permissionTableCount, setPermissionTableCount] = useState<{ nodeKey: string; total: number } | null>(null);
  const [agileTableCount, setAgileTableCount] = useState<{ nodeKey: string; total: number } | null>(null);
  const [accountTableCount, setAccountTableCount] = useState<{ nodeKey: string; total: number } | null>(null);
  const [personTableCount, setPersonTableCount] = useState<{ nodeKey: string; total: number } | null>(null);

  const {
    data: counts,
    isLoading,
    isError,
    error,
    refetch,
  } = useOrgTreeCatalogCountsQuery(
    !activeTab || activeTab === 'persons' || activeTab === 'accounts' ? null : node,
    scopedIncludeDescendants,
    [canReadPersons, canReadAccounts, canReadPositions, canReadLaborRoles, canReadTechnicalRoles, canReadTechnicalPermissions],
  );

  const personsCount = personTableCount?.nodeKey === scopedNodeKey
    ? personTableCount?.total
    : counts?.persons;
  const accountsCount = accountTableCount?.nodeKey === scopedNodeKey
    ? accountTableCount?.total : counts?.accounts;
  const positionsCount = positionTableCount?.nodeKey === scopedNodeKey ? positionTableCount?.total : counts?.positions;
  const laborRolesCount = laborRoleTableCount?.nodeKey === scopedNodeKey ? laborRoleTableCount?.total : counts?.laborRoles;
  const technicalRolesCount = canReadTechnicalRoles
    ? (technicalRoleTableCount?.nodeKey === scopedNodeKey ? technicalRoleTableCount?.total : counts?.roles) : undefined;
  const permissionsCount = canReadTechnicalPermissions
    ? (permissionTableCount?.nodeKey === scopedNodeKey ? permissionTableCount?.total : counts?.permissions) : undefined;
  const rolesTotalCount = (technicalRolesCount ?? 0) + (permissionsCount ?? 0);
  const tribesCount = agileTableCount?.nodeKey === scopedNodeKey ? agileTableCount?.total : counts?.tribes;

  const roleFilterGroup: PillFilterGroup = useMemo(
    () => ({
      id: 'role-type-filter',
      value: roleType,
      onChange: selectRoleType,
      options: [
        ...(canReadTechnicalRoles
          ? [{ label: technicalRolesCount === undefined ? 'Roles técnicos' : `Roles técnicos (${technicalRolesCount})`, value: 'technical' }] : []),
        ...(canReadTechnicalPermissions
          ? [{ label: permissionsCount === undefined ? 'Permisos técnicos' : `Permisos técnicos (${permissionsCount})`, value: 'permissions' }] : []),
      ],
    }),
    [roleType, selectRoleType, technicalRolesCount, permissionsCount, canReadTechnicalRoles, canReadTechnicalPermissions]
  );

  if (!node) {
    return (
      <div className="flex flex-col items-center justify-center h-full p-8 text-center text-secondary-color">
        <Network className="w-12 h-12 stroke-1 mb-3 opacity-30 text-secondary-color" />
        <h4 className="text-sm font-semibold text-primary-color">Ningún nodo seleccionado</h4>
        <p className="text-xs text-secondary-color mt-1 max-w-xs">
          Seleccioná una empresa o unidad organizativa en el árbol para explorar su información, personas y accesos.
        </p>
      </div>
    );
  }

  const nodeName = node.name;
  const nodeCode = node.code;
  const nodeType = node.type;

  return (
    <div className="flex flex-col h-full w-full overflow-hidden p-0">
      {/* Header del nodo */}
      <div className="px-4 py-4 shrink-0">
        <PageHeader
          BorderBottom={false}
          className="px-0"
          padding="p-0"
          title={<div className='font-semibold text-primary-color'
            style={{
              fontSize: 'clamp(1.2rem, 2vw, 1.6rem)',
              lineHeight: 1.1,
              letterSpacing: '-0.03em',
            }}
          >{nodeName}</div>}
          description={<div className='text-sm font-normal text-secondary-color'>
            {nodeCode ? `${nodeCode} • ${nodeType}` : nodeType}
            {activeTab === 'persons' && (node.sourceType === 'company'
              ? ' · Personas con asignaciones vigentes en las unidades de la empresa'
              : scopedIncludeDescendants
                ? ' · Personas con asignaciones vigentes en esta unidad y sus descendientes'
                : ' · Personas con asignaciones vigentes sólo en esta unidad')}
          </div>}
          actions={node.sourceType === 'organizationUnit' ? (
            <Switch size="sm" label="Incluir unidades descendientes" labelPosition="left"
              checked={scopedIncludeDescendants} onCheckedChange={selectDescendants} />
          ) : undefined}
        /*  icon={
           <IconBadge
             icon={<Network size={20} />}
              textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
               bgColor="bg-[#e4eafd]"
             className="rounded-lg shrink-0"
           />
         } */
        />
      </div>

      <div className="shrink-0 px-4 pb-3">
        <OperationalAlerts
          governedOperations={node.governedOperations ?? []}
          pendingOperations={node.pendingOperations}
        />
      </div>

      {/* Manejo visible de errores HTTP */}
      {
        isError && (
          <div className="m-4 p-4 rounded-xl border border-destructive/30 bg-destructive/5 flex items-start gap-3">
            <AlertCircle className="w-5 h-5 text-destructive shrink-0 mt-0.5" />
            <div className="flex-1 min-w-0">
              <h4 className="text-xs font-semibold text-destructive">
                Error al consultar el detalle de la unidad organizativa
              </h4>
              <p className="text-xs text-secondary-color mt-0.5">
                {error instanceof Error ? error.message : 'No se pudo obtener la información desde el servidor.'}
              </p>
              <div className="mt-2.5">
                <Button
                  variant="outline"
                  size="sm"
                  className="text-xs h-7"
                  onClick={() => void refetch()}
                >
                  <RefreshCw size={12} className="mr-1.5" />
                  Reintentar
                </Button>
              </div>
            </div>
          </div>
        )
      }

      {/* Tabs y contenido */}
      {!activeTab && <p className="px-4 text-sm text-secondary-color">No tenés permisos para consultar los catálogos de este nodo.</p>}
      {
        activeTab && !isError && (
          <div className="flex-1 min-h-0 flex flex-col overflow-hidden">
            <Tabs<OrgTreeDetailTab>
              value={activeTab}
              onValueChange={selectTab}
              headerClassName="mb-0"
              className="px-0 pt-0 shrink-0 mb-0"
              contentClassName="flex-1 min-h-0 flex flex-col overflow-hidden"
            >
              <Tab
                name="persons"
                hidden={!canReadPersons}
                label={personsCount ? `Personas (${personsCount})` : 'Personas'}
              >
                <OrgTreeTabContainer>
                  <OrgTreePersonsTable
                    key={scopedNodeKey}
                    node={node}
                    includeDescendants={scopedIncludeDescendants}
                    onTotalChange={setPersonTableCount}
                  />
                </OrgTreeTabContainer>
              </Tab>

              <Tab
                name="accounts"
                hidden={!canReadAccounts}
                label={accountsCount ? `Cuentas (${accountsCount})` : 'Cuentas'}
                loading={activeTab === 'accounts' && isLoading}
              >
                <OrgTreeTabContainer>
                  <OrgTreeAccountsTable key={scopedNodeKey} node={node} includeDescendants={scopedIncludeDescendants} onTotalChange={setAccountTableCount} />
                </OrgTreeTabContainer>
              </Tab>

              <Tab
                name="positions"
                hidden={!canReadPositions}
                label={positionsCount ? `Posiciones (${positionsCount})` : 'Posiciones'}
                loading={activeTab === 'positions' && isLoading}
              >
                <OrgTreeTabContainer>
                  <OrgTreePositionsTable key={`${scopedNodeKey}:positions`} node={node} includeDescendants={scopedIncludeDescendants} onTotalChange={setPositionTableCount} />
                </OrgTreeTabContainer>
              </Tab>

              <Tab
                name="laborRoles"
                hidden={!canReadLaborRoles}
                label={laborRolesCount ? `Roles laborales (${laborRolesCount})` : 'Roles laborales'}
                loading={activeTab === 'laborRoles' && isLoading}
              >
                <OrgTreeTabContainer>
                  <OrgTreeLaborRolesTable key={`${scopedNodeKey}:laborRoles`} node={node} includeDescendants={scopedIncludeDescendants} onTotalChange={setLaborRoleTableCount} />
                </OrgTreeTabContainer>
              </Tab>

              <Tab
                name="roles"
                hidden={!availableTabs.roles}
                label={rolesTotalCount ? `Roles y Permisos (${rolesTotalCount})` : 'Roles y Permisos'}
                loading={activeTab === 'roles' && isLoading}
              >
                <OrgTreeTabContainer className="pt-0">
                  <div className="px-0 pt-3 pb-3 border-b border-soft shrink-0">
                    <PillGroup groups={roleFilterGroup} />
                  </div>
                  <div className="flex-1 min-h-0 flex flex-col">
                    {roleType === 'technical' && canReadTechnicalRoles && (
                      <OrgTreeTechnicalAccessTable key={`${scopedNodeKey}:technicalRoles`} node={node} includeDescendants={scopedIncludeDescendants} isRole onTotalChange={setTechnicalRoleTableCount} />
                    )}
                    {roleType === 'permissions' && canReadTechnicalPermissions && (
                      <OrgTreeTechnicalAccessTable key={`${scopedNodeKey}:permissions`} node={node} includeDescendants={scopedIncludeDescendants} isRole={false} onTotalChange={setPermissionTableCount} />
                    )}
                  </div>
                </OrgTreeTabContainer>
              </Tab>

              <Tab
                name="tribes"
                hidden={!availableTabs.tribes}
                label={tribesCount ? `Agile (${tribesCount})` : 'Agile'}
                loading={activeTab === 'tribes' && isLoading}
              >
                <OrgTreeTabContainer>
                  <OrgTreeAgileAssignmentsTable key={`${scopedNodeKey}:tribes`} node={node} includeDescendants={scopedIncludeDescendants} onTotalChange={setAgileTableCount} />
                </OrgTreeTabContainer>
              </Tab>
            </Tabs>
          </div>
        )
      }
    </div>
  );
}
