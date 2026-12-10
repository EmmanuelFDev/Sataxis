import { AlertTriangle, RotateCcw, Trash2 } from "lucide-react";
import { SettingsActionRow, SettingsField, SettingsPanel, SettingsPropertyList, SettingsPropertyRow, SettingsStatusPill, SettingsSwitch } from "./SystemSettingsControls";
import Button from "@/components/ui/AxisButton/Button";
import { SecondaryButton } from "@/shared/ui/Buttons";
import { DashboardSectionAction } from "@/shared/ui/Dashboard";
import { useResourcePermission } from "@/features/auth/AuthContext";
import type { DemoDataStatus } from "../../configuration/configurationTypes";
import { formatUtcInSystemTimeZone } from "../../../services/systemTimeZone";
import { useDisplayTimeZone } from "../../../services/displayTimeZone";
import { WORKER_OPERATIONS_LABEL } from '@/shared/constants/workerNavigationLabels';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import type { TestDataSetDefinition } from '../domain/testDataSet.types';

export interface SystemSettingsDemoSectionProps {
  demo: DemoDataStatus;
  busyAction: string | null;
  importsQueueEnabled: boolean;
  runDemoAction: (action: "load" | "activate" | "deactivate" | "remove") => Promise<void>;
  onOpenWorkerSettings?: () => void;
  onRequestRemove: () => void;
  onRequestResetDatabase?: () => void;
  sets: TestDataSetDefinition[];
  selectedSetIdentifier: string;
  onSelectSet: (identifier: string) => void;
  setsLoading?: boolean;
  setsError?: Error | null;
}

function formatDate(value: string | null | undefined, ianaId: string) {
  if (!value) return "Sin registro";
  return formatUtcInSystemTimeZone(value, ianaId);
}

function demoStatusLabel(demo: DemoDataStatus) {
  if (demo.status === "Loading") return "Procesando";
  if (demo.status === "Retry") return "Reintentando";
  if (demo.status === "Failed") return "Con error";
  if (demo.status === "Blocked") return "Bloqueado";
  if (demo.status === "Paused") return "Pausado";
  if (!demo.isLoaded) return "No cargados";
  return demo.isActive ? "Activos" : "Desactivados";
}

function demoStatusTone(demo: DemoDataStatus): "success" | "warning" | "neutral" | "danger" {
  if (demo.status === "Failed") return "danger";
  if (demo.status === "Loading" || demo.status === "Retry" || demo.status === "Blocked" || demo.status === "Paused") {
    return "warning";
  }
  if (!demo.isLoaded) return "neutral";
  return demo.isActive ? "success" : "warning";
}

function formatCount(count: number, singular: string, plural: string) {
  if (count === 0) return `Sin ${plural}`;
  return `${count.toLocaleString('es-AR')} ${count === 1 ? singular : plural}`;
}

