import { requestTechnicalRoleModel } from '@/features/functional-access/technicalRoleModelApi';
import { TechnicalAccessTable } from '../components/TechnicalAccessTable';
import { type TechnicalAccessTableItem } from '@/features/catalog/technicalAccessTableTypes';
import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import { Fragment, useEffect, useMemo } from 'react';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import {
  technicalPermissionListColumns,
  technicalRoleListColumns,
} from '@/features/reports-catalog/report-columns/technicalAccessListColumns';
import { Shield, ShieldCheck } from 'lucide-react';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { FunctionalAccessDetailPane } from '../components/FunctionalAccessDetailPane';
import { useFunctionalAccessCatalog } from '../hooks/useFunctionalAccessCatalog';
import { useTechnicalAccessDelete } from '../hooks/useTechnicalAccessDelete';
import { useFunctionalAccessModalManager } from '../hooks/useFunctionalAccessModalManager';
import type {
  Props,
  TechnicalPermissionModel,
} from '../functionalAccessTypes';
import type { EnterpriseLookupItem } from '@/features/catalog/EnterpriseLookupPicker';
import type { FunctionalAccessDraftSession } from '../functionalAccessDraftSession';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';
import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { isActiveConfiguredStatus } from '@/shared/status/configuredStatus';

interface CatalogProps extends Props {
  definition?: {
    id?: string;
    application: EnterpriseLookupItem;
    onClose: () => void;
    onSaved: () => Promise<void>;
    draftSession?: FunctionalAccessDraftSession;
  };
}

async function resolveTechnicalRoleItem(id: EntityId): Promise<TechnicalAccessTableItem> {
  const model = await requestTechnicalRoleModel(
    `/api/technicalaccessmodels/technicalroles/${id}`,
  );
  return {
    ...model,
    kind: 'Role',
    governedOperations: model.governedOperations ?? [],
    modelChangeTaskId: model.modelChangeTaskId ?? null,
  };
}

async function resolveTechnicalPermissionItem(id: EntityId): Promise<TechnicalAccessTableItem> {
  const model = await api.raw<TechnicalPermissionModel>(
    `/api/technicalaccessmodels/technicalpermissions/${id}`,
  );
  return {
    ...model,
    kind: 'Permission',
    governedOperations: model.governedOperations ?? [],
    modelChangeTaskId: model.modelChangeTaskId ?? null,
  };
}

export function FunctionalAccessCatalogPage({ initialView = 'technicalroles', definition, pageSize = DEFAULT_PAGE_SIZE }: CatalogProps) {
  const resource = initialView === 'technicalpermissions' ? 'TechnicalPermission' : 'TechnicalRole';
  const permissions = useCatalogPermissions(resource);
  if (!permissions.read) return <PageContainer><p role="status">No tenés permiso para consultar este catálogo.</p></PageContainer>;
  return <FunctionalAccessCatalogView key={`${initialView}:${definition?.id ?? ''}`} initialView={initialView} definition={definition}
    pageSize={pageSize} permissions={permissions} />;
}

