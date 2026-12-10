import { DateCell, type DateCellProps } from '@/shared/ui/DateCell/DateCell';
import { ChangeReviewResource, ChangeReviewResourceValue } from '@/shared/governed-operations/ChangeReviewResource';
import { actionGovernanceEntityLabel } from '@/features/access-approval-policy/domain/actionGovernancePresentation';
import { CopyButton } from '@/shared/ui/Buttons/CopyButton';
import {
  LabelAccordion,
  LinearPropertyRow,
} from '@/shared/ui/LabelAccordion/LabelAccordion';
import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import {
  Activity,
  Box,
  Calendar,
  CheckCircle2,
  Clock,
  FileCode,
  Hash,
  Layers,
  Lock,
  Play,
  Send,
  Server,
  Zap
} from 'lucide-react';
import type { WorkerQueueItem } from '../../domain/workerOperation.types';
import {
  translateJobType,
  translateQueueName,
  translateWaitingReason,
} from '../../domain/workerOperationPresentation';

export interface WorkerOperationSummaryTabProps {
  item: WorkerQueueItem;
}

type WorkerSummaryDateProps = Pick<DateCellProps, 'value' | 'fallback'>;

const WorkerSummaryDate: React.FC<WorkerSummaryDateProps> = (props) => (
  <DateCell
    {...props}
    className="!text-sm !font-medium !leading-5"
  />
);

