import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { api } from '@/services/api';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { catalogApprovalMessage } from '@/shared/governed-operations/approvalPreview';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import {
  extractGovernedResultMetadata,
  useGovernedOperationToast,
} from '@/shared/governed-operations/GovernedOperationToastProvider';
import type { TechnicalAccessItem, TechnicalAccessKind } from '@/features/catalog/technicalAccessTypes';
import type { TechnicalRoleModel, TechnicalPermissionModel } from '../functionalAccessTypes';

export function useTechnicalAccessDelete(kind: TechnicalAccessKind, onDeleted: () => void) {
  const queryClient = useQueryClient();
  const { notifyError } = useToastNotification();
  const { trackOperation } = useGovernedOperationToast();
  const [pendingId, setPendingId] = useState<string | null>(null);
  const inProgress = useRef(false);
  const entityType = kind === 'technicalroles' ? 'TechnicalRole' : 'TechnicalPermission';
  const toastKind = kind === 'technicalroles' ? 'technicalRole' : 'technicalPermission';
  const policy = useActionExecutionPolicy({ entityType, operationType: 'Delete' });

  async function handleDelete(item: TechnicalAccessItem) {
    if (inProgress.current) return false;
    inProgress.current = true;
    try {
      if (!policy.isReady || !policy.operationReasonMode) return false;
      const message = await catalogApprovalMessage(Boolean(policy.requiredApprovalCount), entityType, item.id, 'Delete',
        `¿Querés eliminar "${item.name}"? La baja seguirá su política de gobierno. El registro seguirá vigente hasta que se aplique y no podrá restaurarse desde esta pantalla.`);
      const operationReason = await confirmOperationReason('edit',
        { mode: policy.operationReasonMode, requiredByApproval: policy.operationReasonRequiredByApproval === true },
        '', () => {}, {
          message,
          title: kind === 'technicalroles' ? 'Eliminar Rol Técnico' : 'Eliminar Permiso Técnico',
          confirmLabel: 'Eliminar', cancelLabel: 'Cancelar',
        });
      if (operationReason === null) return false;
      setPendingId(item.id);
      const current = await api.raw<TechnicalRoleModel | TechnicalPermissionModel>(
        `/api/technicalaccessmodels/${kind}/${item.id}`
      );
      if (current.modelChangeTaskId)
        throw new Error('La definición tiene un cambio gobernado en curso. Esperá a que termine antes de eliminarla.');
      const result = await api.raw<unknown>(`/api/${kind}/${item.id}`, {
        method: 'DELETE',
        body: JSON.stringify({ operationReason: operationReason.trim() || null }),
      });
      const meta = extractGovernedResultMetadata(result, String(item.id));
      trackOperation({
        kind: toastKind,
        action: 'delete',
        entityId: String(item.id),
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: item.name,
      });
      const refetchType = 'active' as const;
      await Promise.all([
        invalidateOrganizationCatalogs(queryClient, ['persons'], refetchType),
        queryClient.invalidateQueries({
          queryKey: DOMAIN_QUERIES.technicalRoles.keys.domain,
          refetchType,
        }),
        queryClient.invalidateQueries({
          queryKey: DOMAIN_QUERIES.technicalPermissions.keys.domain,
          refetchType,
        }),
      ]);
      onDeleted();
      return true;
    } catch (error) {
      notifyError(error, 'No se pudo eliminar la definición.');
      return false;
    } finally {
      setPendingId(null);
      inProgress.current = false;
    }
  }

  return { handleDelete, pendingId };
}
