import { useGrantedResourcePermissions, useRefreshResourcePermissionsWhileEditing, useResourcePermission } from '@/features/auth/AuthContext';
import { useEffect, useMemo, useState } from "react";
import {
  RECIPIENT_RETENTION_PARAMETER, confirmRecipientRetentionReview, requiresRecipientRetentionReview,
  type RecipientRetentionReviewReceipt,
} from '@/features/accounts/domain/recipientRetentionPolicy';
import type { FormEvent } from "react";
import { useSearchParams } from "react-router-dom";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { DOMAIN_QUERIES } from "@/shared/constants/queryKeys";
import { PERSON_FUNCTION_POLICY_KEY, type PersonFunctionPolicyPreview } from "@/shared/hooks/usePersonFunctionPolicy";
import { useToastNotification } from "@/shared/hooks/useToastNotification";
import { useNotificationSettingsForm } from '@/features/notifications/useNotificationSettingsForm';
import { api } from "../../../services/api";
import { updateWorkerSettings } from '../../worker-operations/api/workerSettingsUpdate';
import type { ConfigurationActionResult, ConfigurationSectionId, DemoDataStatus, DevelopmentDatabaseResetResult, EnterpriseConfigurationSnapshot, ExternalDirectoryTestResult } from "../../configuration/configurationTypes";
import type { WorkerGlobalAction, WorkerQueueSetting, WorkerSettings } from "../../worker-operations/workerOperationsTypes";
import { boolValue, cloneWorker, emptyDemoStatus, emptyProcessIdentities, stableSettings, stableWorker, systemSettingsNavigation, systemSettingsSectionIds } from "../systemSettingsModel";
import { useTestDataSetsQuery } from './useTestDataSetsQuery';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { governedOperationDependencyRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { confirmFormSubmission } from '@/shared/forms/confirmFormSubmission';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';

class ConfigurationSaveCancelled extends Error {}

export function useSystemSettings() {
  const queryClient = useQueryClient();
  const { notifyError, notifyInformation, notifySuccess } = useToastNotification();
  const [searchParams, setSearchParams] = useSearchParams();
  const requestedSection = searchParams.get("section") as ConfigurationSectionId | null;
  const canReadWorker = useResourcePermission('Worker.Read');
  const canReadWorkerSettings = useResourcePermission('Worker.ReadSettings');
  const canOpenWorkerSection = canReadWorker && canReadWorkerSettings;
  const canManageDirectory = useResourcePermission('Configuration.ManageDirectory');
  const canManageMail = useResourcePermission('Configuration.ManageMail');
  const canManageGovernance = useResourcePermission('Configuration.ManageGovernance');
  const canManageTestData = useResourcePermission('Configuration.ManageTestData');
  const activeSection = requestedSection && systemSettingsSectionIds.has(requestedSection)
    && (requestedSection !== 'worker' || canOpenWorkerSection) ? requestedSection : "access";
  useEffect(() => {
    if (requestedSection !== activeSection) setSearchParams({ section: activeSection }, { replace: true });
  }, [activeSection, requestedSection, setSearchParams]);
  const notificationSettings = useNotificationSettingsForm(activeSection === 'notifications');
  const testDataSetsQuery = useTestDataSetsQuery(activeSection === 'demo');
  const [selectedTestDataSetIdentifier, setSelectedTestDataSetIdentifier] = useState('');
  const [baselineTestDataSetIdentifier, setBaselineTestDataSetIdentifier] = useState('');
  const [removeTestDataSet, setRemoveTestDataSet] = useState<{ identifier: string; name: string } | null>(null);
  const snapshotQuery = useQuery({ queryKey: ["enterprise-configuration"], queryFn: ({ signal }) => api.raw<EnterpriseConfigurationSnapshot>("/api/configuration", { signal }), staleTime: 20_000, refetchOnWindowFocus: false,
    meta: governedOperationDependencyRefreshQueryMeta('AccountRecipientRetentionPolicy'),
    refetchInterval: (query) => query.state.data?.demo?.status === "Loading" ? 2_000 : false });
  const [draft, setDraft] = useState<Record<string, string>>({}); const [baselineDraft, setBaselineDraft] = useState<Record<string, string>>({});
  const [configurationVersion, setConfigurationVersion] = useState<string>();
  const [retentionReviewReceipt, setRetentionReviewReceipt] = useState<RecipientRetentionReviewReceipt | null>(null);
  const [workerDraft, setWorkerDraft] = useState<WorkerSettings | null>(null); const [baselineWorker, setBaselineWorker] = useState<WorkerSettings | null>(null); const [hydratedUtc, setHydratedUtc] = useState("");
  const [busyAction, setBusyAction] = useState<string | null>(null);
  const [workerReasons, setWorkerReasons] = useState<Partial<Record<WorkerGlobalAction, string>>>({});
  const workerReasonMode: OperationReasonMode = baselineDraft.GovernanceOperationReasonMode === 'Hidden' ? 'Hidden'
    : baselineDraft.GovernanceOperationReasonMode === 'Required' ? 'Required' : 'Optional';
  function setWorkerReason(action: WorkerGlobalAction, reason: string) {
    setWorkerReasons(current => ({ ...current, [action]: reason }));
  }
  const [mailRecipient, setMailRecipient] = useState(""); const [selectedTemplate, setSelectedTemplate] = useState("default"); const [dialog, setDialog] = useState<"remove-demo" | "reset-database" | null>(null);
  const testDataSelectionGuard = useUnsavedChangesGuard(selectedTestDataSetIdentifier !== baselineTestDataSetIdentifier,
    Boolean(busyAction?.startsWith('demo-')), { registerBeforeClose: false, blockSearchChanges: true });

  useEffect(() => { const snapshot = snapshotQuery.data; if (!snapshot || snapshot.utc === hydratedUtc || stableSettings(draft) !== stableSettings(baselineDraft) || stableWorker(workerDraft) !== stableWorker(baselineWorker)) return; const nextDraft = Object.fromEntries(Object.entries(snapshot.settings).map(([key, item]) => [key, item.value ?? ""])); setDraft(nextDraft); setBaselineDraft(nextDraft); setWorkerDraft(snapshot.worker ? cloneWorker(snapshot.worker) : null); setBaselineWorker(snapshot.worker ? cloneWorker(snapshot.worker) : null); setConfigurationVersion(snapshot.rowVersion); setHydratedUtc(snapshot.utc); }, [snapshotQuery.data, hydratedUtc, draft, baselineDraft, workerDraft, baselineWorker]);
  const settingsDirty = useMemo(() => stableSettings(draft) !== stableSettings(baselineDraft), [draft, baselineDraft]); const workerDirty = useMemo(() => stableWorker(workerDraft) !== stableWorker(baselineWorker), [workerDraft, baselineWorker]); const isDirty = settingsDirty || workerDirty || notificationSettings.isDirty || Object.values(workerReasons).some(reason => Boolean(reason)); const snapshot = snapshotQuery.data;
  const changedValues = Object.fromEntries(Object.entries(draft).filter(([key, value]) => value !== baselineDraft[key]));
  const grants = useGrantedResourcePermissions() ?? [];
  const pendingWrite = settingsDirty || workerDirty || notificationSettings.isDirty;
  const refreshGrants = useRefreshResourcePermissionsWhileEditing(pendingWrite);

  function hasWriteGrants(keys: readonly string[], saveSettings: boolean, saveWorker: boolean, saveNotifications: boolean) {
    return (!saveSettings || Object.keys(changedValues).every(key => {
      const required = snapshot?.settings[key]?.requiredWritePermission;
      return required != null && keys.includes(required);
    })) && (!saveWorker || ['Worker.Read', 'Worker.UpdateSettings'].every(key => keys.includes(key)))
      && (!saveNotifications || keys.includes('NotificationAdministration.ManageSettings'));
  }

  const canSave = pendingWrite ? hasWriteGrants(grants, settingsDirty, workerDirty, notificationSettings.isDirty)
    : Object.values(snapshot?.settings ?? {}).some(value => value.requiredWritePermission && grants.includes(value.requiredWritePermission))
      || notificationSettings.canManage || grants.includes('Worker.Read') && grants.includes('Worker.UpdateSettings');

  async function requireWriteGrants(saveSettings: boolean, saveWorker: boolean, saveNotifications: boolean) {
    const current = await refreshGrants?.();
    if (!hasWriteGrants(current?.resourcePermissionKeys ?? grants, saveSettings, saveWorker, saveNotifications)) {
      notifyInformation('Ya no tenés permiso para guardar todos los cambios. El borrador queda abierto.');
      throw new ConfigurationSaveCancelled();
    }
  }

  const configurationGuard = useUnsavedChangesGuard(isDirty, busyAction !== null, { registerBeforeClose: false, preventExitWhileSaving: true });
  const demo = snapshot?.demo ?? emptyDemoStatus; const processIdentities = snapshot?.processIdentities ?? emptyProcessIdentities;
  const enabledQueues = workerDraft?.queues.filter((queue) => queue.enabled).length ?? 0; const importsQueueEnabled = workerDraft?.queues.some((queue) => queue.queueName === "imports" && queue.enabled) ?? false; const totalConcurrency = workerDraft?.queues.reduce((total, queue) => total + (queue.enabled ? queue.maxConcurrency : 0), 0) ?? 0;

  function selectSection(section: ConfigurationSectionId) { setSearchParams({ section }, { replace: true }); }
  function value(key: string) { return draft[key] ?? ""; } function hasStoredValue(key: string) { return snapshot?.settings[key]?.hasValue ?? false; }
  function setValue(key: string, nextValue: string) { setDraft((current) => ({ ...current, [key]: nextValue })); } function setBoolean(key: string, enabled: boolean) { setValue(key, enabled ? "true" : "false"); }
  function updateWorkerField<K extends keyof WorkerSettings>(key: K, nextValue: WorkerSettings[K]) { setWorkerDraft((current) => current ? { ...current, [key]: nextValue } : current); }
  function updateQueue(index: number, patch: Partial<WorkerQueueSetting>) { setWorkerDraft((current) => current ? { ...current, queues: current.queues.map((queue, queueIndex) => queueIndex === index ? { ...queue, ...patch } : queue) } : current); }
  async function refreshSnapshot(message?: string) { const result = await snapshotQuery.refetch(); if (result.error) throw result.error; if (message) notifySuccess(message); return result; }
  async function refreshConfiguration() {
    if (busyAction !== null || !await configurationGuard.confirmDiscard()) return;
    setBusyAction('refresh');
    try {
      const [result] = await Promise.all([refreshSnapshot(), notificationSettings.refresh()]);
      if (result.data) {
        const nextDraft = Object.fromEntries(Object.entries(result.data.settings).map(([key, item]) => [key, item.value ?? '']));
        setDraft(nextDraft); setBaselineDraft(nextDraft); setWorkerDraft(result.data.worker ? cloneWorker(result.data.worker) : null);
        setBaselineWorker(result.data.worker ? cloneWorker(result.data.worker) : null); setConfigurationVersion(result.data.rowVersion); setHydratedUtc(result.data.utc);
        setWorkerReasons({});
      }
      notifySuccess('Configuración actualizada desde el servidor.');
    } catch (error) { notifyError(error, 'No se pudo actualizar la configuración'); }
    finally { setBusyAction(null); }
  }
  function validateBeforeSave() { if (!value("SystemTimeZoneId").trim()) throw new Error("La instalación no registró la zona horaria general de SATAxis."); if (!boolValue(value("AllowInternalUsers"), true) && !boolValue(value("AllowExternalUsers"), true)) throw new Error("No puede desactivar simultáneamente los usuarios internos y externos."); if (boolValue(value("ActiveDirectoryAuthentication")) && !boolValue(value("AllowExternalUsers"), true)) throw new Error("Para activar Active Directory debe permitir usuarios externos."); if (boolValue(value("ActiveDirectoryAuthentication")) && (!value("ExternalDirectoryTechnicalConnectionId").trim() || !value("ExternalDirectorySearchBaseDn").trim())) throw new Error("Seleccione una Conexión Técnica AD y configure la Base DN antes de activar la validación externa."); if (boolValue(value("MailEnabled")) && !value("MailSmtpHost").trim()) throw new Error("Configure el servidor SMTP antes de activar el correo."); if (boolValue(value("MailEnabled")) && !value("MailFromAddress").trim()) throw new Error("Configure la dirección remitente antes de activar el correo."); if (workerDraft && workerDraft.queues.every((queue) => !queue.enabled)) throw new Error("Debe mantener al menos una cola habilitada."); }
  async function persistSettings(options?: { includeWorker?: boolean; includeNotifications?: boolean; silent?: boolean; confirmed?: boolean }) {
    validateBeforeSave();
    if (value('LogicalAccountResolution.PrimaryRecipient') === 'User:' || value('LogicalAccountResolution.FallbackRecipient') === 'User:')
      throw new Error('Seleccione el Usuario habilitado para resolver incidencias de Cuenta.');
    const includeWorker = options?.includeWorker ?? true;
    const shouldSaveSettings = settingsDirty;
    const shouldSaveWorker = includeWorker && workerDirty && workerDraft !== null;
    const shouldSaveNotifications = options?.includeNotifications === true && notificationSettings.isDirty;
    if (!shouldSaveSettings && !shouldSaveWorker && !shouldSaveNotifications) return;
    const retentionChangesToRetire = shouldSaveSettings && requiresRecipientRetentionReview(
      baselineDraft[RECIPIENT_RETENTION_PARAMETER], draft[RECIPIENT_RETENTION_PARAMETER]);
    const retentionChoice = retentionChangesToRetire ? await confirmRecipientRetentionReview() : undefined;
    if (retentionChangesToRetire && retentionChoice === null) throw new ConfigurationSaveCancelled();
    let reviewReceipt: RecipientRetentionReviewReceipt | null = null;
    if (!retentionChangesToRetire && !options?.confirmed && (shouldSaveSettings || shouldSaveWorker)) {
      if (!await confirmFormSubmission('edit', { message: '¿Quiere guardar los cambios de configuración?' })) throw new ConfigurationSaveCancelled();
    }
    await requireWriteGrants(shouldSaveSettings, shouldSaveWorker, shouldSaveNotifications);
    if (shouldSaveSettings) {
      if (boolValue(baselineDraft[PERSON_FUNCTION_POLICY_KEY]) && !boolValue(draft[PERSON_FUNCTION_POLICY_KEY])) {
        const preview = await api.raw<PersonFunctionPolicyPreview>('/api/personfunctionpolicies/exclusivepreview');
        if (preview.totalConflicts > 0) {
          throw new Error(`No se puede exigir exclusividad: ${preview.totalConflicts} combinaciones incompatibles. ${preview.messages.join(' ')}`);
        }
      }
      if (!configurationVersion) throw new Error('Falta la versión original de configuración. Recargue antes de guardar.');
      const values = changedValues;
      const savedSnapshot = await api.post<EnterpriseConfigurationSnapshot>("/api/configuration/settings/update", {
        rowVersion: configurationVersion, values, ...(retentionChoice ? { reviewExistingRecipients: retentionChoice.review } : {}),
      });
      reviewReceipt = savedSnapshot.recipientRetentionReview ?? null;
      setRetentionReviewReceipt(reviewReceipt);
      const normalizedDraft = Object.fromEntries(Object.entries(savedSnapshot.settings).map(([key, item]) => [key, item.value ?? ""]));
      setDraft(normalizedDraft);
      setBaselineDraft(normalizedDraft);
      setConfigurationVersion(savedSnapshot.rowVersion);
      await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.personFunctionPolicies.keys.domain });
      await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accountPolicies.keys.domain });
      if (RECIPIENT_RETENTION_PARAMETER in values) {
        await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.connectors.keys.domain });
        await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accounts.keys.domain });
        await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.domain });
        await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.accountsTabPrefix });
      }
      if ('ExternalDirectoryTechnicalConnectionId' in values || 'ActiveDirectoryAuthentication' in values) {
        await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.technicalConnections.keys.domain });
      }
    }
    if (shouldSaveWorker && workerDraft && baselineWorker) {
      const savedWorker = await updateWorkerSettings(baselineWorker, workerDraft);
      setWorkerDraft(cloneWorker(savedWorker));
      setBaselineWorker(cloneWorker(savedWorker));
    }
    if (!options?.silent) await refreshSnapshot("Configuración guardada y aplicada correctamente.");
    return reviewReceipt;
  }
  async function saveAll() {
    if (busyAction !== null || !canSave) return;
    setBusyAction('save');
    let savedOtherSettings = false;
    try {
      if (!settingsDirty && !workerDirty && !notificationSettings.isDirty) { notifyInformation('No hay cambios pendientes para guardar.'); return; }
      notificationSettings.validate();
      if (notificationSettings.isDirty && !requiresRecipientRetentionReview(
        baselineDraft[RECIPIENT_RETENTION_PARAMETER], draft[RECIPIENT_RETENTION_PARAMETER])) {
        if (!await confirmFormSubmission('edit', { title: 'Guardar configuración',
          message: '¿Quiere guardar los cambios de configuración?', confirmLabel: 'Guardar' }))
          throw new ConfigurationSaveCancelled();
      }
      const reviewReceipt = await persistSettings({ includeNotifications: true, silent: true, confirmed: notificationSettings.isDirty });
      savedOtherSettings = settingsDirty || workerDirty;
      await notificationSettings.save();
      await refreshSnapshot();
      notifySuccess(reviewReceipt
        ? 'Se guardó la configuración y se envió la revisión de vínculos al Worker.'
        : 'Configuración guardada y aplicada correctamente.');
    } catch (error) {
      if (error instanceof ConfigurationSaveCancelled) return;
      notifyError(error, savedOtherSettings
        ? 'Se guardaron algunos ajustes, pero no se pudo completar el guardado. Los cambios pendientes se conservan'
        : 'No se pudo guardar la configuración');
    } finally { setBusyAction(null); }
  }
  async function testDirectory(event: FormEvent) {
    event.preventDefault();
    if (busyAction !== null) return;
    setBusyAction('directory-test');
    try {
      const result = await api.post<ExternalDirectoryTestResult>('/api/configuration/externaldirectory/test', {
        technicalConnectionId: value('ExternalDirectoryTechnicalConnectionId') || null,
        searchBaseDn: value('ExternalDirectorySearchBaseDn'),
      });
      if (result.succeeded) notifySuccess(result.message);
      else notifyError(result.message, 'Prueba de Active Directory fallida');
    } catch (error) { notifyError(error, 'No se pudo probar Active Directory'); }
    finally { setBusyAction(null); }
  }
  async function testMail(event: FormEvent) { event.preventDefault(); setBusyAction("mail-test"); try { if (settingsDirty) await persistSettings({ includeWorker: false, silent: true }); const result = await api.post<ConfigurationActionResult>("/api/configuration/mail/test", { recipient: mailRecipient }); if (result.succeeded) notifySuccess(result.message); else notifyError(result.message, "No se pudo enviar el correo de prueba"); } catch (error) { if (!(error instanceof ConfigurationSaveCancelled)) notifyError(error, "No se pudo enviar el correo de prueba"); } finally { setBusyAction(null); } }
  async function runWorkerAction(action: WorkerGlobalAction, suppliedReason?: string): Promise<boolean> {
    if (busyAction !== null) return false;
    try {
      const labels = { pause: 'Pausar procesamiento', resume: 'Reanudar procesamiento', reload: 'Recargar configuración', 'restart-service': 'Solicitar reinicio' };
      const currentReason = workerReasons[action] ?? '';
      const reason = suppliedReason === undefined
        ? await confirmOperationReason('edit',
            { mode: workerReasonMode, requiredByApproval: false }, currentReason, value => setWorkerReason(action, value),
            { title: labels[action], message: `¿Quiere ${labels[action].toLowerCase()} del Worker?`, confirmLabel: labels[action] })
        : suppliedReason;
      if (reason === null || workerReasonMode === 'Required' && !reason.trim()) return false;
      setBusyAction(`worker-${action}`);
      if (workerDirty) await persistSettings({ silent: true, confirmed: true });
      const path = action === 'restart-service' ? '/api/executionqueue/control/restartservice' : `/api/executionqueue/control/${action}`;
      await api.post(path, { comment: reason });
      setWorkerReason(action, '');
      await refreshSnapshot(action === 'pause' ? 'Procesamiento pausado. Los trabajos en curso finalizarán de forma controlada.' : action === 'resume' ? 'Procesamiento reanudado.' : action === 'reload' ? 'La configuración fue recargada por el Worker.' : 'Solicitud de reinicio seguro enviada al servicio.');
      return true;
    } catch (error) {
      if (!(error instanceof ConfigurationSaveCancelled)) notifyError(error, 'No se pudo ejecutar la acción del Worker');
      return false;
    } finally { setBusyAction(null); }
  }
  async function runDemoAction(action: "load" | "activate" | "deactivate" | "remove") {
    const identifier = action === 'load' ? selectedTestDataSetIdentifier
      : action === 'remove' && removeTestDataSet ? removeTestDataSet.identifier : demo.setIdentifier;
    const definition = testDataSetsQuery.data?.find(set => set.identifier === identifier || (!identifier && set.isDefault));
    const labels = { load: 'Cargar', activate: 'Activar', deactivate: 'Desactivar', remove: 'Retirar' };
    setBusyAction(`demo-${action}`);
    try {
      if (action !== 'remove' && !await confirmFormSubmission('edit', {
        title: `${labels[action]} set de prueba`,
        message: `¿Quiere ${labels[action].toLowerCase()} el set «${definition?.name ?? demo.setName}»?`,
        confirmLabel: labels[action],
      })) return;
      const result = await api.post<DemoDataStatus>(`/api/configuration/demo/${action}`, {
        setIdentifier: definition?.isDefault ? '' : identifier,
      });
      setBaselineTestDataSetIdentifier(selectedTestDataSetIdentifier);
      testDataSelectionGuard.markSaved();
      setDialog(null); setRemoveTestDataSet(null);
      const pending = ['Queued', 'Scheduled', 'Running', 'Retry', 'Paused'].includes(result.operationStatus ?? '');
      // Refrescar el estado del set no descarta un borrador de configuración o Worker.
      await snapshotQuery.refetch();
      notifySuccess(pending
        ? `Se solicitó ${labels[action].toLowerCase()} el set «${result.setName}». El progreso se actualizará automáticamente.`
        : `Operación sobre el set «${result.setName}» completada.`);
    } catch (error) {
      notifyError(error, 'No se pudo ejecutar la acción sobre los datos de prueba');
    } finally { setBusyAction(null); }
  }
  async function resetDevelopmentDatabase() {
    if (busyAction !== null) return;
    setBusyAction('demo-reset-database');
    try {
      const result = await api.post<DevelopmentDatabaseResetResult>('/api/configuration/demo/reset-database');
      setSelectedTestDataSetIdentifier('');
      setBaselineTestDataSetIdentifier('');
      testDataSelectionGuard.markSaved();
      setDialog(null);
      setRemoveTestDataSet(null);
      queryClient.clear();
      await Promise.all([snapshotQuery.refetch(), testDataSetsQuery.refetch()]);
      notifySuccess(
        `Base de datos vaciada (${result.rowsDeleted.toLocaleString('es-AR')} registros eliminados). Se conservaron tu usuario administrador y los parámetros base.`
      );
    } catch (error) {
      notifyError(error, 'No se pudo vaciar la base de datos de desarrollo');
    } finally {
      setBusyAction(null);
    }
  }
  async function copyProcessAccountCommand() { const command = `powershell.exe -NoProfile -ExecutionPolicy Bypass -File "${processIdentities.maintenanceToolPath}" -Interactive`; try { await navigator.clipboard.writeText(command); notifySuccess("Comando administrativo copiado. Ejecútelo en PowerShell como administrador."); } catch { notifyInformation(`Ejecute como administrador: ${command}`); } }
  function requestDemoRemoval() { setRemoveTestDataSet({ identifier: demo.setIdentifier, name: demo.setName }); setDialog('remove-demo'); }
  function requestResetDatabase() { setDialog('reset-database'); }
  function closeDialog() {
    if (busyAction !== null) return;
    setDialog(null);
    setRemoveTestDataSet(null);
  }
  function openWorkerSettings() { setSearchParams({ section: 'worker' }); }
  function selectTestDataSet(identifier: string) {
    if (busyAction !== null || demo.isLoaded || demo.hasManagedRecords
      || ['Loading', 'Blocked', 'Retry', 'Paused'].includes(demo.status) || dialog === 'remove-demo' || dialog === 'reset-database') return;
    setSelectedTestDataSetIdentifier(identifier);
  }
  return { snapshotQuery, snapshot, notificationSettings, activeSection, canManageDirectory, canManageMail,
    canManageGovernance, canManageTestData, canOpenWorkerSection, navigation: systemSettingsNavigation.filter(section => section.id !== 'worker' || canOpenWorkerSection), draft, workerDraft, busyAction,
    workerReasonMode, workerReasons, settingsDirty, mailRecipient, selectedTemplate, dialog, isDirty, canSave, pendingWrite, demo,
    processIdentities, enabledQueues, importsQueueEnabled, totalConcurrency, setWorkerReason, setMailRecipient, setSelectedTemplate,
    selectSection, value, hasStoredValue, setValue, setBoolean, updateWorkerField, updateQueue, refreshSnapshot,
    refreshConfiguration, saveAll, testDirectory, testMail, runWorkerAction, runDemoAction, copyProcessAccountCommand,
    requestDemoRemoval, requestResetDatabase, closeDialog, openWorkerSettings,
    resetDevelopmentDatabase,
    testDataSetsQuery, selectedTestDataSetIdentifier, selectTestDataSet, removeTestDataSet, retentionReviewReceipt };
}
export type SystemSettingsController = ReturnType<typeof useSystemSettings>;