function FunctionalAccessCatalogView({ initialView = 'technicalroles', definition, pageSize = DEFAULT_PAGE_SIZE, permissions }:
  CatalogProps & { permissions: ReturnType<typeof useCatalogPermissions> }) {
  const resource = initialView === 'technicalpermissions' ? 'TechnicalPermission' : 'TechnicalRole';
  const canCompose = useResourcePermission('TechnicalRole.ChangeTechnicalComposition');
  const canConfigure = useResourcePermission(`${resource}.ConfigureOperations`);
  const canEdit = permissions.update || resource === 'TechnicalRole' && canCompose;
  const navigationKey = initialView === 'technicalpermissions'
    ? 'technicalPermissionId'
    : 'technicalRoleId';
  const { manager } = useFunctionalAccessModalManager<TechnicalAccessTableItem>(navigationKey, {
    navigationEnabled: !definition,
    initialContent: definition ? (definition.id ? (canEdit ? 'edit' : 'view') : (permissions.create ? 'create' : 'none')) : 'none',
    canEdit,
    canCreate: permissions.create,
    initialId: definition?.id,
    onClose: definition?.onClose,
    resolveItem: navigationKey === 'technicalRoleId'
      ? resolveTechnicalRoleItem
      : resolveTechnicalPermissionItem,
  });
  const access = useFunctionalAccessCatalog(initialView, {
    isEditing: manager.isEditing,
    onIsEditingChange: manager.setIsEditing,
    catalogEnabled: !definition,
    initialPageSize: pageSize,
    onSaved: definition?.onSaved,
    draftSession: definition?.draftSession,
  });
  const isRole = access.kind === 'technicalRole';
  useEffect(() => {
    if (access.definitionItem && access.definitionItem.id === manager.selectedId)
      manager.setSelectedItem(access.definitionItem);
  }, [access.definitionItem, manager.selectedId, manager.setSelectedItem]);
  const title = isRole ? 'Roles Técnicos' : 'Permisos Técnicos';
  const deletion = useTechnicalAccessDelete(isRole ? 'technicalroles' : 'technicalpermissions', () => {
    void manager.closeModalReplacing(true);
  });
  useEffect(() => {
    if (manager.isCreating) access.createNew(definition?.application);
    else if (manager.selectedId) void access.open({ id: manager.selectedId });
    else access.clearSelection();
  }, [manager.selectedId, manager.isCreating]);

  const reportContext = useMemo<Readonly<Record<string, string>>>(() => ({
    search: access.search.trim(),
    status: access.statusFilter === 'All' ? '' : access.statusFilter,
    sortBy: access.sort?.field ?? 'name',
    sortDir: access.sort?.direction ?? 'asc',
  }), [access.search, access.sort?.direction, access.sort?.field, access.statusFilter]);

  const Container = definition ? Fragment : PageContainer;
  return (
    <Container>
      <TechnicalAccessTable
        detailOnly={Boolean(definition)}
        enableItemNavigation={!definition}
        breadcrumbActionsSlot={!definition ? (
          <CatalogReportExportAction
            reportCode={isRole ? 'LIST_TECHNICAL_ROLES' : 'LIST_TECHNICAL_PERMISSIONS'}
            title={isRole ? 'Listado de Roles técnicos' : 'Listado de Permisos técnicos'}
            columns={isRole ? technicalRoleListColumns : technicalPermissionListColumns}
            total={access.catalog.total}
            loading={access.catalogLoading}
            filters={reportContext}
          />
        ) : undefined}
        pageHeader={
          <PageHeader
            title={title}
            description={
              isRole
                ? 'Definición, composición y operaciones de los Roles Técnicos.'
                : 'Definición de accesos y operaciones de los Permisos Técnicos.'
            }
            icon={
              <IconBadge icon={isRole ? <Shield size={20} /> : <ShieldCheck size={20} />}
                textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]"
                className="rounded-lg shrink-0" />
            }

          />
        }
        table={access}
        isRole={isRole}
        manager={manager}
        actions={{
          onView: row => manager.openView(row), onEdit: canEdit ? row => manager.openEdit(row) : undefined,
          onToggleStatus: access.toggleStatus,
          canToggleStatus: row => isActiveConfiguredStatus(row.status) ? permissions.deactivate : permissions.activate,
          onDelete: permissions.delete ? deletion.handleDelete : undefined,
          busy: Boolean(access.statusChangingId || deletion.pendingId || access.saving),
          isBlocked: row => access.selectedId === row.id && access.definitionBlocked
        }}
        canCreate={permissions.create}
        createSlot={permissions.create || manager.isCreating ? <FunctionalAccessDetailPane controller={access} creating canEdit={permissions.create}
          canEditProfile canConfigureOperations={canConfigure} canChangeComposition={canCompose}
          canChangeStatus onClose={() => void manager.closeModal(true)} /> : undefined}
        editSlot={(item) => (
          <FunctionalAccessDetailPane
            key={item.id}
            controller={access}
            item={item}
            canEdit={canEdit} canEditProfile={permissions.update}
            canConfigureOperations={canConfigure && permissions.update} canChangeComposition={canCompose}
            canChangeStatus={isActiveConfiguredStatus(item.status) ? permissions.deactivate : permissions.activate}
            onClose={() => void manager.closeModal(true)}
            onDelete={definition?.draftSession || !permissions.delete ? undefined : () => void deletion.handleDelete(item)}
          />
        )}
      />
    </Container>
  );
}
