// LEGACY: esta pantalla no tiene importadores ni una ruta activa. Se conserva hasta decidir su eliminación definitiva.
import { useEffect, useMemo, useState } from "react";
import { Link } from "react-router-dom";
import { api } from "../services/api";
import { updateWorkerSettings } from '../features/worker-operations/api/workerSettingsUpdate';
import type {
  WorkerGlobalAction,
  WorkerQueueSetting,
  WorkerSettings,
} from "../features/worker-operations/workerOperationsTypes";
import { boundedNumber } from "../features/worker-operations/workerOperationsUtils";
import {
  WORKER_LOGS_LABEL,
  WORKER_NAVIGATION_GROUP_LABEL,
  WORKER_OPERATIONS_LABEL,
} from '../shared/constants/workerNavigationLabels';

const queueLabels: Record<string, { title: string; description: string }> = {
  certification: {
    title: "Certificaciones",
    description: "Campañas, revisiones y comparación contra plataformas.",
  },
  "iam-access": {
    title: "Asignación de accesos",
    description: "Altas, bajas y cambios derivados de roles laborales.",
  },
  imports: {
    title: "Importaciones",
    description: "Cargas masivas de archivos, permisos y modelos esperados.",
  },
  reports: {
    title: "Reportes",
    description: "Generación batch de informes y evidencias.",
  },
  notifications: {
    title: "Notificaciones",
    description: "Avisos internos y correo operativo.",
  },
  scheduled: {
    title: "Programados",
    description: "Procesos planificados por calendario o frecuencia.",
  },
  default: {
    title: "General",
    description: "Trabajos no clasificados en una cola específica.",
  },
};

const queueOrder = [
  "certification",
  "iam-access",
  "imports",
  "reports",
  "notifications",
  "scheduled",
  "default",
];

type PendingGlobalAction = {
  action: WorkerGlobalAction;
  reason: string;
} | null;

type ConfigSection = 'global' | 'queues' | 'actions';

