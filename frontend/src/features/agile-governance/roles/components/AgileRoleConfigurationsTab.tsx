import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { useMemo, useState } from 'react';
import { AppWindow, ExternalLink, MoreHorizontal, Pencil, Plus, Trash2 } from 'lucide-react';
import { useNavigate } from 'react-router-dom';
import { useAgileConfigurationPermissions } from '../../shared/hooks/useAgileConfigurationPermissions';
import { Button } from '@/components/ui/button';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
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
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useNestedModalNavigation } from '@/shared/hooks/useNestedModalNavigation';
import { AgileRoleConfigurationCreateModal } from '../../role-configurations/components/AgileRoleConfigurationCreateModal';
import { AgileRoleConfigurationDetailsModal } from '../../role-configurations/components/AgileRoleConfigurationDetailsModal';
import { AgileRoleConfigurationEditModal } from '../../role-configurations/components/AgileRoleConfigurationEditModal';
import type { AgileRoleConfigurationSummary } from '../../role-configurations/domain/agileRoleConfiguration.types';
import { filterAgileRoleStructureConfigurations } from '../../role-configurations/domain/agileRoleConfiguration.filters';
import { useAgileRoleConfigurationDelete } from '../../role-configurations/hooks/useAgileRoleConfigurationDelete';
import type { AgileEntityReference } from '../../shared/domain/agileCommon.types';
import type { AgileStructureKind } from '../../shared/domain/agileStructureKind';
import { useRoleConfigurationsQuery } from '../hooks/useRoleConfigurationsQuery';
import {
  entityListNavigation,
  entityNavigationTarget,
  type EntityListNavigationKind,
} from '@/shared/navigation/entityListNavigation';

const NAVIGATION_KIND_BY_STRUCTURE: Record<AgileStructureKind, EntityListNavigationKind> = {
  Tribe: 'tribe',
  Squad: 'squad',
  Chapter: 'chapter',
  Guild: 'guild',
};

export function AgileRoleConfigurationsTab({
  role,
  canManage,
}: {
  role: AgileEntityReference;
  canManage: boolean;
}) {
  const navigate = useNavigate();
  const permissions = useAgileConfigurationPermissions();
  const canEditRelation = permissions.update || permissions.activate || permissions.deactivate;
  const query = useRoleConfigurationsQuery(role.id, 200);
  const deletion = useAgileRoleConfigurationDelete();
  const [createOpen, setCreateOpen] = useState(false);
  const relationModal = useNestedModalNavigation<AgileRoleConfigurationSummary>(
    `agile-role-configuration:${String(role.id)}`,
  );
  const visibleItems = useMemo(
    () => filterAgileRoleStructureConfigurations(query.items, query.search),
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
    const formatCompactDate = (value: string) => formatUtcInSystemTimeZone(value, zone).split(',')[0] ?? value;
    const roleCount = item.technicalRoleCount;
    const permissionCount = item.technicalPermissionCount;
    const accessParts = [
      roleCount > 0 ? `${roleCount} ${roleCount === 1 ? 'rol técnico' : 'roles técnicos'}` : null,
      permissionCount > 0 ? `${permissionCount} ${permissionCount === 1 ? 'permiso técnico' : 'permisos técnicos'}` : null,
    ].filter(Boolean);
    const peopleSummary = item.assignedPeople === 0
      ? 'Sin identidades'
      : `${item.assignedPeople} ${item.assignedPeople === 1 ? 'identidad' : 'identidades'}`;
    const validitySummary = item.validFrom && item.validTo
      ? `${formatCompactDate(item.validFrom)} – ${formatCompactDate(item.validTo)}`
      : item.validFrom
        ? `Desde ${formatCompactDate(item.validFrom)}`
        : item.validTo
          ? `Hasta ${formatCompactDate(item.validTo)}`
          : 'Permanente';
    const secondaryText = [
      item.structureType,
      accessParts.length > 0 ? accessParts.join(' · ') : 'Sin accesos técnicos',
      peopleSummary,
      validitySummary,
    ].join(' · ');
    const viewActions: SelectionActionOption[] = [
      {
        id: `navigate-structure-${item.structureId}`,
        label: `Ver ${item.structureType}`,
        icon: <ExternalLink className="size-4" />,
        minSelections: 0,
        onClick: () => {
          const destination = entityListNavigation(entityNavigationTarget(
            NAVIGATION_KIND_BY_STRUCTURE[item.structureType],
            item.structureId,
          ));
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
          name: item.structureName,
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
        title="Relaciones registradas"
        subtitle="Configuración técnica por relación"
        isBusy={query.isFetching || deletion.pendingId !== null}
        headerRight={permissions.create && (
          <div className="flex items-center gap-2">
            <Button
              type="button"
              variant="ghost"
              size="xs"
              className="shrink-0 gap-1.5 px-3"
              disabled={!canManage}
              title={canManage ? 'Agregar a estructura' : 'Active la edición del Rol Agile para agregar a una estructura'}
              onClick={() => setCreateOpen(true)}
            >
              <Plus size={15} />
              <span>Agregar a estructura</span>
            </Button>
          </div>
        )}
        controls={(
          <SelectorSearchInput
            value={query.search}
            onChange={query.setSearch}
            onClear={() => query.setSearch('')}
            placeholder="Buscar por estructura..."
          />
        )}
      >
        <Tabs<TemporalRelationBucket>
          defaultValue="current"
          ariaLabel="Relaciones por vigencia"
          className="flex min-h-0 flex-1 flex-col"
          headerClassName="mb-2 mx-[-0.8rem] px-0 shrink-0"
          contentClassName="flex min-h-0 flex-1 flex-col overflow-hidden mt-[-5px]"
          tabClassName="px-0"
        >
          <Tab name="current" label="Vigentes">
            <ItemListOrEmpty
              label="Relaciones vigentes"
              items={partitioned.current}
              getItemKey={item => String(item.id)}
              renderItem={renderItem}
              estimateSize={52}
              minHeight="auto"
              maxHeight="auto"
              isLoading={query.isLoading}
              loadingMessage="Cargando configuraciones..."
              emptyMessage={isSearching
                ? 'No hay relaciones vigentes que coincidan con la búsqueda.'
                : 'Este Rol Agile todavía no tiene relaciones vigentes.'}
            />
          </Tab>
          <Tab name="scheduled" label="Programados">
            <ItemListOrEmpty
              label="Relaciones programadas"
              items={partitioned.scheduled}
              getItemKey={item => String(item.id)}
              renderItem={renderItem}
              estimateSize={52}
              minHeight="auto"
              maxHeight="auto"
              isLoading={query.isLoading}
              loadingMessage="Cargando configuraciones..."
              emptyMessage={isSearching
                ? 'No hay relaciones programadas que coincidan con la búsqueda.'
                : 'Este Rol Agile no tiene relaciones programadas.'}
            />
          </Tab>
          <Tab name="history" label="Historial">
            <ItemListOrEmpty
              label="Historial de relaciones"
              items={partitioned.history}
              getItemKey={item => String(item.id)}
              renderItem={renderItem}
              estimateSize={52}
              minHeight="auto"
              maxHeight="auto"
              isLoading={query.isLoading}
              loadingMessage="Cargando configuraciones..."
              emptyMessage={isSearching
                ? 'No hay relaciones históricas que coincidan con la búsqueda.'
                : 'Este Rol Agile no tiene relaciones históricas.'}
            />
          </Tab>
        </Tabs>
      </AssignmentSectionLayout>

      {createOpen && (
        <AgileRoleConfigurationCreateModal
          open
          role={role}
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
