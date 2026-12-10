import React from 'react';
import { Link } from 'react-router-dom';
import {
  CheckCircle2,
  MessageSquare,
  Send,
  RotateCw,
  Lock,
  Search,
  ExternalLink,
  ShieldAlert,
} from 'lucide-react';
import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { OperationalDateCell } from '@/shared/ui/OperationalDateCell/OperationalDateCell';
import { SystemUserCell } from '@/shared/ui/ReportUserCell/ReportUserCell';
import { ApprovalFlowSummary } from '@/shared/governed-operations/ApprovalFlowSummary';
import { PreviousApprovalCycles } from '@/shared/governed-operations/ApprovalCycleHistory';
import { Pill } from '@/shared/ui/Pill/Pill';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { workerOperationNavigation } from '@/features/worker-operations/domain/workerOperationsNavigation';
import type { AccessRemediationTask } from '../../../domain/accessRemediationTask.types';
import {
  getRemediationStatusPresentation,
  workerDispatchModeLabel,
  workerDispatchStatusLabel,
} from '../../../domain/accessRemediationTask.presentation';

export interface AccessRemediationGovernanceTabProps {
  task: AccessRemediationTask;
}

export const AccessRemediationGovernanceTab: React.FC<AccessRemediationGovernanceTabProps> = ({ task }) => {
  const dispatch = task.workerDispatch;
  const observation = task.observation;
  const approvals = task.approvals;

  return (
    <AdaptiveGrid
      cols={{ base: 1, md: 2 }}
      breakpoints={{ md: 660 }}
      gap="gap-x-10 gap-y-6"
      className="items-start"
    >
      {/* Columna Izquierda: Aprobaciones y Comentarios */}
      <div className="space-y-6">
        <LabelAccordion title="Aprobaciones Formales" defaultOpen>
          {task.approvalFlow ? <ApprovalFlowSummary flow={task.approvalFlow} layout="properties" /> : <LinearPropertyRow
            label="Aprobaciones requeridas"
            tooltip="Cantidad de aprobaciones obtenidas sobre el total exigido."
            icon={<CheckCircle2 className="w-3.5 h-3.5" />}
          >
            <span>
              {task.approvalCount} de {task.requiredApprovalCount}
            </span>
          </LinearPropertyRow>}

          <div className="space-y-2 pt-2">
            <span className="text-xs font-semibold text-secondary-color uppercase tracking-wider">
              Historial de aprobaciones
            </span>
            {approvals.length > 0 ? (
              <div className="rounded border border-soft text-xs">
                {approvals.map((app, idx) => (
                  <div key={idx} className="space-y-1 border-b border-soft p-2.5 last:border-b-0">
                    <div className="flex flex-wrap items-start justify-between gap-2">
                      <div className="min-w-0">
                        <SystemUserCell username={app.approver} personName={app.approverPersonName}
                          accountDisplayName={app.approverAccountDisplayName} />
                      </div>
                      <OperationalDateCell value={app.approvedAt} fallback="-" />
                    </div>
                    {app.comment && (
                      <p className="text-secondary-color italic">{app.comment}</p>
                    )}
                  </div>
                ))}
              </div>
            ) : (
              <p className="text-xs text-secondary-color py-1">Sin aprobaciones registradas.</p>
            )}
          </div>

          {task.comment && (
            <div className="space-y-1 pt-2">
              <span className="text-xs font-semibold text-secondary-color uppercase tracking-wider flex items-center gap-1.5">
                <MessageSquare className="size-3" /> Último comentario operativo
              </span>
              <p className="text-xs text-primary-color p-2.5 rounded bg-muted border border-soft leading-relaxed">
                {task.comment}
              </p>
            </div>
          )}
        </LabelAccordion>
        <PreviousApprovalCycles cycles={task.previousApprovalCycles} />
      </div>

      {/* Columna Derecha: Despacho al Worker y Observación */}
      <div className="space-y-6">
        <LabelAccordion title="Despacho y Ejecución en Cola" defaultOpen>
          <LinearPropertyRow
            label="Modo de despacho"
            tooltip="Modo configurado para enviar la operación al Worker."
            icon={<Send className="w-3.5 h-3.5" />}
          >
            <span>{dispatch ? workerDispatchModeLabel(dispatch.mode) : (task.isAutomatic ? 'Automático' : 'Manual')}</span>
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Estado del despacho"
            tooltip="Estado en el pipeline de despacho."
            icon={<Send className="w-3.5 h-3.5" />}
          >
            <span>{dispatch ? workerDispatchStatusLabel(dispatch.status) : 'No despachada'}</span>
          </LinearPropertyRow>

          {task.executionQueueItemId && (
            <>
              <LinearPropertyRow
                label="Trabajo de cola"
                tooltip="Identificador y estado del trabajo ejecutado por el Worker."
                icon={<ExternalLink className="w-3.5 h-3.5" />}
              >
                <Link
                  {...workerOperationNavigation(task.executionQueueItemId)}
                  className="text-xs text-primary hover:underline flex items-center gap-1"
                >
                  <span>Trabajo {task.executionQueueItemId.slice(0, 8)}</span>
                </Link>
              </LinearPropertyRow>

              <LinearPropertyRow
                label="Estado en cola"
                tooltip="Estado de ejecución del trabajo batch."
                icon={<RotateCw className="w-3.5 h-3.5" />}
              >
                <Pill variant="slate" showIcon glowColor={getRemediationStatusPresentation(task.executionQueueStatus).variant} size="xs">
                  {getRemediationStatusPresentation(task.executionQueueStatus).label}
                </Pill>
              </LinearPropertyRow>
            </>
          )}

          {task.retryBlockReason && (
            <InlineCallout tone="danger" size="sm" icon={<Lock className="size-4 shrink-0 text-rose-600 dark:text-rose-400" />}>
              <strong>Bloqueo de reintento:</strong> {task.retryBlockReason}
            </InlineCallout>
          )}

          {dispatch?.blockReason && (
            <InlineCallout tone="danger" size="sm" icon={<ShieldAlert className="size-4 shrink-0 text-rose-600 dark:text-rose-400" />}>
              <strong>Bloqueo de despacho:</strong> {dispatch.blockReason}
            </InlineCallout>
          )}
        </LabelAccordion>

        {observation && (
          <LabelAccordion title="Consulta Posterior (Observación)" defaultOpen>
            <LinearPropertyRow
              label="Estado de la consulta"
              tooltip="Resultado de la lectura sin modificación mediante el conector."
              icon={<Search className="w-3.5 h-3.5" />}
            >
              <Pill variant="slate" showIcon glowColor={getRemediationStatusPresentation(observation.status).variant} size="xs">
                {getRemediationStatusPresentation(observation.status).label}
              </Pill>
            </LinearPropertyRow>

            <LinearPropertyRow
              label="Fecha de consulta"
              tooltip="Momento en que se consultó el estado del conector."
              icon={<Search className="w-3.5 h-3.5" />}
            >
              <OperationalDateCell value={observation.finishedAt || observation.startedAt} fallback="-" />
            </LinearPropertyRow>

            {observation.executionQueueItemId && (
              <LinearPropertyRow
                label="Trabajo de consulta"
                tooltip="Enlace al trabajo de observación registrado en la cola de Workers."
                icon={<ExternalLink className="w-3.5 h-3.5" />}
              >
                <Link
                  {...workerOperationNavigation(observation.executionQueueItemId)}
                  className="text-xs text-primary hover:underline"
                >
                  Ver evidencia de consulta
                </Link>
              </LinearPropertyRow>
            )}
          </LabelAccordion>
        )}
      </div>
    </AdaptiveGrid>
  );
};
