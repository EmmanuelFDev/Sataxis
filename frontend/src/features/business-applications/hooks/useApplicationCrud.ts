import type { ApplicationRecord } from '../domain/businessApplicationTypes';
import { useEffect, useRef, useState, type SetStateAction } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { validatePersonFunctionDraft } from '@/shared/hooks/usePersonFunctionPolicy';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useAuth, useGrantedResourcePermissions, useRefreshResourcePermissionsWhileEditing } from '@/features/auth/AuthContext';
import { buildApplicationPatch, sameApplicationEditable, updateApplication } from '../api/businessApplicationUpdate';
import { api } from '../../../services/api';
import { type AnyRecord } from '../../../utils/display';
import type { AppDetail } from '../components/BusinessApplicationDetailPanels';
import type { ActionExecutionMode } from '../../access-approval-policy/domain/accessApprovalPolicyTypes';
import {
  appLabel,
  governedWorkActiveOf,
  businessProcessIdsOf,
  valueOf,
  type AppDraft,
  type ConfirmState,
} from '../domain/businessApplicationModel';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import {
  extractGovernedResultMetadata,
  useGovernedOperationToast,
} from '@/shared/governed-operations/GovernedOperationToastProvider';
import { confirmOperationReason, type OperationReasonPolicy } from '@/shared/governed-operations/confirmOperationReason';
import { approvalPreviewConfirmation, catalogApprovalMessage, type ApprovalPreview } from '@/shared/governed-operations/approvalPreview';
import { useTechnicalAccessReasonPolicies } from '@/features/functional-access/hooks/useTechnicalAccessReasonPolicies';
import { useBusinessApplicationReasonPolicies, type BusinessApplicationReasonOperation } from './useBusinessApplicationReasonPolicies';
import { canToggleConfiguredStatus, isActiveConfiguredStatus } from '@/shared/status/configuredStatus';
import { useApplicationRelations } from './useApplicationRelations';
import { validateApplicationDraft } from '../domain/applicationValidation';

interface ApplicationCrudOptions {
  detail: AppDetail | null;
  detailUnavailable?: boolean;
  deleteMode: ActionExecutionMode;
  setDetail: (detail: AppDetail | null) => void;
  setNotice: (message: string) => void;
  setConfirm: (state: ConfirmState | null) => void;
  loadList: () => Promise<void>;
  onSaved?: (application: AnyRecord) => void;
  onDeleted?: () => void;
  connectorDeleteMode?: ActionExecutionMode;
  connectorMap?: Map<string, AnyRecord>;
}

function combineReasonPolicies(policies: OperationReasonPolicy[]): OperationReasonPolicy {
  return {
    mode: policies.some(policy => policy.mode === 'Required') ? 'Required'
      : policies.some(policy => policy.mode === 'Optional') ? 'Optional' : 'Hidden',
    requiredByApproval: policies.some(policy => policy.requiredByApproval),
  };
}

function describeDraft(draft: AppDraft, baseline: (AnyRecord & { id: string }) | null | undefined, existingConnectorIds: string[]) {
  const payload = {
    code: draft.code.trim(), name: draft.name.trim(), businessProcessIds: draft.businessProcessIds,
    description: draft.description.trim(), criticality: draft.criticality, status: draft.status,
    functionalOwnerPersonId: draft.functionalOwnerPersonId || null,
    technicalOwnerPersonId: draft.technicalOwnerPersonId || null,
  };
  const patch = draft.id && baseline && baseline.id === draft.id ? buildApplicationPatch(baseline, payload) : null;
  const fields = Object.keys(patch?.changes ?? {});
  const operations: BusinessApplicationReasonOperation[] = draft.id ? [] : ['Create'];
  if (fields.some(field => field !== 'status')) operations.push('UpdateAttributes');
  if (fields.includes('status')) operations.push(payload.status === 'Active' ? 'Activate' : 'Deactivate');
  if (draft.id && draft.connectorIds && draft.originalConnectorIds
    && (draft.connectorIds.length !== draft.originalConnectorIds.length
      || draft.connectorIds.some(id => !draft.originalConnectorIds?.includes(id)))) operations.push('UpdateConnectors');
  if (draft.id && draft.connectorConfigurations?.some(config => existingConnectorIds.includes(config.connectorId)
    && config.externalApplicationIdentifier !== config.originalIdentifier)) operations.push('UpdateExternalIdentifier');

  const roles = draft.technicalRoles ?? [];
  const permissions = draft.technicalPermissions ?? [];
  const roleOperations = [...new Set(roles.flatMap(change => change.operationTypes))];
  const permissionOperations = [...new Set(permissions.flatMap(change => change.operationTypes))];
  const requiredPermissions = ['BusinessApplication.Read', ...operations.map(operation => `BusinessApplication.${operation}`)];
  if (roles.length) {
    requiredPermissions.push('TechnicalRole.Read', ...roleOperations.map(operation => `TechnicalRole.${operation}`));
    if (roles.some(change => change.configureOperations)) requiredPermissions.push('TechnicalRole.ConfigureOperations');
    if (roles.some(change => !change.id && change.definition
      && (change.definition.technicalPermissionIds.length || change.definition.roleRelations.length)))
      requiredPermissions.push('TechnicalRole.ChangeTechnicalComposition');
  }
  if (permissions.length) {
    requiredPermissions.push('TechnicalPermission.Read', ...permissionOperations.map(operation => `TechnicalPermission.${operation}`));
    if (permissions.some(change => change.configureOperations)) requiredPermissions.push('TechnicalPermission.ConfigureOperations');
  }
  return { payload, fields, operations, roles, permissions, roleOperations, permissionOperations, requiredPermissions };
}

