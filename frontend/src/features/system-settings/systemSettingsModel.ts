import type { LucideIcon } from "lucide-react";
import { Activity, Bell, Database, KeyRound, Mail, Plug, Scale, UserCog } from "lucide-react";
import type { ConfigurationSectionId, DemoDataStatus, ProcessIdentityStatus } from "../configuration/configurationTypes";
import type { WorkerSettings } from "../worker-operations/workerOperationsTypes";
import { workerSettingsConfiguration } from '../worker-operations/domain/workerSettingsConfiguration';

export const systemSettingsSectionIds = new Set<ConfigurationSectionId>(["access", "directory", "worker", "processAccounts", "notifications", "templates", "demo", "governance"]);
export const systemSettingsNavigation: Array<{ id: ConfigurationSectionId; label: string; description: string; icon: LucideIcon }> = [
  { id: "access", label: "Acceso y sesión", description: "Ingreso y políticas", icon: KeyRound },
  { id: "directory", label: "Directorio externo", description: "Active Directory", icon: Plug },
  { id: "worker", label: "Worker y colas", description: "Procesamiento en segundo plano", icon: Activity },
  { id: "processAccounts", label: "Cuentas de proceso", description: "Identidades de ejecución", icon: UserCog },
  { id: "notifications", label: "Notificaciones", description: "Avisos internos y correo", icon: Bell },
  { id: "templates", label: "Plantillas de correo", description: "Mensajes de correo", icon: Mail },
  { id: "demo", label: "Datos de prueba", description: "Escenarios de prueba", icon: Database },
  { id: "governance", label: "Gobierno", description: "Aprobaciones y políticas", icon: Scale },
];
export function boolValue(value: string | undefined, fallback = false) { if (typeof value !== "string") return fallback; return value.trim().toLowerCase() === "true"; }
export function stableSettings(value: Record<string, string>) { return JSON.stringify(Object.keys(value).sort((left, right) => left.localeCompare(right)).map((key) => [key, value[key]])); }
export function stableWorker(value: WorkerSettings | null) { return value ? JSON.stringify(workerSettingsConfiguration(value)) : ''; }
export function demoStatusLabel(demo: DemoDataStatus) { if (demo.status === "Loading") return "Procesando"; if (demo.status === "Retry") return "Reintentando"; if (demo.status === "Failed") return "Con error"; if (demo.status === "Blocked") return "Bloqueado"; if (demo.status === "Paused") return "Pausado"; if (!demo.isLoaded) return "No cargados"; return demo.isActive ? "Activos" : "Desactivados"; }
export function cloneWorker(worker: WorkerSettings): WorkerSettings { return { ...worker, queues: worker.queues.map((queue) => ({ ...queue })) }; }
export const emptyDemoStatus: DemoDataStatus = { setIdentifier: "default", setName: "Default", hasManagedRecords: false, isLoaded: false, isActive: false, status: "NotLoaded", scenarioRevision: 0, loadedAt: null, companies: 0, people: 0, technicalPlatforms: 0, businessApplications: 0, roles: 0, permissions: 0, campaigns: 0, accessDeviations: 0, accessRemediationTasks: 0, totalRecords: 0, executionQueueItemId: null, operation: "", operationStatus: "", progressPercent: 0, progressMessage: "", operationError: "", attempts: 0, maxAttempts: 0, workerName: "", lastHeartbeatAt: null, lastProgressAt: null, nextAttemptAt: null };
export const emptyProcessIdentities: ProcessIdentityStatus = { configured: false, status: "NeedsReview", sqlAuthMode: "Sin lectura", sqlUser: "Sin lectura", sqlCredentialSource: "Sin lectura", sqlCredentialReference: "", apiIdentityMode: "Sin lectura", apiUser: "Sin lectura", workerIdentityMode: "Sin lectura", workerUser: "Sin lectura", credentialProviderEnabled: false, credentialProvider: "Ninguno", credentialProviderEndpoint: "", credentialProviderVault: "", credentialProviderStorageMode: "Sin lectura", credentialProviderAdapterPath: "", receiptPath: String.raw`C:\ProgramData\SATAxis\Secure\process-identities.json`, lastChangedAt: null, maintenanceToolPath: String.raw`C:\inetpub\SATAxis\tools\Manage-SATAxisRuntime.ps1`, runtimeDdlAllowed: false, schemaAuthority: "SATAxis.DbInstaller" };
