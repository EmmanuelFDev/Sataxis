import { Button } from '@/components/ui/button';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useNestedModalNavigation } from '@/shared/hooks/useNestedModalNavigation';
import { entityListNavigation, entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import { ItemListOrEmpty } from '@/shared/ui/ItemListOrEmpty';
import { SelectorItemRow } from '@/shared/ui/ItemListSelector/SelectorItemRow';
import { SelectorSearchInput } from '@/shared/ui/ItemListSelector/SelectorSearchInput';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import {
  classifyAgileRoleConfigurationBucket,
  partitionTemporalRelations,
  type TemporalRelationBucket,
} from '@/shared/domain/temporalRelationBucket';
import type { SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';
import { AppWindow, ExternalLink, MoreHorizontal, Pencil, Plus, Trash2 } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useAgileConfigurationPermissions } from '../../shared/hooks/useAgileConfigurationPermissions';
import { filterStructureRoleConfigurations } from '../domain/agileRoleConfiguration.filters';
import type {
  AgileRoleConfigurationStructureReference,
  AgileRoleConfigurationSummary,
} from '../domain/agileRoleConfiguration.types';
import { useAgileRoleConfigurationDelete } from '../hooks/useAgileRoleConfigurationDelete';
import { useStructureRoleConfigurationsQuery } from '../hooks/useStructureRoleConfigurationsQuery';
import { AgileRoleConfigurationDetailsModal } from './AgileRoleConfigurationDetailsModal';
import { AgileRoleConfigurationEditModal } from './AgileRoleConfigurationEditModal';
import { AgileStructureRoleConfigurationCreateModal } from './AgileStructureRoleConfigurationCreateModal';

function formatCompactDate(value: string, zone: string): string {
  return formatUtcInSystemTimeZone(value, zone).split(',')[0] ?? value;
}

function formatConfigurationSubtitle(item: AgileRoleConfigurationSummary, zone: string): string {
  const roleCount = item.technicalRoleCount;
  const permissionCount = item.technicalPermissionCount;
  const accessSummary = [
    roleCount > 0 ? `${roleCount} ${roleCount === 1 ? 'rol técnico' : 'roles técnicos'}` : null,
    permissionCount > 0 ? `${permissionCount} ${permissionCount === 1 ? 'permiso técnico' : 'permisos técnicos'}` : null,
  ].filter(Boolean);

  const peopleSummary = item.assignedPeople === 0
    ? 'Sin identidades'
    : `${item.assignedPeople} ${item.assignedPeople === 1 ? 'identidad' : 'identidades'}`;

  const validitySummary = item.validFrom && item.validTo
    ? `${formatCompactDate(item.validFrom, zone)} – ${formatCompactDate(item.validTo, zone)}`
    : item.validFrom
      ? `Desde ${formatCompactDate(item.validFrom, zone)}`
      : item.validTo
        ? `Hasta ${formatCompactDate(item.validTo, zone)}`
        : 'Permanente';

  return [
    accessSummary.length > 0 ? accessSummary.join(' · ') : 'Sin accesos técnicos',
    peopleSummary,
    validitySummary,
  ].join(' · ');
}

export function AgileStructureRoleConfigurationsTab({
  structure,
  canManage,
}: {
  structure: AgileRoleConfigurationStructureReference;
  canManage: boolean;
}) {
  const navigate = useNavigate();
  const permissions = useAgileConfigurationPermissions();
  const canEditRelation = permissions.update || permissions.activate || permissions.deactivate;
  const query = useStructureRoleConfigurationsQuery(structure, 200);
  const deletion = useAgileRoleConfigurationDelete();
  const [createOpen, setCreateOpen] = useState(false);
  const relationModal = useNestedModalNavigation<AgileRoleConfigurationSummary>(
    `agile-structure-role-configuration:${structure.structureType}:${String(structure.id)}`,
  );
  const visibleItems = useMemo(
    () => filterStructureRoleConfigurations(query.items, query.search),
    [query.items, query.search],
  );
  const partitioned = useMemo(
    () => partitionTemporalRelations(visibleItems, item => classifyAgileRoleConfigurationBucket(item)),
    [visibleItems],
  );
  const isSearching = Boolean(query.search.trim());

  const zone = useDisplayTimeZone();
  const renderItem = (item: AgileRoleConfigurationSummary) => {
    const blocked = item.governedOperations.some(hasActiveGovernedOperationWork);
    const deleting = deletion.pendingId === item.id;
    const secondaryText = formatConfigurationSubtitle(item, zone);
    const viewActions: SelectionActionOption[] = [
      {
        id: `navigate-agile-role-${item.agileRoleId}`,
        label: 'Ver Rol Agile',
        icon: <ExternalLink className="size-4" />,
        minSelections: 0,
        onClick: () => {
          const destination = entityListNavigation(entityNavigationTarget('agileRole', item.agileRoleId));
          navigate(destination.to, { state: destination.state });
        },
      },
    ];

    const relationAction: SelectionActionOption = canManage && canEditRelation
      ? {
        id: `edit-${item.id}`,
        label: 'Editar',
        icon: <Pencil className="size-4" />,
        minSelections: 0,
        disabled: blocked || deleting,
        disabledTooltip: blocked
          ? 'La configuración tiene una operación gobernada pendiente.'
          : undefined,
        onClick: () => relationModal.openEdit(item),
      }
      : {
        id: `view-${item.id}`,
        label: 'Abrir',
        icon: <AppWindow className="size-4" />,
        minSelections: 0,
        onClick: () => relationModal.openView(item),
      };

    const mutationActions: SelectionActionOption[] = canManage && permissions.delete ? [
      {
        id: `remove-${item.id}`,
        label: 'Retirar',
        icon: <Trash2 className="size-4 text-rose-500" />,
        variant: 'danger' as const,
        minSelections: 0,
        disabled: blocked || deleting,
        disabledTooltip: blocked
          ? 'La configuración tiene una operación gobernada pendiente.'
          : undefined,
        onClick: () => { void deletion.handleDelete(item); },
      },
    ] : [];

    const actions = [...viewActions, relationAction, ...mutationActions];

    const statusIndicator = (
      <div className="flex shrink-0 items-center gap-2">
        {item.governedOperations[0]
          ? <GovernedOperationStatusCell operations={item.governedOperations} />
          : <StatusIndicatorPill value={item.status} minimal={false} hideWhenActive />}
      </div>
    );

    return (
      <SelectorItemRow
        key={item.id}
        item={{
          id: String(item.id),
          name: item.agileRoleName,
          secondaryText,
          statusIndicator,
          rowTone: blocked ? 'pending' : undefined,
        }}
        readOnly
        className={deleting ? 'opacity-60' : undefined}
        action={(
          <ActionContextMenu
            actions={actions}
            selectedCount={1}
            align="end"
            side="bottom"
            title="Acciones de la configuración"
            icon={<MoreHorizontal className="size-4 shrink-0" />}
          />
        )}
      />
    );
  };

  return (
    <>
      <AssignmentSectionLayout
        className="h-full min-h-0 flex-1 overflow-hidden"
        title="Roles Agile asignados"
        subtitle={`${structure.name} por Rol Agile`}
        isBusy={query.isFetching || deletion.pendingId !== null}
        headerRight={permissions.create && (
          <div className="flex items-center gap-2">
            <Button
              type="button"
              variant="ghost"
              size="xs"
              className="shrink-0 gap-1.5 px-3"
              disabled={!canManage}
              title={canManage ? 'Agregar Rol Agile' : 'Active la edición de la estructura para agregar un Rol Agile'}
              onClick={() => setCreateOpen(true)}
            >
              <Plus size={15} />
              <span>Agregar Rol Agile</span>
            </Button>
          </div>
        )}
        controls={(
          <SelectorSearchInput
            value={query.search}
            onChange={query.setSearch}
            onClear={() => query.setSearch('')}
            placeholder="Buscar por Rol Agile..."
          />
        )}
      >
        <Tabs<TemporalRelationBucket>
          defaultValue="current"
          ariaLabel="Roles Agile por vigencia"
          className="flex min-h-0 flex-1 flex-col"
          headerClassName="mb-2 mx-[-0.8rem] px-0 shrink-0"
          contentClassName="flex min-h-0 flex-1 flex-col overflow-hidden mt-[-5px]"
          tabClassName="px-0"
        >
          <Tab name="current" label="Vigentes">
            <ItemListOrEmpty
              label="Vigentes"
              items={partitioned.current}
              getItemKey={item => String(item.id)}
              renderItem={renderItem}
              estimateSize={52}
              minHeight="auto"
              maxHeight="auto"
              isLoading={query.isLoading}
              loadingMessage="Cargando configuraciones..."
              emptyMessage={isSearching
                ? 'No hay configuraciones vigentes que coincidan con la búsqueda.'
                : 'Esta estructura todavía no tiene Roles Agile vigentes.'}
            />
          </Tab>
          <Tab name="scheduled" label="Programados">
            <ItemListOrEmpty
              label="Programados"
              items={partitioned.scheduled}
              getItemKey={item => String(item.id)}
              renderItem={renderItem}
              estimateSize={52}
              minHeight="auto"
              maxHeight="auto"
              isLoading={query.isLoading}
              loadingMessage="Cargando configuraciones..."
              emptyMessage={isSearching
                ? 'No hay configuraciones programadas que coincidan con la búsqueda.'
                : 'No hay Roles Agile programados en esta estructura.'}
            />
          </Tab>
          <Tab name="history" label="Historial">
            <ItemListOrEmpty
              label="Historial"
              items={partitioned.history}
              getItemKey={item => String(item.id)}
              renderItem={renderItem}
              estimateSize={52}
              minHeight="auto"
              maxHeight="auto"
              isLoading={query.isLoading}
              loadingMessage="Cargando configuraciones..."
              emptyMessage={isSearching
                ? 'No hay configuraciones históricas que coincidan con la búsqueda.'
                : 'No hay Roles Agile históricos en esta estructura.'}
            />
          </Tab>
        </Tabs>
      </AssignmentSectionLayout>

      {createOpen && (
        <AgileStructureRoleConfigurationCreateModal
          open
          structure={structure}
          onClose={() => setCreateOpen(false)}
        />
      )}
      {relationModal.isEditing && relationModal.selectedItem && (
        <AgileRoleConfigurationEditModal
          open
          item={relationModal.selectedItem}
          onClose={relationModal.close}
        />
      )}
      {relationModal.isViewing && relationModal.selectedItem && (
        <AgileRoleConfigurationDetailsModal
          open
          item={relationModal.selectedItem}
          onClose={relationModal.close}
        />
      )}
    </>
  );
}
