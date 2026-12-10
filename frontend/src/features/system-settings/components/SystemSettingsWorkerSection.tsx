import { useResourcePermission } from '@/features/auth/AuthContext';
import { useState } from "react";
import { CustomSelect } from "@/components/ui/selects/CustomSelect";
import { FormGrid } from "@/shared/ui/FormLayout/FormLayout";
import type { OperationReasonMode } from "@/features/access-approval-policy/domain/accessApprovalPolicyTypes";
import type { WorkerGlobalAction, WorkerQueueSetting, WorkerSettings } from "../../worker-operations/workerOperationsTypes";
import { SettingsField, SettingsGrid, SettingsMutedButton, SettingsNumberInput, SettingsPanel, SettingsStatusPill, SettingsSwitch } from "./SystemSettingsControls";
import { WorkerQueueSettingsDialog } from "./WorkerQueueSettingsDialog";
import { WorkerActionDialog, workerActionLabels } from './WorkerActionDialog';

type QueueRow = WorkerQueueSetting & { sourceIndex: number };

const queueLabels: Record<string, { title: string; description: string }> = {
  certification: {
    title: "Certificaciones",
    description: "Campañas, revisiones y comparación de accesos.",
  },
  "iam-access": {
    title: "Asignación de accesos",
    description: "Altas, bajas y cambios de roles y permisos.",
  },
  imports: {
    title: "Importaciones y datos de prueba",
    description: "Archivos, catálogos y carga del escenario de prueba.",
  },
  reports: {
    title: "Reportes",
    description: "Generación y exportación de informes.",
  },
  notifications: {
    title: "Notificaciones",
    description: "Avisos internos y correo electrónico.",
  },
  scheduled: {
    title: "Programados",
    description: "Ejecuciones disparadas por agenda.",
  },
  default: {
    title: "General",
    description: "Trabajos sin cola especializada.",
  },
};

export interface SystemSettingsWorkerSectionProps {
  workerDraft: WorkerSettings;
  enabledQueues: number;
  totalConcurrency: number;
  updateWorkerField: <K extends keyof WorkerSettings>(key: K, value: WorkerSettings[K]) => void;
  updateQueue: (index: number, patch: Partial<WorkerQueueSetting>) => void;
  busyAction: string | null;
  workerReasonMode: OperationReasonMode;
  workerReasons: Partial<Record<WorkerGlobalAction, string>>;
  setWorkerReason: (action: WorkerGlobalAction, reason: string) => void;
  runWorkerAction: (action: WorkerGlobalAction, reason: string) => Promise<boolean>;
}

function boundedNumber(raw: string, minimum: number, maximum: number) {
  const parsed = Number.parseInt(raw, 10);
  if (Number.isNaN(parsed)) return minimum;
  return Math.min(maximum, Math.max(minimum, parsed));
}

