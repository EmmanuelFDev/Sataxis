import { useCallback, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { notifySuccess, notifyError } from '@/shared/hooks/useToastNotification';
import { governedModelTaskFeedback } from '@/shared/governed-operations/governedModelChangeFeedback';
import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import {
  applyAccessDeviationAction,
  resolveRecipientAccount as apiResolveRecipientAccount,
} from '../api/accessDeviationsRepository';
import { mapAccessDeviation } from '../domain/accessDeviationMapper';
import type {
  AccessDeviation,
  AccessDeviationResolutionAction,
} from '../domain/accessDeviationTypes';

export interface UseAccessDeviationMutationsOptions {
  certificationRunId?: EntityId;
}

export function useAccessDeviationMutations(
  options: UseAccessDeviationMutationsOptions = {},
) {
  const client = useQueryClient();
  const [isResolvingRecipient, setResolving] = useState(false);
  const [isApplyingAction, setApplying] = useState(false);

  const invalidateQueries = useCallback(async () => {
    await client.invalidateQueries({
      queryKey: DOMAIN_QUERIES.accessDeviations.keys.domain,
    });
    await client.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.domain });
    await client.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain });
    if (options.certificationRunId) {
      await client.invalidateQueries({
        queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.item(options.certificationRunId),
      });
      await client.invalidateQueries({
        queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.table,
      });
    }
  }, [client, options.certificationRunId]);

  const resolveRecipientAccount = useCallback(
    async (id: string, accountId: string, reason: string, rowVersion: string) => {
      setResolving(true);
      try {
        const result = await apiResolveRecipientAccount(id, accountId, reason, rowVersion);
        await invalidateQueries();
        await invalidateOrganizationCatalogs(client, ['persons', 'accounts']);
        notifySuccess(result.task ? governedModelTaskFeedback(result.task)
          : result.changed ? 'La Cuenta receptora fue seleccionada y la incidencia quedó resuelta.' : 'No hay cambios para guardar.');
      } catch (cause) {
        notifyError(
          cause instanceof Error ? cause.message : 'No se pudo seleccionar la cuenta receptora.',
        );
        throw cause;
      } finally {
        setResolving(false);
      }
    },
    [client, invalidateQueries],
  );

  const applyAction = useCallback(
    async (
      deviation: AccessDeviation,
      action: AccessDeviationResolutionAction,
      comment: string,
    ) => {
      setApplying(true);
      try {
        const response = await applyAccessDeviationAction(deviation.id, action, {
          assignedSysUserPublicId: action === 'assign' ? deviation.assignedSysUserId : null,
          comment,
          dueDate: action === 'assign' ? deviation.dueDate : null,
          rowVersion: deviation.rowVersion ?? '',
        });
        await invalidateQueries();
        notifySuccess(
          response.governedTask ? governedModelTaskFeedback(response.governedTask) : action === 'assign'
            ? 'El desvío fue enviado a revisión.'
            : action === 'falsepositive'
              ? 'El desvío fue marcado como falso positivo.'
              : 'El riesgo del desvío fue aceptado.',
        );
        return mapAccessDeviation(response);
      } catch (cause) {
        notifyError(
          cause instanceof Error
            ? cause.message
            : 'No se pudo actualizar la resolución del desvío.',
        );
        throw cause;
      } finally {
        setApplying(false);
      }
    },
    [invalidateQueries],
  );

  return {
    resolveRecipientAccount,
    resolveRecipient: resolveRecipientAccount,
    applyAction,
    isResolvingRecipient,
    isApplyingAction,
    invalidateQueries,
  };
}
