import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { combineOperationReasonPolicies, confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useCallback, useRef } from 'react';

/** Una ejecución manual pide el Motivo antes de crear trabajo o tarea. */
export function useCertificationManualExecutionReason() {
  const run = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'RunManually' });
  const create = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'Create' });
  const policiesRef = useRef({ run, create });
  policiesRef.current = { run, create };

  const requestManualReason = useCallback((campaignName: string, isDraft: boolean) => {
    const { run: currentRun, create: currentCreate } = policiesRef.current;
    const policy = combineOperationReasonPolicies(isDraft ? [currentRun, currentCreate] : [currentRun]);
    if (!policy) return Promise.resolve(null);
    return confirmOperationReason('edit', {
      mode: policy.mode,
      requiredByApproval: policy.requiredByApproval,
    }, '', () => {}, {
      title: 'Ejecutar campaña de certificación',
      message: `¿Ejecutar la campaña ${campaignName}?`,
      confirmLabel: 'Ejecutar',
    });
  }, []);

  return { requestManualReason, runReasonPolicy: run, createReasonPolicy: create };
}