export function SystemSettingsDemoSection({
  demo,
  busyAction,
  importsQueueEnabled,
  runDemoAction,
  onOpenWorkerSettings,
  onRequestRemove,
  onRequestResetDatabase,
  sets,
  selectedSetIdentifier,
  onSelectSet,
  setsLoading = false,
  setsError = null,
}: SystemSettingsDemoSectionProps) {
  const displayTimeZone = useDisplayTimeZone();
  const canReadWorker = useResourcePermission('Worker.Read');
  const displayDate = (value?: string | null) => formatDate(value, displayTimeZone);
  const hasRecords = demo.isLoaded || demo.hasManagedRecords;
  const operationPending = ['Loading', 'Blocked', 'Retry', 'Paused'].includes(demo.status);
  const loadDisabled = busyAction !== null
    || operationPending
    || !importsQueueEnabled
    || setsLoading
    || Boolean(setsError)
    || sets.length === 0;
  const removeDisabled = busyAction !== null || operationPending;
  const selectionLocked = hasRecords || operationPending || busyAction !== null;
  const administeredSet = sets.find(set => set.identifier === demo.setIdentifier);
  const selected = selectionLocked ? administeredSet?.isDefault ? '' : demo.setIdentifier : selectedSetIdentifier;
  const showDevDatabaseReset = import.meta.env.DEV && Boolean(demo.canResetDatabase) && Boolean(onRequestResetDatabase);

  return (
    <section className="settingsSection settingsGrid">
      <SettingsPanel id="setting-panel-demo-data" title="Set de datos de prueba" description={hasRecords ? 'Escenario administrado actualmente.' : 'Elegí el escenario que querés cargar.'}>
        {hasRecords ? (
          <SettingsPropertyList>
            <SettingsPropertyRow label="Estado" value={<SettingsStatusPill tone={demoStatusTone(demo)}>{demoStatusLabel(demo)}</SettingsStatusPill>} />
            <SettingsPropertyRow label="Set" value={demo.setName || administeredSet?.name || 'No identificado'} />
            <SettingsPropertyRow label="Revisión" value={demo.scenarioRevision || 'Sin registro'} />
            {demo.loadedAt && <SettingsPropertyRow label="Última carga" value={displayDate(demo.loadedAt)} />}
          </SettingsPropertyList>
        ) : (
          <div className="flex flex-col gap-3">
            <SettingsPropertyList>
              <SettingsPropertyRow label="Estado" value={<SettingsStatusPill tone={demoStatusTone(demo)}>{demoStatusLabel(demo)}</SettingsStatusPill>} />
            </SettingsPropertyList>
            <SettingsField label="Set" error={setsError?.message}>
              <CustomSelect name="testDataSet" ariaLabel="Set de datos de prueba" value={selected}
                options={sets.map(set => ({ value: set.isDefault ? '' : set.identifier,
                  label: `${set.name}${set.isDefault ? ' (predeterminado)' : ''}` }))}
                onChange={event => onSelectSet(event.target.value)} disabled={selectionLocked || setsLoading || Boolean(setsError)}
                placeholder={setsLoading ? 'Cargando sets de datos de prueba…' : 'Seleccionar set de datos de prueba'} />
            </SettingsField>
          </div>
        )}
      </SettingsPanel>
      {demo.isLoaded && (
        <SettingsPanel title="Estado del escenario" description="Controla su participación en las operaciones de prueba.">
          <SettingsSwitch checked={demo.isActive} disabled={busyAction !== null || operationPending} onChange={(enabled) => void runDemoAction(enabled ? "activate" : "deactivate")} label="Datos de prueba activos" description="Al desactivarlos se retiran las relaciones Agile sin ocultar ni eliminar registros." />
        </SettingsPanel>
      )}

      {demo.status === "Loading" && (
        <SettingsPanel title="Procesando datos de prueba" description={demo.progressMessage || "El servicio Windows está ejecutando la operación."}>
          <div className="flex items-center justify-between gap-3">
            <p className="text-sm text-subtitle-color">{demo.progressMessage || "El servicio Windows está ejecutando la operación."}</p>
            <SettingsStatusPill tone="warning">{Math.max(0, Math.min(100, demo.progressPercent ?? 0))}%</SettingsStatusPill>
          </div>
          <div className="premiumProgressTrack"><span style={{ width: `${Math.max(2, Math.min(100, demo.progressPercent ?? 0))}%` }} /></div>
          <div className="premiumProgressMeta">
            <span>Trabajo {demo.executionQueueItemId ? `#${demo.executionQueueItemId}` : "persistente"}</span>
            {demo.workerName && <span>Worker: {demo.workerName}</span>}
            {(demo.attempts ?? 0) > 0 && <span>Intento {demo.attempts}/{demo.maxAttempts || demo.attempts}</span>}
            {demo.lastHeartbeatAt && <span>Actividad: {displayDate(demo.lastHeartbeatAt)}</span>}
          </div>
          <small className="text-xs text-secondary-color">Podés salir de esta pantalla; el proceso continúa en segundo plano y mantiene su reserva automáticamente.</small>
        </SettingsPanel>
      )}

      {demo.status === "Retry" && (
        <SettingsPanel title="Reintento programado" description={demo.progressMessage || "El Worker realizará un nuevo intento."}>
          <div className="flex items-start gap-2.5">
            <RotateCcw size={16} className="mt-0.5 shrink-0 text-secondary-color" />
            <div className="min-w-0 space-y-1">
              <p className="text-sm text-subtitle-color">{demo.progressMessage || "El Worker realizará un nuevo intento."}</p>
              <small className="block text-xs text-secondary-color">Intentos realizados: {demo.attempts ?? 0} de {demo.maxAttempts ?? 0}{demo.nextAttemptAt ? ` · Próximo intento: ${displayDate(demo.nextAttemptAt)}` : ""}</small>
            </div>
          </div>
        </SettingsPanel>
      )}

      {demo.status === "Blocked" && (
        <SettingsPanel title="Operación bloqueada" description={demo.progressMessage || "La cola Importaciones está deshabilitada."}>
          <div className="flex items-start gap-2.5">
            <AlertTriangle size={16} className="mt-0.5 shrink-0 text-secondary-color" />
            <p className="text-sm text-subtitle-color">{demo.progressMessage || "La cola Importaciones está deshabilitada."}</p>
          </div>
          {onOpenWorkerSettings && <SecondaryButton className="self-start" onClick={onOpenWorkerSettings}>Abrir Worker y colas</SecondaryButton>}
        </SettingsPanel>
      )}

      {demo.status === "Paused" && (
        <SettingsPanel title="Operación pausada" description={`Reanudá el trabajo desde ${WORKER_OPERATIONS_LABEL}.`}>
          <div className="flex items-start gap-2.5">
            <AlertTriangle size={16} className="mt-0.5 shrink-0 text-secondary-color" />
            <p className="text-sm text-subtitle-color">{canReadWorker
              ? `Reanudá el trabajo desde ${WORKER_OPERATIONS_LABEL}.`
              : 'El trabajo está pausado.'}</p>
          </div>
          {canReadWorker && <DashboardSectionAction to="/worker-operations">Abrir {WORKER_OPERATIONS_LABEL}</DashboardSectionAction>}
        </SettingsPanel>
      )}

      {demo.status === "Failed" && demo.operationError && (
        <SettingsPanel title="Error al procesar los datos de prueba" description={demo.operationError}>
          <div className="flex items-start gap-2.5">
            <AlertTriangle size={16} className="mt-0.5 shrink-0 text-destructive" />
            <p className="text-sm text-destructive">{demo.operationError}</p>
          </div>
        </SettingsPanel>
      )}

      {hasRecords && (
        <SettingsPanel title="Contenido cargado" description="Resumen del escenario administrado.">
          <SettingsPropertyList>
            <SettingsPropertyRow label="Registros" value={formatCount(demo.totalRecords, 'registro', 'registros')} />
            <SettingsPropertyRow label="Organización" value={`${formatCount(demo.people, 'identidad', 'identidades')} · ${formatCount(demo.roles, 'rol', 'roles')}`} />
            <SettingsPropertyRow label="Modelo de acceso" value={`${formatCount(demo.technicalPlatforms, 'plataforma', 'plataformas')} · ${formatCount(demo.businessApplications, 'aplicación', 'aplicaciones')} · ${formatCount(demo.permissions, 'permiso', 'permisos')}`} />
            <SettingsPropertyRow label="Control" value={`${formatCount(demo.campaigns, 'campaña', 'campañas')} · ${formatCount(demo.accessDeviations, 'desvío', 'desvíos')}`} />
          </SettingsPropertyList>
        </SettingsPanel>
      )}

      <SettingsPanel className="settingsPanelWide" title="Administración del set">
        <SettingsActionRow
          title={demo.hasManagedRecords && !demo.isLoaded
            ? 'Carga parcial de datos de prueba'
            : hasRecords
              ? 'Datos de prueba cargados'
              : 'Cargar datos de prueba'}
          description={demo.hasManagedRecords && !demo.isLoaded
            ? 'La carga quedó incompleta. Podés reintentar el mismo set o retirarlo antes de elegir otro.'
            : hasRecords
              ? 'Al retirarlos se eliminan los registros purgables y se conserva la historia. No se revocan accesos externos.'
              : importsQueueEnabled
                ? 'Activalo para cargar el set seleccionado mediante la cola Importaciones.'
                : 'Activá la cola Importaciones para poder cargar el set seleccionado.'}
          action={(
            <div className="flex items-center gap-3">
              {demo.hasManagedRecords && !demo.isLoaded && (
                <SecondaryButton
                  disabled={loadDisabled}
                  loading={busyAction === 'demo-load'}
                  onClick={() => void runDemoAction('load')}
                >
                  Reintentar carga
                </SecondaryButton>
              )}
              <SettingsSwitch
                checked={hasRecords}
                disabled={hasRecords ? removeDisabled : loadDisabled}
                ariaLabel={hasRecords ? 'Retirar datos de prueba' : 'Cargar datos de prueba'}
                onChange={(enabled) => {
                  if (enabled) {
                    void runDemoAction('load');
                    return;
                  }

                  onRequestRemove();
                }}
              />
            </div>
          )}
        />
      </SettingsPanel>

      {showDevDatabaseReset && (
        <SettingsPanel
          className="settingsPanelWide"
          title="Base de datos de desarrollo"
          description="Herramienta exclusiva del entorno de desarrollo para administradores."
        >
          <SettingsActionRow
            title="Vaciar toda la base de datos"
            description="Disponible solo en entorno de desarrollo. Elimina todas las entidades, relaciones, cuentas, tareas, cola del Worker, auditoría y notificaciones. Conserva tu usuario administrador actual, los parámetros del sistema y la empresa base. No modifica plataformas externas."
            action={(
              <Button
                type="button"
                variant="error"
                size="sm"
                disabled={busyAction !== null || operationPending}
                loading={busyAction === 'demo-reset-database'}
                onClick={() => onRequestResetDatabase?.()}
              >
                <Trash2 className="h-3.5 w-3.5 mr-1.5" />
                Vaciar base de datos
              </Button>
            )}
          />
        </SettingsPanel>
      )}
    </section>
  );
}