export function useApplicationCrud({
  detail,
  detailUnavailable = false,
  deleteMode,
  setDetail,
  setNotice,
  loadList,
  onSaved,
  onDeleted,
}: ApplicationCrudOptions) {
  const queryClient = useQueryClient();
  const { refreshResourcePermissions } = useAuth();
  const grants = useGrantedResourcePermissions();
  const latestGrants = useRef(grants);
  latestGrants.current = grants;
  const { notifyError } = useToastNotification();
  const { trackOperation, runTrackedOperation } = useGovernedOperationToast();
  const resolveApplicationReasonPolicy = useBusinessApplicationReasonPolicies();
  const resolveTechnicalReasonPolicy = useTechnicalAccessReasonPolicies();
  const [appDraft, setAppDraftState] = useState<AppDraft | null>(null);
  const validationRequested = useRef(false);
  const [applicationValidationErrors, setApplicationValidationErrors] = useState(validateApplicationDraft(null));
  function setAppDraft(value: SetStateAction<AppDraft | null>) {
    setAppDraftState(value);
  }
  useEffect(() => {
    if (!appDraft) {
      validationRequested.current = false;
      setApplicationValidationErrors({});
      return;
    }
    if (validationRequested.current) setApplicationValidationErrors(validateApplicationDraft(appDraft));
  }, [appDraft]);
  const [statusChangingId, setStatusChangingId] = useState<string | null>(null);
  const changingStatus = useRef(false);
  const [savingApplication, setSavingApplication] = useState(false);
  const [applicationSaveError, setApplicationSaveErrorState] = useState('');
  function setApplicationSaveError(message: string) {
    setApplicationSaveErrorState(message);
    if (message) notifyError(message);
  }
  const savingRef = useRef(false);
  const { prepareConnectorChanges } = useApplicationRelations({
    draft: appDraft, setDraft: setAppDraft,
  });
  // La apertura por ID expone una ficha provisional sin versión. No congelarla
  // como base cuando la lectura completa y el inicio de edición llegan juntos.
  const baselineApplication = detail?.application?.rowVersion ? detail.application : undefined;
  const { baseline, acceptSaved } = useEditBaseline(baselineApplication as (AnyRecord & { id: string }) | undefined,
    { isEditing: Boolean(appDraft?.id) });
  const draftChanges = appDraft ? describeDraft(appDraft, baseline, (detail?.links ?? []).map(link => link.connectorId)) : null;
  const draftPermissionDenied = draftChanges?.requiredPermissions.some(key => !grants?.includes(key)) ?? false;
  useRefreshResourcePermissionsWhileEditing(appDraft !== null);

  function acceptApplicationRelationReload(fresh: AnyRecord) {
    if (!appDraft?.id || !baseline || baseline.id !== fresh.id || appDraft.id !== fresh.id) return;
    // Un subrecurso guardado puede avanzar la versión del agregado. Sólo aceptar
    // esa versión si ningún campo editable cambió mientras mantenemos el borrador.
    // Un cambio remoto conserva la base original y será detectado como conflicto.
    if (sameApplicationEditable(baseline, fresh)) {
      acceptSaved(fresh as AnyRecord & { id: string });
    }
  }

  function buildAppDraft(app?: AnyRecord): AppDraft {
    return {
      id: app?.id ? String(app.id) : undefined,
      code: valueOf(app, 'code'),
      name: valueOf(app, 'name'),
      businessProcessIds: businessProcessIdsOf(app),
      connectorIds: app?.id ? undefined : [],
      originalConnectorIds: undefined,
      connectorConfigurations: undefined,
      description: valueOf(app, 'description'),
      criticality: valueOf(app, 'criticality') || 'Medium',
      status: valueOf(app, 'status') || 'Active',
      functionalOwnerPersonId: valueOf(app, 'functionalOwnerPersonId'),
      technicalOwnerPersonId: valueOf(app, 'technicalOwnerPersonId'),
      reason: '',
    };
  }

  async function saveApplication() {
    if (!appDraft || !draftChanges || draftPermissionDenied || savingRef.current) return false;
    setApplicationSaveError('');
    validationRequested.current = true;
    const validationErrors = validateApplicationDraft(appDraft);
    setApplicationValidationErrors(validationErrors);
    if (Object.keys(validationErrors).length > 0) return false;
    if (appDraft.id && (detailUnavailable || governedWorkActiveOf(detail?.application))) {
      setApplicationSaveError('La Aplicación no está disponible o tiene trabajo pendiente. Se conserva el borrador.');
      return false;
    }
    const { payload, fields, operations, roles, permissions, roleOperations, permissionOperations, requiredPermissions } = draftChanges;
    savingRef.current = true;
    setSavingApplication(true);
    try {
      if (appDraft.id && (!baseline || String(baseline.id) !== appDraft.id))
        throw new Error('Falta la base original de la Aplicación. Cierre la edición y vuelva a abrirla.');
      const connectorChanges = await prepareConnectorChanges();
      const technicalChanges = permissions.length + roles.length;
      if (!appDraft.id || fields.some(field => field === 'status' || field === 'technicalOwnerPersonId' || field === 'functionalOwnerPersonId')) {
        await validatePersonFunctionDraft({ entityType: 'BusinessApplication', entityId: appDraft.id,
          functions: { TechnicalOwner: payload.technicalOwnerPersonId, FunctionalOwner: payload.functionalOwnerPersonId }, status: payload.status });
      }
      const policies: OperationReasonPolicy[] = [];
      if (operations.length) {
        const policy = resolveApplicationReasonPolicy(operations);
        if (!policy) return false;
        policies.push(policy);
      }
      if (roleOperations.length) {
        const policy = resolveTechnicalReasonPolicy('technicalRole', roleOperations);
        if (!policy) return false;
        policies.push(policy);
      }
      if (permissionOperations.length) {
        const policy = resolveTechnicalReasonPolicy('technicalPermission', permissionOperations);
        if (!policy) return false;
        policies.push(policy);
      }
      if (!policies.length) { setApplicationSaveError('No hay cambios para guardar.'); return false; }
      const combinedPolicy = combineReasonPolicies(policies);
      const message = connectorChanges?.removed.length
        ? '¿Querés guardar la Aplicación y quitar los Conectores seleccionados? Los vínculos seguirán vigentes hasta que se aplique el cambio.'
        : appDraft.id ? '¿Querés guardar los cambios de la Aplicación?' : '¿Querés crear la Aplicación?';
      const application = { ...payload, connectorIds: appDraft.connectorIds ?? null,
        certificationFrequency: baseline?.certificationFrequency ?? 'OnDemand' };
      const changes = {
        permissions: permissions.map(({ key, id, operation, rowVersion, definition }) => ({ key, id, operation, rowVersion, definition })),
        roles: roles.map(({ key, id, operation, rowVersion, definition }) => ({ key, id, operation, rowVersion, definition })),
        connectorConfigurations: (appDraft.connectorConfigurations ?? []).map(({ originalIdentifier: _original, ...configuration }) => configuration),
        originalConnectorIds: appDraft.originalConnectorIds ?? null,
      };
      const definitionPath = appDraft.id ? `/api/applications/${appDraft.id}/definition` : '/api/applications/definition';
      const approvalPreview = combinedPolicy.requiredByApproval
        ? await api.post<ApprovalPreview>(`${definitionPath}/approval-preview`, {
            application, rowVersion: appDraft.id ? baseline!.rowVersion : null, reason: null, ...changes,
          }, { query: true })
        : undefined;
      const reason = await confirmOperationReason(appDraft.id ? 'edit' : 'create',
        combinedPolicy, appDraft.reason,
        value => setAppDraft(current => current ? { ...current, reason: value } : current), {
          message: approvalPreview ? approvalPreviewConfirmation(approvalPreview, message)?.message ?? message : message,
          title: appDraft.id ? 'Confirmar cambios de Aplicación' : 'Confirmar alta de Aplicación',
          confirmLabel: appDraft.id ? 'Guardar' : 'Crear', cancelLabel: 'Volver',
        });
      if (reason === null) return false;
      const refreshed = await refreshResourcePermissions();
      const available = refreshed?.resourcePermissionKeys ?? latestGrants.current;
      if (requiredPermissions.some(key => !available?.includes(key))) return false;
      let saved: ApplicationRecord;
      if (technicalChanges || connectorChanges || appDraft.connectorConfigurations?.length) {
        const result = await api.raw<{ application: ApplicationRecord; pendingChanges: number }>(
          definitionPath, {
            method: appDraft.id ? 'PUT' : 'POST', body: JSON.stringify(appDraft.id
              ? { ...application, rowVersion: baseline!.rowVersion, operationReason: reason.trim() || null, ...changes }
              : { application, rowVersion: null, reason: reason.trim() || null, ...changes }),
          });
        saved = result.application;
      } else saved = appDraft.id ? await updateApplication(baseline!, payload, reason.trim() || null)
        : await api.create<ApplicationRecord>('applications', { ...payload, operationReason: reason.trim() || null,
          connectorIds: appDraft.connectorIds, certificationFrequency: 'OnDemand' });
      const isCreate = !appDraft.id;
      const appDisplayName = String(payload.name || saved.name || '').trim();
      acceptSaved(saved as AnyRecord & { id: string });
      validationRequested.current = false;
      setApplicationValidationErrors({});
      setAppDraft(null);
      setDetail(null);
      setNotice('');
      const meta = extractGovernedResultMetadata(saved, String(saved.id ?? appDraft.id ?? ''));
      trackOperation({
        kind: 'application',
        action: isCreate ? 'create' : 'update',
        entityId: String(saved.id ?? meta.entityId ?? ''),
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: appDisplayName,
      });
      onSaved?.(saved);
      try {
        await Promise.all([
          queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.businessApplications.keys.domain, refetchType: 'none' }),
          invalidateOrganizationCatalogs(queryClient, ['technicalRoles', 'technicalPermissions']),
          ...(technicalChanges ? [
            queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.technicalRoles.keys.domain }),
            queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.technicalPermissions.keys.domain }),
            queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.technicalAccessResources.keys.domain }),
          ] : []),
          ...(connectorChanges || !appDraft.id ? [
            queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.connectors.keys.select, refetchType: 'none' }),
          ] : []),
        ]);
        await loadList();
      }
      catch (error) { notifyError(error, 'La Aplicación se guardó, pero no se pudo actualizar el listado'); }
      return true;
    } catch (err) {
      const message = err instanceof Error ? err.message : 'No se pudo guardar la aplicación.';
      setApplicationSaveError(message);
      return false;
    } finally {
      savingRef.current = false;
      setSavingApplication(false);
    }
  }

  async function deleteApplication(target?: AppDetail['application']) {
    let application = target ?? detail?.application;
    if (!application) return;
    // La apertura por ruta puede comenzar con sólo el identificador. Resolver
    // el nombre antes de confirmar, nunca después de solicitar la baja.
    if (!valueOf(application, 'name', 'code')) {
      try {
        application = await api.get<AnyRecord>('applications', String(application.id));
      } catch (error) {
        notifyError(error, 'No se pudo cargar el nombre de la Aplicación para confirmar su eliminación');
        return;
      }
    }
    const applicationLabel = valueOf(application, 'name', 'code');
    if (!applicationLabel) {
      notifyError('No se pudo identificar la Aplicación por su nombre o código.');
      return;
    }
    if (governedWorkActiveOf(application)) {
      notifyError('La Aplicación ya tiene un cambio gobernado en curso.');
      return;
    }
    const governed = deleteMode === 'Governed';
    const policy = resolveApplicationReasonPolicy(['Delete']);
    if (!policy) return;
    try {
        const applicationId = application?.id ? String(application.id) : '';
        if (!applicationId) throw new Error('La Aplicación no tiene un identificador válido.');
        const message = await catalogApprovalMessage(policy.requiredByApproval, 'BusinessApplication', applicationId, 'Delete',
          governed ? `Se solicitará la eliminación de «${applicationLabel}». Seguirá vigente hasta que el Worker aplique la tarea.`
            : `Se eliminará lógicamente «${applicationLabel}».`);
        const reason = await confirmOperationReason('edit', policy, '', () => {}, {
          title: 'Eliminar Aplicación', message, confirmLabel: 'Eliminar', cancelLabel: 'Cancelar',
        });
        if (reason === null) return;
        const result = await runTrackedOperation(
          api.raw<unknown>(`/api/applications/${applicationId}`, {
            method: 'DELETE', body: JSON.stringify({ operationReason: reason.trim() || null }),
          }),
          {
            kind: 'application',
            action: 'delete',
            entityId: applicationId,
            itemLabel: applicationLabel,
            errorTitle: 'No se pudo eliminar la Aplicación',
          },
        );
        if (result === false) return;
        // La ficha deja de observar una entidad que el Worker puede eliminar
        // de inmediato. La respuesta de la baja informa el estado de gobierno.
        setDetail(null);
        onDeleted?.();
        setNotice('');
        try {
          await invalidateOrganizationCatalogs(queryClient, ['technicalRoles', 'technicalPermissions']);
          await loadList();
        } catch (error) {
          notifyError(error, 'La baja se registró, pero no se pudo actualizar el listado');
        }
    } catch (error) { notifyError(error); }
  }

  async function toggleApplicationStatus(application: AnyRecord) {
    if (changingStatus.current) return;
    if (governedWorkActiveOf(application)) {
      notifyError('La Aplicación tiene un cambio gobernado en curso y no puede cambiar de estado.');
      return;
    }
    const configuredStatus = valueOf(application, 'status');
    if (!canToggleConfiguredStatus(configuredStatus)) {
      notifyError('El estado configurado de la Aplicación no admite la acción rápida Activar/Desactivar.');
      return;
    }
    const activate = !isActiveConfiguredStatus(configuredStatus);
    const policy = resolveApplicationReasonPolicy([activate ? 'Activate' : 'Deactivate']);
    if (!policy) return;
    changingStatus.current = true;
    try {
      const message = await catalogApprovalMessage(policy.requiredByApproval, 'BusinessApplication', String(application.id),
        activate ? 'Activate' : 'Deactivate', `¿Querés ${activate ? 'activar' : 'desactivar'} la Aplicación «${appLabel(application)}»?`,
        valueOf(application, 'rowVersion') || undefined);
      const reason = await confirmOperationReason('edit', policy, '', () => {}, {
        message, confirmLabel: activate ? 'Activar' : 'Desactivar', cancelLabel: 'Cancelar',
      });
      if (reason === null) return;
      setStatusChangingId(String(application.id));
      const result = await runTrackedOperation(
        updateApplication(application, { status: activate ? 'Active' : 'Inactive' }, reason.trim() || null),
        {
          kind: 'application',
          action: activate ? 'activate' : 'deactivate',
          entityId: String(application.id),
          itemLabel: appLabel(application),
          errorTitle: activate
            ? 'No se pudo solicitar la activación de la Aplicación'
            : 'No se pudo solicitar la desactivación de la Aplicación',
        },
      );
      if (result === false) return;
      setNotice('');
      await invalidateOrganizationCatalogs(queryClient, ['technicalRoles', 'technicalPermissions']);
      await loadList();
    } catch {
      // notifyPromise presenta el error autoritativo y conserva un único feedback por intento.
    } finally {
      changingStatus.current = false;
      setStatusChangingId(null);
    }
  }

  return {
    appDraft,
    setAppDraft,
    buildAppDraft,
    saveApplication,
    savingApplication,
    draftPermissionDenied,
    applicationSaveError,
    applicationValidationErrors,
    clearApplicationSaveError: () => setApplicationSaveError(''),
    acceptApplicationRelationReload,
    toggleApplicationStatus,
    statusChangingId,
    deleteApplication,
  };
}
