import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { useCatalogModalNavigation } from '@/shared/hooks/useCatalogModalNavigation';
import { BriefcaseBusiness } from 'lucide-react';
import { useState } from 'react';
import { ModelActionReasonModal } from '@/shared/governed-operations/ModelActionReasonModal';
import type { PositionDetail, PositionListItem } from '../domain/types/positionTypes';
import { usePositionDelete } from '../hooks/usePositionDelete';
import { usePositionStatusMutation } from '../hooks/usePositionStatusMutation';
import { usePositionsQuery } from '../hooks/usePositionsQuery';
import { PositionsTable } from '../components/PositionsTable';
import { PositionCreate, PositionEdit } from '../components';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { positionListColumns } from '@/features/reports-catalog/report-columns/formalOrganizationListColumns';
import { usePositionPermissions } from '../domain/positionPermissions';

export function PositionsPage({ pageSize = 10 }: { pageSize?: number } = {}) {
  const permissions = usePositionPermissions();
  if (!permissions.read)
    return <PageContainer><p role="status">No tenés permiso para consultar Posiciones.</p></PageContainer>;
  return <PositionsCatalog pageSize={pageSize} permissions={permissions} />;
}

function PositionsCatalog({ pageSize, permissions }: { pageSize: number; permissions: ReturnType<typeof usePositionPermissions> }) {
  const modalManager = useModalManager<PositionListItem>();
  const positionsQuery = usePositionsQuery({ initialPageSize: pageSize });
  const statusMutation = usePositionStatusMutation();
  const [statusItem, setStatusItem] = useState<PositionDetail | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<{ item: PositionListItem; fromDetail: boolean } | null>(null);

  const {
    selectEntity: selectPosition,
    clearSelection: clearPositionSelection,
    manager: navigationManager,
    setEditing: handleEditingChange,
  } = useCatalogModalNavigation('positionId', modalManager, permissions.edit);

  const deletePolicy = useActionExecutionPolicy({
    entityType: 'Position',
    operationType: 'Delete',
  });

  const deletion = usePositionDelete({ mode: deletePolicy.mode });

  return (
    <PageContainer>
      <PositionsTable listQuery={positionsQuery} actions={{
        onView: row => selectPosition(String(row.id), 'view'),
        onEdit: permissions.edit
          ? row => selectPosition(String(row.id), 'edit') : undefined,
        onToggleStatus: permissions.activate || permissions.deactivate
          ? async row => {
            if (row.status === 'Active' ? !permissions.deactivate : !permissions.activate) return;
            const current = await statusMutation.prepare(row);
            if (current) setStatusItem(current);
          } : undefined,
        canToggleStatus: row => row.status === 'Active' ? permissions.deactivate : permissions.activate,
        onDelete: permissions.delete ? row => setDeleteTarget({ item: row, fromDetail: false }) : undefined,
        statusPendingId: statusMutation.pendingId, deletePendingId: deletion.pendingId,
        deleteReady: deletePolicy.isReady,
      }} manager={navigationManager} onSelect={item => {
        if (item) selectPosition(String(item.id), 'view');
        else clearPositionSelection();
      }}
        pageHeader={
          <PageHeader
            title="Posiciones"
            description="Administración de cargos, criticidad y composición de roles laborales."
            icon={
              <UserCardIconBadge
                icon={<BriefcaseBusiness size={20} />}
                textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
        }
        breadcrumbActionsSlot={
          <CatalogReportExportAction
            reportCode="LIST_POSITIONS"
            title="Listado de Posiciones laborales"
            columns={positionListColumns}
            total={positionsQuery.total}
            loading={positionsQuery.loading}
            filters={positionsQuery.reportContext}
          />
        }
        canCreate={permissions.create}
        createSlot={permissions.create || modalManager.isCreating ? (
          <PositionCreate
            onCancel={() => void modalManager.closeModal()}
            onCreated={() => void modalManager.closeModal()}
          />
        ) : undefined}
        editSlot={(item) => {
          const targetId = modalManager.selectedId ?? item?.id;
          return (
            <PositionEdit
              key={targetId}
              id={targetId}
              isEditing={modalManager.isEditing}
              onIsEditingChange={handleEditingChange}
              onDelete={permissions.delete && deletePolicy.isReady
                ? () => setDeleteTarget({ item, fromDetail: true })
                : undefined}
            />
          );
        }}
      />
      {statusItem && (statusItem.status === 'Active' ? permissions.deactivate : permissions.activate) && <ModelActionReasonModal item={statusItem} entityType="Position" entityLabel="posición laboral" entityArticle="la"
        onClose={() => setStatusItem(null)} onSave={statusMutation.handleToggle} />}
      {deleteTarget && permissions.delete && <ModelActionReasonModal item={deleteTarget.item} entityType="Position" entityLabel="posición laboral" entityArticle="la" action="Delete"
        onClose={() => setDeleteTarget(null)} onSave={deletion.handleDelete} onSuccess={() => {
          if (deleteTarget.fromDetail) { void modalManager.closeModal(true); clearPositionSelection(); }
        }} />}
    </PageContainer>
  );
}
