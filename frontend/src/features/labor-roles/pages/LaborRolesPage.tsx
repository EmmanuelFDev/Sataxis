import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { useState } from 'react';
import { ModelActionReasonModal } from '@/shared/governed-operations/ModelActionReasonModal';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { useCatalogModalNavigation } from '@/shared/hooks/useCatalogModalNavigation';
import { Shield } from 'lucide-react';
import type { LaborRoleListItem } from '../domain/laborRoleTypes';
import { useLaborRoleDelete } from '../hooks/useLaborRoleDelete';
import { useLaborRoleStatusMutation } from '../hooks/useLaborRoleStatusMutation';
import { useLaborRolesQuery } from '../hooks/useLaborRolesQuery';
import { LaborRolesTable } from '../components/LaborRolesTable';
import { LaborRoleCreate } from '../components/LaborRoleCreate';
import { LaborRoleEdit } from '../components/LaborRoleEdit';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { laborRoleListColumns } from '@/features/reports-catalog/report-columns/formalOrganizationListColumns';
import { canChangeCatalogStatus, useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useResourcePermission } from '@/features/auth/AuthContext';

export function LaborRolesPage({ pageSize = 10 }: { pageSize?: number } = {}) {
  const permissions = useCatalogPermissions('LaborRole');
  const canEditComposition = useResourcePermission('LaborRole.ChangeTechnicalComposition');
  if (!permissions.read) {
    return <PageContainer><p role="status">No tenés permiso para consultar roles laborales.</p></PageContainer>;
  }
  return <LaborRolesCatalog pageSize={pageSize} permissions={permissions} canEditComposition={canEditComposition} />;
}

function LaborRolesCatalog({ pageSize, permissions, canEditComposition }: {
  pageSize: number;
  permissions: ReturnType<typeof useCatalogPermissions>;
  canEditComposition: boolean;
}) {
  const canEdit = permissions.update || canEditComposition;
  const [statusItem, setStatusItem] = useState<LaborRoleListItem | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<{ item: LaborRoleListItem; fromDetail: boolean } | null>(null);
  const modalManager = useModalManager<LaborRoleListItem>();
  const laborRolesQuery = useLaborRolesQuery({ initialPageSize: pageSize });
  const statusMutation = useLaborRoleStatusMutation();
  const deletePolicy = useActionExecutionPolicy({
    entityType: 'LaborRole',
    operationType: 'Delete',
  });

  const {
    selectEntity: selectLaborRole,
    clearSelection: clearLaborRoleSelection,
    manager: navigationManager,
    setEditing: handleEditingChange,
  } = useCatalogModalNavigation('laborRoleId', modalManager, canEdit);

  const deletion = useLaborRoleDelete({
    mode: deletePolicy.mode,
  });

  return (
    <PageContainer>
      <LaborRolesTable listQuery={laborRolesQuery} actions={{
        onView: row => selectLaborRole(String(row.id), 'view'),
        onEdit: canEdit ? row => selectLaborRole(String(row.id), 'edit') : undefined,
        onToggleStatus: row => setStatusItem(row),
        canToggleStatus: row => canChangeCatalogStatus(row, permissions),
        onDelete: permissions.delete ? row => setDeleteTarget({ item: row, fromDetail: false }) : undefined,
        statusPendingId: statusMutation.pendingId, deletePendingId: deletion.pendingId,
        deleteReady: deletePolicy.isReady,
      }} manager={navigationManager} onSelect={item => {
        if (item) selectLaborRole(String(item.id), 'view');
        else clearLaborRoleSelection();
      }}
        pageHeader={
          <PageHeader
            title="Roles laborales"
            description="Administración de roles laborales, criticidad y composición técnica de roles y permisos."
            icon={
              <UserCardIconBadge
                icon={<Shield size={20} />}
                textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
        }
        breadcrumbActionsSlot={
          <CatalogReportExportAction
            reportCode="LIST_LABOR_ROLES"
            title="Listado de Roles laborales"
            columns={laborRoleListColumns}
            total={laborRolesQuery.total}
            loading={laborRolesQuery.loading}
            filters={laborRolesQuery.reportContext}
          />
        }
        canCreate={permissions.create}
        createSlot={permissions.create || modalManager.isCreating ? (
          <LaborRoleCreate
            onCancel={() => void modalManager.closeModal()}
            onCreated={() => void modalManager.closeModal()}
          />
        ) : undefined}
        editSlot={(item) => {
          const effectiveId = modalManager.selectedId ?? item?.id;
          if (!effectiveId) return null;
          return (
            <LaborRoleEdit
              key={effectiveId}
              id={effectiveId}
              isEditing={modalManager.isEditing}
              onIsEditingChange={handleEditingChange}
              onDelete={permissions.delete && deletePolicy.isReady
                ? () => { if (item) setDeleteTarget({ item, fromDetail: true }); }
                : undefined}
            />
          );
        }}
      />
      {statusItem && <ModelActionReasonModal item={statusItem} entityType="LaborRole" entityLabel="rol laboral"
        onClose={() => setStatusItem(null)} onSave={statusMutation.handleToggle} />}
      {deleteTarget && <ModelActionReasonModal item={deleteTarget.item} entityType="LaborRole" entityLabel="rol laboral" action="Delete"
        onClose={() => setDeleteTarget(null)} onSave={deletion.handleDelete} onSuccess={() => {
          if (deleteTarget.fromDetail) { void modalManager.closeModal(true); clearLaborRoleSelection(); }
        }} />}
    </PageContainer>
  );
}