export function WorkerConfigurationPage() {
  const [settings, setSettings] = useState<WorkerSettings | null>(null);
  const [baseline, setBaseline] = useState<WorkerSettings | null>(null);
  const [loading, setLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [message, setMessage] = useState("");
  const [error, setError] = useState("");
  const [pendingAction, setPendingAction] = useState<PendingGlobalAction>(null);
  const [activeSection, setActiveSection] = useState<ConfigSection>('global');

  useEffect(() => {
    const controller = new AbortController();
    void load(true, controller.signal);
    return () => controller.abort();
  }, []);

  async function load(showSpinner = true, signal?: AbortSignal) {
    if (showSpinner) setLoading(true);
    setError("");
    try {
      const result = await api.raw<WorkerSettings>(
        "/api/executionqueue/settings",
        { signal },
      );
      if (signal?.aborted) return;
      setSettings(sortSettings(result));
      setBaseline(structuredClone(result));
    } catch (caught) {
      if (signal?.aborted) return;
      setError(
        caught instanceof Error
          ? caught.message
          : "No se pudo cargar la configuración del servicio.",
      );
    } finally {
      if (showSpinner && !signal?.aborted) setLoading(false);
    }
  }

  async function saveSettings() {
    if (!settings || !baseline) return;
    setSaving(true);
    setError("");
    setMessage("");
    try {
      const saved = await updateWorkerSettings(baseline, settings);
      setSettings(sortSettings(saved));
      setBaseline(structuredClone(saved));
      setMessage("Configuración guardada y aplicada.");
    } catch (caught) {
      setError(
        caught instanceof Error
          ? caught.message
          : "No se pudo guardar la configuración del procesamiento batch.",
      );
    } finally {
      setSaving(false);
    }
  }

  async function runGlobalAction(action: WorkerGlobalAction, reason: string) {
    if (!settings) return;
    if (
      (action === "pause" && settings.paused) ||
      (action === "resume" && !settings.paused)
    )
      return;
    setError("");
    setMessage("");
    try {
      const path =
        action === "restart-service"
          ? "/api/executionqueue/control/restartservice"
          : `/api/executionqueue/control/${action}`;
      await api.post<WorkerSettings>(path, { comment: reason });
      await load(false);
      setMessage(
        action === "pause"
          ? "Procesamiento pausado."
          : action === "resume"
            ? "Procesamiento reanudado."
            : action === "reload"
              ? "Configuración aplicada."
              : "Reinicio seguro solicitado.",
      );
    } catch (caught) {
      setError(
        caught instanceof Error
          ? caught.message
          : "No se pudo ejecutar la acción solicitada.",
      );
    }
  }

  function updateField<K extends keyof WorkerSettings>(
    field: K,
    value: WorkerSettings[K],
  ) {
    setSettings((current) =>
      current ? { ...current, [field]: value } : current,
    );
  }

  function updateQueue(index: number, patch: Partial<WorkerQueueSetting>) {
    setSettings((current) =>
      current
        ? {
          ...current,
          queues: current.queues.map((queue, queueIndex) =>
            queueIndex === index ? { ...queue, ...patch } : queue,
          ),
        }
        : current,
    );
  }

  const enabledCount = useMemo(
    () => settings?.queues.filter((queue) => queue.enabled).length ?? 0,
    [settings],
  );
  const totalConcurrency = useMemo(
    () =>
      settings?.queues.reduce(
        (total, queue) => total + (queue.enabled ? queue.maxConcurrency : 0),
        0,
      ) ?? 0,
    [settings],
  );
  const paused = Boolean(settings?.paused);

  return (
    <div className="pageShell workerOpsPage workerConfigPagePremium">
      <header className="pageHeader workerOpsHero premiumConfigHero">
        <div>
          <p className="eyebrow">{WORKER_NAVIGATION_GROUP_LABEL}</p>
          <h1>Configuración de colas</h1>
          <p>
            Capacidad, colas habilitadas, prioridad, reintentos, tiempos máximos
            y acciones operativas del servicio.
          </p>
        </div>
        <div className="headerActions workerHeroActions">
          <button
            type="button"
            className="secondaryButton"
            onClick={() => void load()}
            disabled={loading}
          >
            Actualizar
          </button>
          <Link className="secondaryButton" to="/worker-operations">
            {WORKER_OPERATIONS_LABEL}
          </Link>
          <Link className="secondaryButton" to="/worker-logs">
            {WORKER_LOGS_LABEL}
          </Link>
          <button
            type="button"
            className="primaryButton"
            onClick={() => void saveSettings()}
            disabled={!settings || saving}
          >
            {saving ? "Guardando..." : "Guardar y aplicar"}
          </button>
        </div>
      </header>

      {error && <div className="formError">{error}</div>}
      {message && <div className="alert success">{message}</div>}

      <section className="workerConfigSectionTabs" aria-label="Secciones de configuración del servicio">
        <button
          type="button"
          className={activeSection === "global" ? "active" : ""}
          onClick={() => setActiveSection("global")}
        >
          <span>Capacidad</span>
          <strong>{settings ? `${settings.threads} threads` : (loading ? 'Cargando…' : 'Pendiente')}</strong>
          <small>Lectura, hilos y bloqueo de trabajos.</small>
        </button>
        <button
          type="button"
          className={activeSection === "queues" ? "active" : ""}
          onClick={() => setActiveSection("queues")}
        >
          <span>Colas batch</span>
          <strong>{settings ? enabledCount : (loading ? 'Cargando…' : 'Pendiente')}</strong>
          <small>{settings ? `${totalConcurrency} ejecuciones máximas configuradas.` : 'Esperando lectura de configuración.'}</small>
        </button>
        <button
          type="button"
          className={activeSection === "actions" ? "active" : ""}
          onClick={() => setActiveSection("actions")}
        >
          <span>Control operativo</span>
          <strong>{settings ? (paused ? "Pausado" : "Activo") : (loading ? 'Cargando…' : 'Pendiente')}</strong>
          <small>Pausar, reanudar o reiniciar el servicio.</small>
        </button>
      </section>

      {activeSection === "global" && <section
        id="worker-general-settings"
        className="enterpriseCard workerConfigGeneralCard workerConfigSectionPanel"
      >
        <div className="panelHeaderLine">
          <div>
            <span className="eyebrow subtleEyebrow">Valores globales</span>
            <h2>Capacidad operativa del servicio</h2>
            <p>
              Administra la lectura de la cola, la cantidad de hilos
              disponibles y la reserva lógica de trabajos.
            </p>
          </div>
        </div>
        {settings ? (
          <div className="premiumWorkerFieldGrid">
            <label>
              <span>Threads globales</span>
              <input
                type="number"
                min="1"
                max="32"
                value={settings.threads}
                onChange={(event) =>
                  updateField(
                    "threads",
                    boundedNumber(event.target.value, 1, 32),
                  )
                }
              />
              <small>Límite total de hilos del servicio.</small>
            </label>
            <label>
              <span>Lectura cada</span>
              <input
                type="number"
                min="2"
                max="300"
                value={settings.pollIntervalSeconds}
                onChange={(event) =>
                  updateField(
                    "pollIntervalSeconds",
                    boundedNumber(event.target.value, 2, 300),
                  )
                }
              />
              <small>Frecuencia de búsqueda de trabajos.</small>
            </label>
            <label>
              <span>Bloqueo minutos</span>
              <input
                type="number"
                min="1"
                max="240"
                value={settings.lockMinutes}
                onChange={(event) =>
                  updateField(
                    "lockMinutes",
                    boundedNumber(event.target.value, 1, 240),
                  )
                }
              />
              <small>Reserva de trabajo tomado.</small>
            </label>
          </div>
        ) : (
          <p>
            {loading
              ? "Cargando configuración..."
              : "Sin configuración disponible."}
          </p>
        )}
      </section>}

      {activeSection === "queues" && <section
        id="worker-queue-settings"
        className="enterpriseCard workerQueueCardsPanel workerConfigSectionPanel"
      >
        <div className="panelHeaderLine">
          <div>
            <span className="eyebrow subtleEyebrow">Colas batch</span>
            <h2>Concurrencia por tipo de operación</h2>
            <p>
              Cada cola se administra desde una ficha independiente para mantener
              la configuración clara y controlada.
            </p>
          </div>
        </div>
        {settings ? (
          <div className="workerQueueCardGrid">
            {settings.queues.map((queue, index) => (
              <QueueConfigCard
                key={queue.queueName}
                queue={queue}
                index={index}
                onChange={updateQueue}
              />
            ))}
          </div>
        ) : (
          <p>{loading ? "Cargando colas..." : "Sin colas configuradas."}</p>
        )}
      </section>}

      {activeSection === "actions" && <section className="enterpriseCard workerConfigActionsCard workerConfigSectionPanel compactWorkerActionsCard">
        <div className="panelHeaderLine">
          <div>
            <span className="eyebrow subtleEyebrow">Acciones operativas</span>
            <h2>Control seguro del procesamiento</h2>
            <p>Acciones protegidas del servicio. Guardar y aplicar actualiza la configuración; estas acciones controlan el procesamiento en ejecución.</p>
          </div>
          <div className="headerActions workerHeroActions">
            <button
              type="button"
              className="secondaryButton"
              onClick={() =>
                setPendingAction({
                  action: "reload",
                  reason:
                    "Recarga lógica solicitada desde la configuración de SATAxis.",
                })
              }
              disabled={!settings}
            >
              Recargar configuración
            </button>
            <button
              type="button"
              className="dangerButton"
              onClick={() =>
                setPendingAction({
                  action: "pause",
                  reason:
                    "Pausa operativa solicitada desde la configuración de SATAxis.",
                })
              }
              disabled={paused}
            >
              Pausar procesamiento
            </button>
            <button
              type="button"
              className="primaryButton"
              onClick={() =>
                setPendingAction({
                  action: "resume",
                  reason:
                    "Reanudación operativa solicitada desde la configuración de SATAxis.",
                })
              }
              disabled={!paused}
            >
              Reanudar procesamiento
            </button>
            <button
              type="button"
              className="dangerButton"
              onClick={() =>
                setPendingAction({
                  action: "restart-service",
                  reason:
                    "Reinicio físico seguro solicitado desde la configuración de SATAxis.",
                })
              }
            >
              Reinicio seguro
            </button>
          </div>
        </div>
      </section>}

      {pendingAction && (
        <div className="modalBackdrop" role="dialog" aria-modal="true">
          <div className="enterpriseModal resizableEnterpriseModal">
            <header>
              <h2>{actionTitle(pendingAction.action)}</h2>
              <button type="button" onClick={() => setPendingAction(null)}>
                ×
              </button>
            </header>
            <p>Confirme la acción y registre el motivo operativo.</p>
            <label>
              Motivo
              <textarea
                value={pendingAction.reason}
                onChange={(event) =>
                  setPendingAction((current) =>
                    current
                      ? { ...current, reason: event.target.value }
                      : current,
                  )
                }
              />
            </label>
            <footer>
              <button
                type="button"
                className="secondaryButton"
                onClick={() => setPendingAction(null)}
              >
                Cancelar
              </button>
              <button
                type="button"
                className="primaryButton"
                onClick={() => {
                  const next = pendingAction;
                  setPendingAction(null);
                  void runGlobalAction(next.action, next.reason);
                }}
              >
                Confirmar
              </button>
            </footer>
          </div>
        </div>
      )}
    </div>
  );
}

type QueueConfigNumberInputProps = {
  label: string;
  value: number;
  min: number;
  max: number;
  hint?: string;
  unit?: string;
  disabled?: boolean;
  onCommit: (value: number) => void;
};

function QueueConfigNumberInput({
  label,
  value,
  min,
  max,
  hint,
  unit,
  disabled,
  onCommit,
}: QueueConfigNumberInputProps) {
  const [draft, setDraft] = useState(String(value));

  useEffect(() => {
    setDraft(String(value));
  }, [value]);

  function commit() {
    const normalized = draft.trim().replace(',', '.');
    const parsed = Number(normalized);
    const next = Number.isFinite(parsed)
      ? Math.min(max, Math.max(min, Math.trunc(parsed)))
      : value;
    setDraft(String(next));
    if (next !== value) onCommit(next);
  }

  return (
    <label className="premiumQueueNumberField">
      <span>{label}</span>
      <input
        type="text"
        inputMode="numeric"
        value={draft}
        disabled={disabled}
        onChange={(event) => {
          const next = event.target.value;
          if (/^\d*$/.test(next)) setDraft(next);
        }}
        onBlur={commit}
        onKeyDown={(event) => {
          if (event.key === 'Enter') {
            event.preventDefault();
            commit();
            event.currentTarget.blur();
          } else if (event.key === 'Escape') {
            setDraft(String(value));
            event.currentTarget.blur();
          }
        }}
        aria-label={label}
      />
      {(hint || unit) && (
        <small>
          {hint}
          {hint && unit ? ' · ' : ''}
          {unit && <span className="premiumQueueUnit">{unit}</span>}
        </small>
      )}
    </label>
  );
}

function QueueConfigCard({
  queue,
  index,
  onChange,
}: {
  queue: WorkerQueueSetting;
  index: number;
  onChange: (index: number, patch: Partial<WorkerQueueSetting>) => void;
}) {
  const info = queueLabels[queue.queueName] ?? {
    title: queue.queueName,
    description: "Cola operativa del servicio.",
  };
  return (
    <article
      className={`workerQueueConfigCard ${queue.enabled ? "enabled" : "disabled"}`}
    >
      <header>
        <div>
          <span>Cola batch</span>
          <h3>{info.title}</h3>
          <p>{info.description}</p>
        </div>
        <label className="queueSwitch">
          <input
            type="checkbox"
            checked={queue.enabled}
            onChange={(event) =>
              onChange(index, { enabled: event.target.checked })
            }
          />
          <strong>{queue.enabled ? "Activa" : "Inactiva"}</strong>
        </label>
      </header>
      <div className="workerQueueConfigFields">
        <QueueConfigNumberInput
          label="Concurrencia"
          value={queue.maxConcurrency}
          min={1}
          max={32}
          disabled={!queue.enabled}
          hint="Procesos simultáneos"
          onCommit={(value) => onChange(index, { maxConcurrency: value })}
        />
        <QueueConfigNumberInput
          label="Prioridad"
          value={queue.priorityWeight}
          min={1}
          max={10000}
          disabled={!queue.enabled}
          hint="1 se ejecuta antes que 100"
          onCommit={(value) => onChange(index, { priorityWeight: value })}
        />
        <QueueConfigNumberInput
          label="Intentos máximos"
          value={queue.maxAttempts}
          min={1}
          max={20}
          disabled={!queue.enabled}
          hint="Incluye el primer intento"
          onCommit={(value) => onChange(index, { maxAttempts: value })}
        />
        <QueueConfigNumberInput
          label="Espera de reintento"
          value={queue.retryDelaySeconds}
          min={10}
          max={86400}
          disabled={!queue.enabled}
          hint="Tiempo entre intentos"
          unit="segundos"
          onCommit={(value) => onChange(index, { retryDelaySeconds: value })}
        />
        <QueueConfigNumberInput
          label="Inactividad máxima"
          value={queue.timeoutMinutes}
          min={1}
          max={1440}
          disabled={!queue.enabled}
          hint="Sin heartbeat ni progreso"
          unit="minutos"
          onCommit={(value) => onChange(index, { timeoutMinutes: value })}
        />
      </div>
    </article>
  );
}

function sortSettings(settings: WorkerSettings) {
  const queues = settings.queues.filter((queue) => queue.queueName !== "platform-remediation").sort((a, b) => {
    const left = queueOrder.indexOf(a.queueName);
    const right = queueOrder.indexOf(b.queueName);
    return (
      (left < 0 ? 999 : left) - (right < 0 ? 999 : right) ||
      a.queueName.localeCompare(b.queueName)
    );
  });
  return { ...settings, queues };
}

function actionTitle(action: WorkerGlobalAction) {
  const map: Record<WorkerGlobalAction, string> = {
    pause: "Pausar procesamiento",
    resume: "Reanudar procesamiento",
    reload: "Aplicar configuración",
    "restart-service": "Reinicio físico seguro",
  };
  return map[action];
}
