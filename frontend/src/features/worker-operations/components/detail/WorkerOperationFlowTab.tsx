import {
  LabelAccordion,
  LinearPropertyRow,
} from '@/shared/ui/LabelAccordion/LabelAccordion';
import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { Pill } from '@/shared/ui/Pill/Pill';
import { WaitingResourceReferenceLink } from '@/shared/ui/WaitingResourceReferenceLink/WaitingResourceReferenceLink';
import {
  AlertTriangle,
  ArrowRight,
  ExternalLink,
  Layers,
  Lock
} from 'lucide-react';
import React from 'react';
import { Link } from 'react-router-dom';
import type { ExecutionQueueBlockerReferenceDto } from '../../api/workerOperations.dto';
import type { WorkerQueueItem } from '../../domain/workerOperation.types';
import {
  translateJobType,
  translateStatus,
  translateWaitingReason,
} from '../../domain/workerOperationPresentation';
import { workerOperationNavigation } from '../../domain/workerOperationsNavigation';
import { getDerivedFailureCounts, getWorkerEffectiveStatusMeta } from '../../domain/workerOperationStatus';
import { ExecutionQueueTracePanel } from '../ExecutionQueueTracePanel';
import { WorkerOperationalTaskLink } from '../WorkerOperationalTaskLink';

export interface WorkerOperationFlowTabProps {
  item: WorkerQueueItem;
}

