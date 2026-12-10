import { useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ListChecks } from 'lucide-react';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { notifyError, notifySuccess } from '@/shared/hooks/useToastNotification';
import { certificationExecutionsApi } from '../../services/certificationExecutionsApi';

export function CertificationRemediationBatchAction({ runId }: { runId: EntityId }) {
  const client = useQueryClient();
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const inProgress = useRef(false);
  const runKey = DOMAIN_QUERIES.certificationCampaignRuns.keys.item(runId);
  const preview = useQuery({
    queryKey: [...runKey, 'remediation-batch'],
    queryFn: ({ signal }) => certificationExecutionsApi.previewRemediationBatch(runId, signal),
  });
  const guard = useUnsavedChangesGuard(reason !== '', busy, {
    registerBeforeClose: false, blockSearchChanges: true, blockStateChanges: true, preventExitWhileSaving: true,
  });

  async function requestRemediation() {
    if (inProgress.current) return;
    inProgress.current = true;
    setBusy(true);
    try {
      const fresh = await preview.refetch({ throwOnError: true });
      const plan = fresh.data;
      if (!plan?.taskCount) {
        notifyError('La ejecución ya no tiene tareas disponibles para remediar en lote.');
        return;
      }
      const taskLabel = plan.taskCount === 1 ? 'tarea' : 'tareas';
      let reasonMessage = '';
      if (plan.pendingReasonCount === 1) {
        reasonMessage = ' Se usará el Motivo en la tarea que lo espera para iniciar su aprobación.';
      } else if (plan.pendingReasonCount > 1) {
        reasonMessage = ` Se usará el Motivo en las ${plan.pendingReasonCount} tareas que lo esperan para iniciar sus aprobaciones.`;
      }
      const confirmed = await confirmOperationReason('edit', plan, reason, setReason, {
        title: 'Confirmar remediación por lote',
        message: `¿Procesar ${plan.taskCount} ${taskLabel} de esta ejecución?${reasonMessage}`,
        confirmLabel: 'Remediar',
      });
      if (confirmed === null) return;
      const result = await certificationExecutionsApi.remediateBatch(runId, plan.version, confirmed);
      guard.markSaved();
      setReason('');
      notifySuccess(result.message || 'El lote de remediación fue enviado al Worker.');
      void client.invalidateQueries({ queryKey: runKey });
      void client.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.domain });
      void client.invalidateQueries({ queryKey: DOMAIN_QUERIES.notifications.keys.domain });
    } catch (error) {
      notifyError(error instanceof Error ? error.message : 'No se pudo solicitar la remediación por lote.');
      void preview.refetch();
    } finally {
      inProgress.current = false;
      setBusy(false);
    }
  }

  if (!preview.data?.taskCount && !preview.isError && !reason) return null;
  return <TooltipIconButton tooltipText="Remediar tareas de la certificación por lote"
    disabled={busy} onClick={() => void requestRemediation()} className="gap-1 !px-2 text-xs font-medium text-secondary-color">
    <ListChecks className="size-3.5 shrink-0" />
    <span className="hidden lg:inline">Remediar en lote</span>
  </TooltipIconButton>;
}
