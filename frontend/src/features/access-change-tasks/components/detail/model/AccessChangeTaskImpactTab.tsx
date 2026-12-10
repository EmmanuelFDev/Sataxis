import React from 'react';
import { Link } from 'react-router-dom';
import {
  GitBranch,
  Layers,
  Lock,
  Send,
  Camera,
  ExternalLink,
} from 'lucide-react';
import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { WaitingResourceReferenceLink } from '@/shared/ui/WaitingResourceReferenceLink/WaitingResourceReferenceLink';
import { OperationalDateCell } from '@/shared/ui/OperationalDateCell/OperationalDateCell';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { t } from '@/utils/display';
import { workerOperationNavigation } from '@/features/worker-operations/domain/workerOperationsNavigation';
import { WorkerOperationalTaskLink } from '@/features/worker-operations/components/WorkerOperationalTaskLink';
import type { AccessChangeTask } from '../../../domain/accessChangeTask.types';

export interface AccessChangeTaskImpactTabProps {
  task: AccessChangeTask;
}

export const AccessChangeTaskImpactTab: React.FC<AccessChangeTaskImpactTabProps> = ({ task }) => {
  const snapshot = task.snapshot;
  const dispatch = task.workerDispatch;
  const hasDependencies = Boolean(
    task.entitySequence ||
    task.predecessorExecutionQueueItemId ||
    task.waitingForExecutionQueueItemId ||
    task.waitingForResource
  );

  return (
    <AdaptiveGrid
      cols={{ base: 1, md: 2 }}
      breakpoints={{ md: 660 }}
      gap="gap-x-10 gap-y-6"
      className="items-start"
    >
      {/* Columna Izquierda: Alcance y Fotografía del Modelo */}
      <div className="space-y-6">
        <LabelAccordion title="Alcance e Impacto" defaultOpen>
          <LinearPropertyRow
            label="Alcance"
            tooltip="Identidades alcanzadas por este cambio de modelo."
            icon={<Layers className="w-3.5 h-3.5" />}
          >
            <div className="flex flex-col">
              <span className="font-normal text-primary-color">{task.scope.primary}</span>
              {task.scope.secondary && (
                <span className="text-xs text-secondary-color">{task.scope.secondary}</span>
              )}
              {task.scope.detail && (
                <span className="text-xs text-muted-foreground">{task.scope.detail}</span>
              )}
            </div>
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Fotografía del modelo"
            tooltip="Estado de la fotografía (snapshot) tomada al registrar el cambio."
            icon={<Camera className="w-3.5 h-3.5" />}
          >
            {snapshot ? (
              <div className="flex flex-col text-xs">
                <span className="font-normal text-primary-color">
                  {t(snapshot.status || 'Registrado')}
                </span>
                <span className="text-secondary-color">
                  Revisión #{snapshot.revision}
                </span>
              </div>
            ) : (
              'Sin snapshot registrado'
            )}
          </LinearPropertyRow>

          <LinearPropertyRow
            label="En cola de ejecución"
            tooltip="Enlace al trabajo operativo despachado en la cola del Worker."
            icon={<ExternalLink className="w-3.5 h-3.5" />}
          >
            <Link
              {...workerOperationNavigation(task.id)}
              className="text-xs text-primary hover:underline flex items-center gap-1"
            >
              <span>Ir a trabajo {task.id.slice(0, 8)}</span>
            </Link>
          </LinearPropertyRow>
        </LabelAccordion>
      </div>

      {/* Columna Derecha: Secuencia, Dependencias y Despacho */}
      <div className="space-y-6">
        <LabelAccordion title="Secuencia y Dependencias" defaultOpen>
          {task.entitySequence !== null && (
            <LinearPropertyRow
              label="Orden en secuencia"
              tooltip="Número de secuencia de aplicación dentro de la transacción de cambios."
              icon={<GitBranch className="w-3.5 h-3.5" />}
            >
              <span>#{task.entitySequence}</span>
            </LinearPropertyRow>
          )}

          {task.predecessorExecutionQueueItemId && (
            <LinearPropertyRow
              label="Cambio predecesor"
              tooltip="Trabajo anterior que debe completarse antes de aplicar este cambio."
              icon={<GitBranch className="w-3.5 h-3.5" />}
            >
              <Link
                {...workerOperationNavigation(task.predecessorExecutionQueueItemId)}
                className="text-xs text-primary hover:underline"
              >
                Trabajo {task.predecessorExecutionQueueItemId.slice(0, 8)}
              </Link>
            </LinearPropertyRow>
          )}

          {task.waitingForExecutionQueueItemId && (
            <LinearPropertyRow
              label="Trabajo bloqueante"
              tooltip="Trabajo activo que mantiene reservado el recurso o entidad."
              icon={<Lock className="w-3.5 h-3.5" />}
            >
              <div className="flex flex-col items-start gap-2">
                <Link
                  {...workerOperationNavigation(task.waitingForExecutionQueueItemId)}
                  className="text-xs text-primary-color hover:underline"
                >
                  Ver trabajo bloqueante · {task.waitingForExecutionQueueItemId.slice(0, 8)}
                </Link>
                <WorkerOperationalTaskLink reference={task.blockingOperationalTask} purpose="blocker" />
              </div>
            </LinearPropertyRow>
          )}

          {task.waitingForResource && (
            <LinearPropertyRow
              label="Recurso en espera"
              tooltip="Recurso o entidad exclusiva por la que aguarda la ejecución."
              icon={<Lock className="w-3.5 h-3.5" />}
            >
              <WaitingResourceReferenceLink
                showType
                reference={task.waitingResourceReference}
                fallback={task.waitingForResource}
              />
            </LinearPropertyRow>
          )}

          {task.waitingReasonCode && (
            <LinearPropertyRow
              label="Motivo de espera"
              tooltip="Código y motivo técnico de la espera en cola."
              icon={<Lock className="w-3.5 h-3.5" />}
            >
              <span className="text-xs font-mono">{task.waitingReasonCode}</span>
            </LinearPropertyRow>
          )}

          {!hasDependencies && (
            <p className="text-xs text-secondary-color py-2">
              No se registran dependencias ni bloqueos activos.
            </p>
          )}
        </LabelAccordion>

        <LabelAccordion title="Decisión de Despacho" defaultOpen>
          {dispatch ? (
            <>
              <LinearPropertyRow
                label="Modo de despacho"
                tooltip="Modo de despacho al Worker (automático tras aprobación o manual)."
                icon={<Send className="w-3.5 h-3.5" />}
              >
                <span>{dispatch.mode || 'No especificado'}</span>
              </LinearPropertyRow>

              <LinearPropertyRow
                label="Estado de despacho"
                tooltip="Estado actual de la decisión de despacho."
                icon={<Send className="w-3.5 h-3.5" />}
              >
                <span>{dispatch.status || 'Pendiente'}</span>
              </LinearPropertyRow>

              {dispatch.decidedAt && (
                <LinearPropertyRow
                  label="Fecha de decisión"
                  tooltip="Momento en que se determinó la política de despacho."
                  icon={<Send className="w-3.5 h-3.5" />}
                >
                  <OperationalDateCell value={dispatch.decidedAt} fallback="-" />
                </LinearPropertyRow>
              )}

              {dispatch.blockReason && (
                <InlineCallout tone="danger" size="sm">
                  <strong>Bloqueo de despacho:</strong> {dispatch.blockReason}
                </InlineCallout>
              )}
            </>
          ) : (
            <p className="text-xs text-secondary-color py-2">
              Sin decisión de despacho registrada.
            </p>
          )}
        </LabelAccordion>
      </div>
    </AdaptiveGrid>
  );
};