export const WorkerOperationFlowTab: React.FC<WorkerOperationFlowTabProps> = ({ item }) => {
  const hasChildren = Boolean(item.childSummary?.total);
  const overall = item.overallSummary;
  const child = item.childSummary;
  const effectiveStatus = getWorkerEffectiveStatusMeta(item);
  const { attention, historical } = getDerivedFailureCounts(child);
  const overallMessage = overall?.progressMessage;
  const waiting = Boolean(
    item.waitingForResource ||
    item.waitingForExecutionQueueItemPublicId ||
    item.waitingReasonCode
  );

  return (
    <div className="flex flex-col min-h-0 flex-1 h-full space-y-6">
      {/* Secciones superiores en 2 columnas adaptativas */}
      <div className="shrink-0">
        <AdaptiveGrid
          cols={{ base: 1, md: 2 }}
          breakpoints={{ md: 660 }}
          gap="gap-x-10 gap-y-6"
          className="items-start"
        >
          {/* Columna Izquierda: Progreso General y Jerarquía */}
          <div className="space-y-6">
            <LabelAccordion
              title="Progreso General y Jerarquía"
              defaultOpen
            >
              {item.status ? (
                <LinearPropertyRow
                  label="Estado general"
                >
                  <Pill variant="slate" className="text-[10px] w-fit">
                    {effectiveStatus.label}
                  </Pill>
                </LinearPropertyRow>
              ) : null}

              {overallMessage ? (
                <LinearPropertyRow
                  label="Avance general"
                  alignTop
                >
                  <p className="leading-relaxed">{overallMessage}</p>
                </LinearPropertyRow>
              ) : null}

              {hasChildren && child ? (
                <>
                  <LinearPropertyRow
                    label="Trabajos derivados"
                    icon={<Layers className="w-3.5 h-3.5" />}
                  >
                    <span>
                      {child.total} ({child.completed} completados · {child.pending} pendientes · {attention} requieren atención)
                    </span>
                  </LinearPropertyRow>
                  {historical > 0 && (
                    <LinearPropertyRow label="Historial de errores">
                      {historical} {historical === 1 ? 'error histórico' : 'errores históricos'}
                    </LinearPropertyRow>
                  )}

                  {child.firstUnfinishedChildPublicId && (
                    <LinearPropertyRow
                      label="Trabajo pendiente"
                      icon={<ArrowRight className="w-3.5 h-3.5" />}
                    >
                      <Link
                        {...workerOperationNavigation(child.firstUnfinishedChildPublicId)}
                        className="text-primary hover:underline font-mono text-[11px] inline-flex items-center gap-1"
                      >
                        <span>{child.firstUnfinishedChildPublicId.slice(0, 8)} · Abrir trabajo</span>
                        <ExternalLink className="w-3 h-3" />
                      </Link>
                    </LinearPropertyRow>
                  )}

                </>
              ) : !overall?.status && !overall?.progressMessage ? (
                <p className="text-xs text-secondary-color italic py-1">
                  Trabajo raíz individual sin jerarquía de sub-trabajos.
                </p>
              ) : null}
            </LabelAccordion>
          </div>

          {/* Columna Derecha: Dependencias y Bloqueos */}
          <div className="space-y-6">
            <LabelAccordion
              title="Dependencias y Bloqueos"
              defaultOpen
            >
              {item.predecessorExecutionQueueItemPublicId && (
                <LinearPropertyRow
                  label="Trabajo anterior"
                  icon={<ArrowRight className="w-3.5 h-3.5" />}
                >
                  <div className="flex flex-col items-start gap-1">
                    <Link
                      {...workerOperationNavigation(item.predecessorExecutionQueueItemPublicId)}
                      className="text-primary hover:underline font-mono text-[11px] inline-flex items-center gap-1"
                    >
                      <span>{item.predecessorExecutionQueueItemPublicId.slice(0, 8)} · Abrir predecesor</span>
                      <ExternalLink className="w-3 h-3" />
                    </Link>
                    <WorkerOperationalTaskLink reference={item.predecessorOperationalTask} />
                  </div>
                </LinearPropertyRow>
              )}

              {waiting && (
                <>
                  {item.waitingForResource && (
                    <LinearPropertyRow
                      label="Recurso en espera"
                      icon={<Lock className="w-3.5 h-3.5" />}
                    >
                      <WaitingResourceReferenceLink
                        showType
                        reference={item.waitingResourceReference}
                        fallback={item.waitingForResource}
                      />
                    </LinearPropertyRow>
                  )}

                  {item.waitingReasonCode && (
                    <LinearPropertyRow
                      label="Motivo de espera"
                      icon={<AlertTriangle className="w-3 h-3.5 mt-1 text-secondary-color" />}
                    >
                      <span className="text-secondary-color font-medium">
                        {translateWaitingReason(item.waitingReasonCode)}
                      </span>
                    </LinearPropertyRow>
                  )}

                  {item.waitingForExecutionQueueItemPublicId && (
                    <LinearPropertyRow
                      label="Trabajo bloqueador"
                      icon={<AlertTriangle className="w-3.5 h-3.5 text-secondary-color" />}
                    >
                      <div className="flex flex-col items-start gap-1">
                        <Link
                          {...workerOperationNavigation(item.waitingForExecutionQueueItemPublicId)}
                          className="text-secondary-color font-mono text-[11px] inline-flex items-center gap-1"
                        >
                          <span>{item.waitingForExecutionQueueItemPublicId.slice(0, 8)} · Abrir bloqueador</span>
                          <ExternalLink className="w-3 h-3" />
                        </Link>
                        <WorkerOperationalTaskLink reference={item.blockingOperationalTask} purpose="blocker" />
                      </div>
                    </LinearPropertyRow>
                  )}
                </>
              )}

              {!item.predecessorExecutionQueueItemPublicId && !waiting && (
                <p className="text-xs text-secondary-color italic py-1">
                  Este trabajo no registra dependencias activas ni bloqueadores.
                </p>
              )}

              {item.blockingChain && item.blockingChain.length > 0 && (
                <div className="space-y-2 border-t border-soft pt-2">
                  <span className="font-semibold text-xs text-primary-color flex items-center gap-1.5">
                    <AlertTriangle className="w-3.5 h-3.5 text-amber-500" />
                    Cadena de bloqueo activa ({item.blockingChain.length})
                  </span>
                  <div className="space-y-1.5">
                    {item.blockingChain.map((blocker: ExecutionQueueBlockerReferenceDto) => (
                      <div
                        key={`${blocker.depth}-${blocker.id}`}
                        className="py-1 text-xs space-y-0.5"
                      >
                        <div className="flex items-center justify-between">
                          <Link
                            {...workerOperationNavigation(blocker.id)}
                            className="text-primary hover:underline font-mono text-[11px]"
                          >
                            {blocker.isRootCause ? 'Causa raíz' : `Nivel ${blocker.depth}`} · {blocker.id.slice(0, 8)}
                          </Link>
                          <Pill variant="slate" className="text-[10px]">
                            {translateStatus(blocker.status)}
                          </Pill>
                        </div>
                        <div className="text-secondary-color text-[11px]">
                          {translateJobType(blocker.jobType)}
                          {blocker.entitySequence ? ` · #${blocker.entitySequence}` : ''}
                          {` · ${blocker.directDependentCount} dependiente(s)`}
                        </div>
                        <WorkerOperationalTaskLink reference={blocker.operationalTask} purpose="blocker" />
                      </div>
                    ))}
                  </div>
                </div>
              )}
            </LabelAccordion>
          </div>
        </AdaptiveGrid>
      </div>

      {/* Trazabilidad integrada a todo el ancho y extendida hasta el final */}
      <div className="flex-1 min-h-0 flex flex-col">
        <ExecutionQueueTracePanel id={item.id} hideTitle className="flex-1 min-h-0 flex flex-col space-y-6" />
      </div>
    </div>
  );
};