export function SystemSettingsWorkerSection({
  workerDraft,
  enabledQueues,
  totalConcurrency,
  updateWorkerField,
  updateQueue,
  busyAction,
  workerReasonMode,
  workerReasons,
  setWorkerReason,
  runWorkerAction,
}: SystemSettingsWorkerSectionProps) {
  const canUpdate = useResourcePermission('Worker.UpdateSettings');
  const canControl = useResourcePermission('Worker.ControlQueue');
  const canRestart = useResourcePermission('Worker.RestartService');
  const actions: WorkerGlobalAction[] = [];
  if (canControl) actions.push(workerDraft.paused ? 'resume' : 'pause', 'reload');
  if (canRestart) actions.push('restart-service');
  const [selectedQueue, setSelectedQueue] = useState<QueueRow | null>(null);
  const [selectedAction, setSelectedAction] = useState<WorkerGlobalAction | null>(null);
  const queueRows: QueueRow[] = workerDraft.queues
    .map((queue, sourceIndex) => ({ ...queue, sourceIndex }))
    .filter(queue => queue.queueName !== "platform-remediation");
  return (
    <section className="settingsSection">
      <SettingsGrid>
      <SettingsPanel id="setting-panel-worker-queues" className="settingsPanelWide" title="Configuración por cola" description="Las colas con menor turno se atienden primero." surface={false}>
        <div className="settingsQueueList">
          {queueRows.map(row => {
            const copy = queueLabels[row.queueName] ?? { title: row.queueName, description: "Cola de procesamiento SATAxis." };
            return (
              <div key={row.queueName} className="settingsQueueRow">
                <div className="min-w-0 flex-1">
                  <p className="text-sm font-semibold text-primary-color">{copy.title}</p>
                  <p className="mt-0.5 text-xs text-subtitle-color">{copy.description}</p>
                </div>
                <SettingsSwitch disabled={!canUpdate} ariaLabel={`${row.enabled ? 'Deshabilitar' : 'Habilitar'} cola ${copy.title}`} checked={row.enabled} onChange={enabled => updateQueue(row.sourceIndex, { enabled })} />
                <SettingsMutedButton
                  disabled={!canUpdate || !row.enabled}
                  onClick={() => setSelectedQueue(row)}
                >
                  Configurar
                </SettingsMutedButton>
              </div>
            );
          })}
        </div>
      </SettingsPanel>

      <SettingsPanel id="setting-panel-worker-concurrency" title="Servicio de procesamiento" description="Capacidad y comportamiento general del Worker.">
        <FormGrid cols={1} className="settingsFieldList">
          <fieldset disabled={!canUpdate} className="contents">
          <SettingsField label="Ejecuciones en paralelo" description="Entre 1 y 32."><SettingsNumberInput min="1" max="32" value={workerDraft.threads} onChange={(event) => updateWorkerField("threads", boundedNumber(event.target.value, 1, 32))} /></SettingsField>
          <SettingsField label="Lectura de cola" description="Intervalo de 2 a 300 segundos."><SettingsNumberInput min="2" max="300" unit="segundos" value={workerDraft.pollIntervalSeconds} onChange={(event) => updateWorkerField("pollIntervalSeconds", boundedNumber(event.target.value, 2, 300))} /></SettingsField>
          <SettingsField label="Reserva del trabajo" description="Entre 1 y 240 minutos."><SettingsNumberInput min="1" max="240" unit="minutos" value={workerDraft.lockMinutes} onChange={(event) => updateWorkerField("lockMinutes", boundedNumber(event.target.value, 1, 240))} /></SettingsField>
          <SettingsField label="Nivel de registro" description="Detalle técnico conservado por el Worker."><CustomSelect name="worker-log-level" value={workerDraft.logLevel} onChange={(event) => updateWorkerField("logLevel", event.target.value)} options={["Debug", "Information", "Warning", "Error"].map(value => ({ value, label: value }))} /></SettingsField>
          </fieldset>
        </FormGrid>
        <div className="flex flex-wrap items-center gap-x-5 gap-y-2 border-t border-soft pt-3 text-xs text-secondary-color">
          <SettingsStatusPill tone={workerDraft.paused ? "warning" : "success"}>{workerDraft.paused ? "Pausado" : "Activo"}</SettingsStatusPill>
          <span><strong className="text-primary-color">{enabledQueues}</strong> colas habilitadas</span>
          <span><strong className="text-primary-color">{totalConcurrency}</strong> ejecuciones concurrentes</span>
          <span><strong className="text-primary-color">v{workerDraft.configVersion}</strong> configuración activa</span>
        </div>
      </SettingsPanel>

      {actions.length > 0 && <SettingsPanel id="setting-panel-worker-control" title="Acciones sobre el Worker" description="Las acciones quedan auditadas y respetan la regla general de Motivo.">
        <SettingsField label="Acción" description="La confirmación aplica el modo de Motivo configurado." wide>
          <CustomSelect
            name="worker-action"
            value=""
            disabled={busyAction !== null}
            options={[
              { value: '', label: 'Seleccionar una acción…' },
              ...actions.map(action => ({ value: action, label: workerActionLabels[action] })),
            ]}
            onChange={event => {
              const action = event.target.value;
              if (action === 'pause' || action === 'resume' || action === 'reload' || action === 'restart-service') {
                setSelectedAction(action);
              }
            }}
          />
        </SettingsField>
      </SettingsPanel>}

      </SettingsGrid>
      {canUpdate && selectedQueue && (() => {
        const copy = queueLabels[selectedQueue.queueName] ?? { title: selectedQueue.queueName, description: "Cola de procesamiento SATAxis." };
        return (
          <WorkerQueueSettingsDialog
            key={selectedQueue.queueName}
            queue={selectedQueue}
            title={copy.title}
            description={copy.description}
            onClose={() => setSelectedQueue(null)}
            onAccept={patch => updateQueue(selectedQueue.sourceIndex, patch)}
          />
        );
      })()}
      {selectedAction && actions.includes(selectedAction) && (
        <WorkerActionDialog
          key={selectedAction}
          action={selectedAction}
          busy={busyAction !== null}
          reason={workerReasons[selectedAction] ?? ''}
          reasonMode={workerReasonMode}
          onReasonChange={reason => setWorkerReason(selectedAction, reason)}
          onClose={() => setSelectedAction(null)}
          onConfirm={runWorkerAction}
        />
      )}
    </section>
  );
}