export const WorkerOperationSummaryTab: React.FC<WorkerOperationSummaryTabProps> = ({ item }) => {
  const hasDiagnosticNotes = Boolean(
    item.progressMessage ||
    item.waitingReasonCode ||
    item.cancelReason ||
    item.pauseReason ||
    item.retryBlockReason ||
    item.cancelBlockReason
  );

  return (
    <AdaptiveGrid
      cols={{ base: 1, md: 2 }}
      breakpoints={{ md: 660 }}
      gap="gap-x-10 gap-y-6"
      className="items-start mt-4"
    >
      {/* Columna Izquierda: Configuración y Operación */}
      <div className="min-w-0 space-y-6">
        {item.administrativeClosure && <LabelAccordion title="Seguimiento cerrado administrativamente" defaultOpen>
          <LinearPropertyRow label="Fecha y hora"><WorkerSummaryDate value={item.administrativeClosure.closedAt} /></LinearPropertyRow>
          <LinearPropertyRow label="Motivo">{item.administrativeClosure.reason}</LinearPropertyRow>
          <p className="text-sm text-secondary-color">El resultado técnico y sus errores se conservan. El cierre no ejecutó accesos.</p>
        </LabelAccordion>}
        {item.operationalRecovery && <LabelAccordion title="Operabilidad recuperada" defaultOpen>
          <LinearPropertyRow label="Fecha y hora"><WorkerSummaryDate value={item.operationalRecovery.recoveredAt} /></LinearPropertyRow>
          <LinearPropertyRow label="Motivo">{item.operationalRecovery.reason}</LinearPropertyRow>
          {/*           <p className="text-sm text-secondary-color">La recuperación conservó el historial y la evidencia; no confirmó el resultado externo.</p>
 */}        </LabelAccordion>}
        {item.externalOutcomeRecovery && <LabelAccordion title="Reserva externa resuelta" defaultOpen>
          <LinearPropertyRow label="Fecha y hora"><WorkerSummaryDate value={item.externalOutcomeRecovery.reviewedAt} /></LinearPropertyRow>
          <LinearPropertyRow label="Resultado observado">{item.externalOutcomeRecovery.observedPresent ? 'Acceso presente' : 'Acceso ausente'}</LinearPropertyRow>
          <LinearPropertyRow label="Motivo">{item.externalOutcomeRecovery.reason}</LinearPropertyRow>
          <LinearPropertyRow label="Evidencia">{item.externalOutcomeRecovery.evidenceReference}</LinearPropertyRow>
          <p className="text-sm text-secondary-color">El intento fallido se conservó. Cualquier escritura requiere una operación gobernada nueva.</p>
        </LabelAccordion>}
        {/* 1. Datos de Configuración y Ejecución */}
        <LabelAccordion
          title="Configuración y Ejecución"
          defaultOpen
        >
          <ChangeReviewResource context={item.changeContext} />
          <LinearPropertyRow
            label="Tipo de trabajo"
            tooltip="Tipo de trabajo técnico que despacha el Worker en la cola de tareas."
            icon={<Layers className="w-3.5 h-3.5" />}
          >
            <span>{translateJobType(item.jobType)}</span>
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Cola de trabajo"
            tooltip="Cola de procesamiento donde se encola y despacha este trabajo."
            icon={<Layers className="w-3.5 h-3.5" />}
          >
            {translateQueueName(item.queueName)}
          </LinearPropertyRow>

          <LinearPropertyRow
            label="ID de correlación"
            tooltip="Identifica la solicitud HTTP que originó este trabajo y permite localizar todos los trabajos relacionados."
            icon={<Hash className="w-3.5 h-3.5" />}
          >
            {item.correlationId ? (
              <div className="flex min-w-0 items-center gap-1.5">
                <span className="select-text break-all font-mono text-sm font-medium leading-5">
                  {item.correlationId}
                </span>
                <CopyButton
                  text={item.correlationId}
                  label="Copiar ID de correlación"
                  copiedLabel="ID copiado"
                  showText={false}
                  tooltipText="Copiar ID de correlación"
                  size="xs"
                  className="shrink-0 !border-0 !bg-transparent !p-0.5"
                />
              </div>
            ) : '—'}
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Prioridad"
            tooltip="Nivel de prioridad de ejecución del trabajo en la cola."
            icon={<Zap className="w-3.5 h-3.5" />}
          >
            {item.priority || '—'}
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Worker asignado"
            tooltip="Instancia de servicio Worker que reservó y ejecuta el trabajo."
            icon={<Server className="w-3.5 h-3.5" />}
          >
            <span title={item.lockedByWorkerName}>
              {item.lockedByWorkerName || 'Sin asignar'}
            </span>
          </LinearPropertyRow>
        </LabelAccordion>

        {/* 2. Operación de Negocio y Entidad */}
        <LabelAccordion
          title="Operación y Entidad"
          defaultOpen
          hasDivider
        >
          {item.operationLabel && (
            <LinearPropertyRow
              label="Tipo de operación"
              tooltip="Acción realizada por este trabajo sobre la entidad afectada."
              icon={<FileCode className="w-3.5 h-3.5" />}
            >
              {item.operationLabel}
            </LinearPropertyRow>
          )}

          <LinearPropertyRow
            label="Entidad de dominio"
            tooltip="Recurso alcanzado por la operación. Su enlace abre la ficha en modo consulta."
            icon={<Box className="w-3.5 h-3.5" />}
          >
            <ChangeReviewResourceValue context={item.changeContext} fallback={item.entityType ? actionGovernanceEntityLabel(item.entityType) : '—'} />
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Secuencia de orden"
            tooltip="Número de secuencia u orden relativo de ejecución de la entidad."
            icon={<Hash className="w-3.5 h-3.5" />}
          >
            {item.entitySequence != null ? `#${item.entitySequence}` : '—'}
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Origen de la solicitud"
            tooltip="Origen o disparador funcional que inició la solicitud."
            icon={<Send className="w-3.5 h-3.5" />}
            alignTop
          >
            <span title={item.requestSource} className="break-words [overflow-wrap:anywhere] select-text">
              {item.requestSource || '—'}
            </span>
          </LinearPropertyRow>
        </LabelAccordion>
      </div>

      {/* Columna Derecha: Tiempos y Diagnóstico */}
      <div className="min-w-0 space-y-6">
        {/* 3. Ciclo de Vida y Tiempos */}
        <LabelAccordion
          title="Ciclo de Vida y Tiempos"
          defaultOpen
        >
          <LinearPropertyRow
            label="Disponible desde"
            tooltip="Momento a partir del cual el trabajo quedó disponible para ser tomado por el Worker."
            icon={<Calendar className="w-3.5 h-3.5" />}
          >
            <WorkerSummaryDate value={item.availableAt} fallback="-" />
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Inicio de procesamiento"
            tooltip="Fecha y hora en que el Worker inició la ejecución del trabajo."
            icon={<Play className="w-3.5 h-3.5" />}
          >
            <WorkerSummaryDate value={item.startedAt} fallback="No iniciado" />
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Finalización"
            tooltip="Fecha y hora en que concluyó la ejecución del trabajo."
            icon={<CheckCircle2 className="w-3.5 h-3.5" />}
          >
            <WorkerSummaryDate value={item.finishedAt} fallback="En proceso" />
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Último latido"
            tooltip="Última señal periódica de vida (heartbeat) registrada por el Worker ejecutor."
            icon={<Activity className="w-3.5 h-3.5" />}
          >
            <WorkerSummaryDate value={item.lastHeartbeatAt} fallback="-" />
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Último avance"
            tooltip="Momento en que se registró el último progreso porcentual o checkpoint."
            icon={<Clock className="w-3.5 h-3.5" />}
          >
            <WorkerSummaryDate value={item.lastProgressAt} fallback="-" />
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Bloqueo vigente hasta"
            tooltip="Límite temporal de la reserva exclusiva del trabajo antes de quedar elegible para recuperación."
            icon={<Lock className="w-3.5 h-3.5" />}
          >
            <WorkerSummaryDate value={item.lockedUntil} fallback="-" />
          </LinearPropertyRow>
        </LabelAccordion>

        {/* 4. Diagnóstico y Estado Operativo */}
        {hasDiagnosticNotes && (
          <LabelAccordion
            title="Diagnóstico y Estado Operativo"
            defaultOpen
            hasDivider
          >
            {item.progressMessage && (
              <LinearPropertyRow
                label="Mensaje de progreso"
                alignTop
              >
                <p className="leading-relaxed">{item.progressMessage}</p>
              </LinearPropertyRow>
            )}

            {item.waitingReasonCode && (
              <LinearPropertyRow
                label="Motivo de espera"
              >
                <span className="text-primary-color">
                  {translateWaitingReason(item.waitingReasonCode)}
                </span>
              </LinearPropertyRow>
            )}

            {item.cancelReason && (
              <LinearPropertyRow
                label="Motivo de cancelación"
                alignTop
              >
                <span className="text-rose-600  leading-relaxed">
                  {item.cancelReason}
                </span>
              </LinearPropertyRow>
            )}

            {item.pauseReason && (
              <LinearPropertyRow
                label="Motivo de pausa"
                alignTop
              >
                <span className="leading-relaxed">{item.pauseReason}</span>
              </LinearPropertyRow>
            )}

            {item.retryBlockReason && (
              <LinearPropertyRow
                label="Bloqueo de reintento"
                alignTop
              >
                <span className="text-primary-color leading-relaxed">
                  {item.retryBlockReason}
                </span>
              </LinearPropertyRow>
            )}

            {item.cancelBlockReason && (
              <LinearPropertyRow
                label="Bloqueo de cancelación"
                alignTop
              >
                <span className="leading-relaxed">{item.cancelBlockReason}</span>
              </LinearPropertyRow>
            )}
          </LabelAccordion>
        )}
      </div>
    </AdaptiveGrid>
  );
};
