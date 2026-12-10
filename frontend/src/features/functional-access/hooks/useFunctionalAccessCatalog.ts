import { requestTechnicalRoleModel } from '@/features/functional-access/technicalRoleModelApi';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import {
  extractGovernedResultMetadata,
  useGovernedOperationToast,
} from '@/shared/governed-operations/GovernedOperationToastProvider';
import { type TechnicalAccessTableItem } from '@/features/catalog/technicalAccessTableTypes';
import { useEffect, useMemo, useRef, useState } from 'react';
import { buildTechnicalRolePatch } from '../technicalRoleUpdate';
import { buildTechnicalPermissionPatch } from '../technicalPermissionUpdate';
import { useTechnicalAccessReasonPolicies } from './useTechnicalAccessReasonPolicies';
import { hasCustomTechnicalPermissionOperations, hasCustomTechnicalRoleOperations, technicalAccessDraftRequirements } from '../technicalAccessDraftPermissions';
import { useGrantedResourcePermissions, useRefreshResourcePermissionsWhileEditing } from '@/features/auth/AuthContext';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { approvalPreviewConfirmation, type ApprovalPreview } from '@/shared/governed-operations/approvalPreview';
import type { FormEvent, SetStateAction } from 'react';
import { isCancelledError, useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { functionalAccessSchema } from '../functionalAccessValidation';
import { useTechnicalAccessTableQuery } from './useTechnicalAccessTableQuery';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { emptyFunctionalAccessForm, type FunctionalAccessFormValues } from '../functionalAccessFormValues';
import type { EnterpriseLookupItem } from '../../catalog/EnterpriseLookupPicker';
import {
  type TechnicalAccessItem,
} from '../../catalog/technicalAccessTypes';
import { getTechnicalAccessCatalogItemsByIds } from '../../catalog/technicalAccessRepository';
import { api } from '../../../services/api';
import { isQueryCancellation } from '@/services/queryCancellation';
import {
  emptyOperations,
  emptyRoleOperations,
  emptyTechnicalAccessResource,
  lookupFunctionalAccess,
} from '../functionalAccessModel';
import type {
  TechnicalAccessEntityKind,
  FunctionalAccessView,
  Mode,
  TechnicalPermissionDraft,
  TechnicalPermissionModel,
  TechnicalRoleDraft,
  TechnicalRoleModel,
  TechnicalRoleOperationModel,
  TechnicalRoleResolutionPreview,
} from '../functionalAccessTypes';
import {
  defaultTechnicalAccessResourceType,
} from '../../../shared/constants/technicalAccessResourceTypes';
import { EntityId } from '@/shared/entityId';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { buildTechnicalPermissionDefinition, buildTechnicalRoleDefinition } from '../functionalAccessDefinitions';
import type { FunctionalAccessDraftSession } from '../functionalAccessDraftSession';
import { confirmFormSubmission } from '@/shared/forms/confirmFormSubmission';
import {
  canToggleConfiguredStatus,
  isActiveConfiguredStatus,
} from '@/shared/status/configuredStatus';

type ConnectorTechnicalCapabilities = { connectorType: string; supportedActions: string[] };
type ConnectorOperationDefault = {
  operationType: TechnicalRoleOperationModel['operationType'];
  executionMode: 'Automatic' | 'Unavailable';
  commandTemplate?: string | null;
  timeoutSeconds: number;
  maxRetries: number;
  idempotencyMode: string;
  source: string;
  supportsCommandTemplate: boolean;
  executorKind: string;
};

function activeDirectoryGroupReference(value: string) {
  return value
    .replace(/^AD:GROUPS:/i, '')
    .replace(/^AD:/i, '')
    .trim();
}

function enterpriseId(item?: EnterpriseLookupItem): EntityId | null {
  const value = item?.id;
  return value ? (value ?? '') : null;
}

export function useFunctionalAccessCatalog(
  initialView: FunctionalAccessView,
  options: {
    isEditing?: boolean;
    onIsEditingChange?: (value: boolean) => void;
    catalogEnabled?: boolean;
    initialPageSize?: number;
    onSaved?: () => Promise<void>;
    draftSession?: FunctionalAccessDraftSession;
  } = {}
) {
  const { notifySuccess, notifyError } = useToastNotification();
  const { trackOperation } = useGovernedOperationToast();
  const queryClient = useQueryClient();
  const loadSequence = useRef(0);
  const connectorSequence = useRef(0);
  const previewSequence = useRef(0);
  const definitionCancellation = useRef<AbortController | null>(null);
  const connectorCancellation = useRef<AbortController | null>(null);
  const previewCancellation = useRef<AbortController | null>(null);
  useEffect(() => () => {
    definitionCancellation.current?.abort();
    connectorCancellation.current?.abort();
    previewCancellation.current?.abort();
    ++loadSequence.current; ++connectorSequence.current; ++previewSequence.current;
  }, []);
  const statusInProgress = useRef(false);
  const reasonInProgress = useRef(false);
  const [requestingReason, setRequestingReason] = useState(false);
  const roleBaseline = useRef<TechnicalRoleModel | null>(null);
  const permissionBaseline = useRef<TechnicalPermissionModel | null>(null);
  const initialKind: TechnicalAccessEntityKind =
    initialView === 'technicalpermissions' ? 'technicalPermission' : 'technicalRole';
  const [kind, setKind] = useState<TechnicalAccessEntityKind>(initialKind);
  const resolveReasonPolicy = useTechnicalAccessReasonPolicies();
  const [mode, setMode] = useState<Mode>('blank');
  const [selectedId, setSelectedId] = useState<EntityId | null>(null);
  const table = useTechnicalAccessTableQuery(kind, {
    enabled: options.catalogEnabled !== false,
    initialPageSize: options.initialPageSize,
  });
  const { catalog, page, setPage, pageSize, setPageSize, search, setSearch, sort, changeSort, statusFilter, setStatusFilter, pages } = table;
  const [rowVersion, setRowVersion] = useState('');
  const [definitionItem, setDefinitionItem] = useState<TechnicalAccessTableItem | null>(null);
  const [loadError, setLoadError] = useState('');
  const [connectorLoading, setConnectorLoading] = useState(false);
  const [initialValues, setInitialValues] = useState(emptyFunctionalAccessForm);
  const grants = useGrantedResourcePermissions();
  const latestGrants = useRef(grants);
  latestGrants.current = grants;
  const baselineStatus = kind === 'technicalRole' ? roleBaseline.current?.status : permissionBaseline.current?.status;
  const submittingCreation = mode === 'create' || baselineStatus === 'Pending';

  function describeDraft(values: FunctionalAccessFormValues) {
    if (kind === 'technicalRole') {
      const definition = buildTechnicalRoleDefinition(values, rowVersion);
      const patch = mode === 'create' ? null : buildTechnicalRolePatch(roleBaseline.current ?? {}, definition, rowVersion, definition.reason);
      const requirements = technicalAccessDraftRequirements(kind, definition.status, patch?.changes ?? {}, submittingCreation,
        submittingCreation ? hasCustomTechnicalRoleOperations(definition.operations) : patch?.changes.operations !== undefined,
        definition.technicalPermissionIds.length > 0 || definition.roleRelations.length > 0);
      return { definition, patch, ...requirements };
    }
    const definition = buildTechnicalPermissionDefinition(values, rowVersion);
    const patch = mode === 'create' ? null : buildTechnicalPermissionPatch(permissionBaseline.current ?? {}, definition, rowVersion, definition.reason);
    const requirements = technicalAccessDraftRequirements(kind, definition.status, patch?.changes ?? {}, submittingCreation,
      submittingCreation ? hasCustomTechnicalPermissionOperations(definition.operations) : patch?.changes.operations !== undefined);
    return { definition, patch, ...requirements };
  }

  function canSubmitDraft(values: FunctionalAccessFormValues) {
    if (options.draftSession) return true;
    const available = latestGrants.current;
    try {
      return describeDraft(values).requiredPermissions.every(key => available?.includes(key));
    } catch {
      // Una definición incompleta conserva su validación de campos cuando se intenta guardar.
      const { requiredPermissions } = technicalAccessDraftRequirements(kind, '', {}, submittingCreation, false);
      return requiredPermissions.every(key => available?.includes(key));
    }
  }

  const form = useEditableForm<FunctionalAccessFormValues>({
    initialValues,
    schema: useMemo(() => functionalAccessSchema(kind), [kind]),
    mode: mode === 'create' ? 'create' : 'edit',
    isEditing: options.isEditing,
    onIsEditingChange: options.onIsEditingChange,
    canSubmit: canSubmitDraft,
    onSubmit: async (values) => {
      const reason = kind === 'technicalRole' ? values.technicalRoleDraft.reason : values.technicalPermissionDraft.reason;
      if (!(await save(undefined, reason))) throw new Error('No se pudo guardar la definición.');
    },
  });
  const refreshResourcePermissions = useRefreshResourcePermissionsWhileEditing(!options.draftSession
    && (mode === 'create' || mode === 'view' && form.isEditing));
  const savePermissionDenied = (mode === 'create' || form.isDirty) && !canSubmitDraft(form.formData);
  const {
    technicalRoleDraft,
    technicalPermissionDraft,
    technicalRolePermissions,
    includedTechnicalRoles,
    technicalPlatform,
    application,
    connector,
  } = form.formData;
  function setField<K extends keyof FunctionalAccessFormValues>(
    key: K,
    action: SetStateAction<FunctionalAccessFormValues[K]>
  ) {
    form.clearErrors();
    form.setFormData((value) => ({
      ...value,
      [key]:
        typeof action === 'function'
          ? (action as (current: FunctionalAccessFormValues[K]) => FunctionalAccessFormValues[K])(value[key])
          : action,
    }));
  }
  const setTechnicalRoleDraft = (value: SetStateAction<TechnicalRoleDraft>) => setField('technicalRoleDraft', value);
  const setTechnicalPermissionDraft = (value: SetStateAction<TechnicalPermissionDraft>) =>
    setField('technicalPermissionDraft', value);
  const setTechnicalRolePermissions = (value: SetStateAction<TechnicalAccessItem[]>) =>
    setField('technicalRolePermissions', value);
  const setIncludedTechnicalRoles = (value: SetStateAction<TechnicalAccessItem[]>) =>
    setField('includedTechnicalRoles', value);
  const setApplication = (value: EnterpriseLookupItem[]) => setField('application', value);
  const setConnector = (value: EnterpriseLookupItem[]) => setField('connector', value);
  const [technicalPermissionRoles, setTechnicalPermissionRoles] = useState<TechnicalAccessItem[]>([]);
  const [impactedPeople, setImpactedPeople] = useState(0);
  const [pendingChanges, setPendingChanges] = useState(0);
  const [loading, setLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [notice, setNotice] = useState('');
  const [error, setError] = useState('');
  const [modelChangeTaskId, setModelChangeTaskId] = useState<EntityId | null>(null);
  const [statusChangingId, setStatusChangingId] = useState<EntityId | null>(null);
  const [technicalRolePreview, setTechnicalRolePreview] = useState<TechnicalRoleResolutionPreview | null>(null);
  useEffect(() => {
    definitionCancellation.current?.abort();
    connectorCancellation.current?.abort();
    previewCancellation.current?.abort();
    setKind(initialView === 'technicalpermissions' ? 'technicalPermission' : 'technicalRole');
    setMode('blank');
    setSelectedId(null);
    setModelChangeTaskId(null);
  }, [initialView]);
  useEffect(() => {
    ++previewSequence.current;
    previewCancellation.current?.abort();
    setTechnicalRolePreview(null);
  }, [technicalRoleDraft, technicalRolePermissions, includedTechnicalRoles]);
  const domain = kind === 'technicalRole' ? DOMAIN_QUERIES.technicalRoles : DOMAIN_QUERIES.technicalPermissions;
  const detailQuery = useQuery<TechnicalRoleModel | TechnicalPermissionModel>({
    ...domain.item,
    queryKey: [...domain.keys.item(selectedId ?? ''), 'definition'],
    enabled: !options.draftSession && mode === 'view' && Boolean(selectedId) && !loading,
    queryFn: ({ signal }) => kind === 'technicalRole'
      ? requestTechnicalRoleModel(`/api/technicalaccessmodels/technicalroles/${selectedId}`, { signal }, signal)
      : api.raw<TechnicalPermissionModel>(`/api/technicalaccessmodels/technicalpermissions/${selectedId}`, { signal }),
    meta: governedOperationItemQueryMeta<TechnicalRoleModel | TechnicalPermissionModel>(
      kind === 'technicalRole' ? 'TechnicalRole' : 'TechnicalPermission',
    ),
    refetchOnMount: 'always',
    refetchOnWindowFocus: false,
    refetchInterval: current => governedOperationFallbackInterval(visibleEntityOperations(current.state.data)),
    refetchIntervalInBackground: false,
    retry: false,
  });
  const governedOperations = detailQuery.data?.id === selectedId ? detailQuery.data.governedOperations ?? [] : [];
  const pendingOperations = detailQuery.data?.id === selectedId ? visibleEntityOperations(detailQuery.data) : [];
  const definitionBlocked = Boolean(modelChangeTaskId || governedOperations.some(hasActiveGovernedOperationWork)
    || (mode === 'view' && detailQuery.isError));
  useEffect(() => {
    const current = detailQuery.data;
    if (!current || current.id !== selectedId || mode !== 'view') return;
    setModelChangeTaskId(current.modelChangeTaskId ?? null);
    setPendingChanges(current.pendingChanges ?? 0);
    const baseline = kind === 'technicalRole' ? roleBaseline.current : permissionBaseline.current;
    if (!loading && !saving && !form.isDirty && !form.isEditing && baseline && baseline.rowVersion !== current.rowVersion)
      void open({ id: current.id }, true);
  }, [detailQuery.data, selectedId, mode, loading, saving, form.isDirty, form.isEditing, kind]);
  useEffect(() => {
    if (definitionItem?.id !== selectedId) return;
    if (detailQuery.error) {
      if (isCancelledError(detailQuery.error) || isQueryCancellation(detailQuery.error)) return;
      setLoadError(detailQuery.error instanceof Error ? detailQuery.error.message : 'No se pudo actualizar la definición.');
      notifyError(detailQuery.error, 'No se pudo actualizar la definición');
    }
    else if (detailQuery.isSuccess) setLoadError('');
  }, [definitionItem?.id, detailQuery.error, detailQuery.isSuccess, notifyError, selectedId]);
  function clearSelection() {
    ++loadSequence.current;
    definitionCancellation.current?.abort();
    connectorCancellation.current?.abort();
    previewCancellation.current?.abort();
    setMode('blank');
    setSelectedId(null);
    setModelChangeTaskId(null);
  }
  const selectedItem = useMemo(() => catalog.items.find((item) => item.id === selectedId), [catalog.items, selectedId]);
  const refresh = table.refresh;
  function changeKind(next: TechnicalAccessEntityKind) {
    ++loadSequence.current;
    ++connectorSequence.current;
    definitionCancellation.current?.abort();
    connectorCancellation.current?.abort();
    previewCancellation.current?.abort();
    setKind(next);
    setMode('blank');
    setSelectedId(null);
    setModelChangeTaskId(null);
    setTechnicalPermissionRoles([]);
    setSearch('');
    setPage(1);
    setNotice('');
    setError('');
  }
  function createNew(initialApplication?: EnterpriseLookupItem) {
    ++loadSequence.current;
    ++connectorSequence.current;
    ++previewSequence.current;
    definitionCancellation.current?.abort();
    connectorCancellation.current?.abort();
    previewCancellation.current?.abort();
    setConnectorLoading(false);
    setLoadError('');
    roleBaseline.current = null;
    permissionBaseline.current = null;
    const next = emptyFunctionalAccessForm();
    if (initialApplication) {
      next.application = [initialApplication];
      next.technicalRoleDraft.businessApplicationId = enterpriseId(initialApplication);
      next.technicalRoleDraft.materializationMode = 'PlatformEntitlement';
      next.technicalRoleDraft.defaultTargetScope = 'RoleOnly';
      next.technicalRoleDraft.operations = emptyRoleOperations();
      next.technicalPermissionDraft.businessApplicationId = enterpriseId(initialApplication);
    }
    setInitialValues(next);
    form.setFormData(next);
    setModelChangeTaskId(null);
    setMode('create');
    setSelectedId(null);
    setRowVersion('');
    setTechnicalPermissionRoles([]);
    setImpactedPeople(0);
    setPendingChanges(0);
    setNotice('');
    setError('');
    setLoading(false);
  }
  async function open(item: Pick<TechnicalAccessItem, 'id' | 'technicalPlatformId'>, useCached = false) {
    const request = ++loadSequence.current;
    ++connectorSequence.current;
    ++previewSequence.current;
    definitionCancellation.current?.abort();
    connectorCancellation.current?.abort();
    previewCancellation.current?.abort();
    const controller = new AbortController();
    definitionCancellation.current = controller;
    setConnectorLoading(false);
    setLoadError('');
    const next = emptyFunctionalAccessForm();
    let nextVersion = '',
      nextImpacted = 0,
      nextPending = 0;
    let nextTask: EntityId | null = null;
    let nextRoles: TechnicalAccessItem[] = [];
    let nextRoleModel: TechnicalRoleModel | null = null;
    let nextPermissionModel: TechnicalPermissionModel | null = null;
    function assign<K extends keyof FunctionalAccessFormValues>(
      key: K,
      action: SetStateAction<FunctionalAccessFormValues[K]>
    ) {
      next[key] =
        typeof action === 'function'
          ? (action as (current: FunctionalAccessFormValues[K]) => FunctionalAccessFormValues[K])(next[key])
          : action;
    }
    setMode('view');
    setSelectedId(item.id);
    setLoading(true);
    setError('');
    setNotice('');
    setTechnicalPermissionRoles([]);
    // La apertura tiene su propia vida útil. Una invalidación del detalle visible
    // no puede cancelar la lectura que establece el borrador y su versión.
    try {
      if (kind === 'technicalRole') {
        const key = [...DOMAIN_QUERIES.technicalRoles.keys.item(item.id), 'definition'];
        const model = (options.draftSession?.model as TechnicalRoleModel | undefined)
          ?? (useCached ? queryClient.getQueryData<TechnicalRoleModel>(key) : undefined)
          ?? await requestTechnicalRoleModel(`/api/technicalaccessmodels/technicalroles/${item.id}`, { signal: controller.signal });
        controller.signal.throwIfAborted();
        nextRoleModel = structuredClone(model);
        const includedRoles = model.includedRoles ?? model.includedTechnicalRoles ?? [];
        const roleRelations = model.roleRelations?.length
          ? model.roleRelations
          : includedRoles.map((role) => ({
              contributingTechnicalRoleId: role.id,
              role,
            }));
        assign('technicalRoleDraft', {
          code: model.code,
          name: model.name,
          action: model.action, accessRight: model.accessRight, allowedActions: model.allowedActions ?? [],
          materializationMode: model.materializationMode ?? 'LogicalContainer',
          defaultTargetScope: model.defaultTargetScope ?? 'ContentsOnly',
          technicalPlatformId: model.technicalPlatformId,
          businessApplicationId: model.businessApplicationId,
          connectorId: model.connectorId,
          accessMechanismId: model.accessMechanismId,
          technicalAccessResourceId: model.technicalAccessResourceId ?? null,
          resource: model.resource ?? emptyTechnicalAccessResource(),
          description: model.description,
          criticality: model.criticality,
          status: model.status,
          operations:
            model.materializationMode === 'PlatformEntitlement' ? (model.operations ?? emptyRoleOperations()) : [],
          roleRelations,
          reason: '',
        });
        assign('technicalRolePermissions', model.technicalPermissions ?? []);
        assign('includedTechnicalRoles', includedRoles);
        const [technicalPlatforms, applications, connectors] = await Promise.all([
          lookupFunctionalAccess('technicalplatforms', model.technicalPlatformId, controller.signal),
          options.draftSession ? Promise.resolve([options.draftSession.application]) : lookupFunctionalAccess('applications', model.businessApplicationId, controller.signal),
          lookupFunctionalAccess('connectors', model.connectorId, controller.signal),
        ]);
        assign('technicalPlatform', technicalPlatforms);
        assign('application', applications);
        assign('connector', connectors);
        nextTask = model.modelChangeTaskId ?? null;
        nextVersion = model.rowVersion ?? '';
        nextImpacted = model.impactedPeople ?? 0;
        nextPending = model.pendingChanges ?? 0;
      } else {
        const key = [...DOMAIN_QUERIES.technicalPermissions.keys.item(item.id), 'definition'];
        const model = (options.draftSession?.model as TechnicalPermissionModel | undefined)
          ?? (useCached ? queryClient.getQueryData<TechnicalPermissionModel>(key) : undefined)
          ?? await api.raw<TechnicalPermissionModel>(`/api/technicalaccessmodels/technicalpermissions/${item.id}`, { signal: controller.signal });
        controller.signal.throwIfAborted();
        nextPermissionModel = structuredClone(model);
        assign('technicalPermissionDraft', {
          code: model.code,
          name: model.name,
          businessApplicationId: model.businessApplicationId,
          connectorId: model.connectorId,
          technicalAccessResourceId: model.technicalAccessResourceId,
          resource: model.resource,
          action: model.action,
          accessRight: model.accessRight,
          accessMechanismId: model.accessMechanismId,
          description: model.description,
          criticality: model.criticality,
          status: model.status,
          reason: '',
          operations: model.operations ?? emptyOperations(),
          allowedActions: model.allowedActions ?? [],
        });
        const [technicalPlatforms, applications, connectors, roles] = await Promise.all([
          lookupFunctionalAccess('technicalplatforms', model.technicalPlatformId, controller.signal),
          options.draftSession ? Promise.resolve([options.draftSession.application]) : lookupFunctionalAccess('applications', model.businessApplicationId, controller.signal),
          lookupFunctionalAccess('connectors', model.connectorId, controller.signal),
          getTechnicalAccessCatalogItemsByIds('technicalroles', model.technicalRoleIds ?? [], controller.signal),
        ]);
        assign('technicalPlatform', technicalPlatforms);
        assign('application', applications);
        assign('connector', connectors);
        nextRoles = roles;
        if (model.action === 'AdGroupMembership')
          assign('technicalPermissionDraft', (value) => {
            const reference = activeDirectoryGroupReference(
              value.resource.externalReference || value.resource.resourcePath
            );
            return {
              ...value,
              resource: {
                ...value.resource,
                resourceType: defaultTechnicalAccessResourceType(value.action),
                externalReference: reference,
                externalReferenceType: reference ? 'SamAccountName' : '',
                          },
            };
          });
        nextTask = model.modelChangeTaskId ?? null;
        nextVersion = model.rowVersion ?? '';
        nextImpacted = model.impactedPeople ?? 0;
        nextPending = model.pendingChanges ?? 0;
      }
      if (controller.signal.aborted || request !== loadSequence.current) return;
      const model = nextRoleModel ?? nextPermissionModel;
      if (model)
        setDefinitionItem({
          id: model.id,
          governedOperations: model.governedOperations ?? [],
          modelChangeTaskId: model.modelChangeTaskId ?? null,
          code: model.code,
          name: model.name,
          description: model.description,
          status: model.status,
          criticality: model.criticality,
          kind: kind === 'technicalRole' ? 'Role' : 'Permission',
          technicalPlatformId: model.technicalPlatformId,
          businessApplicationId: model.businessApplicationId,
          connectorId: model.connectorId,
          technicalPlatformName: next.technicalPlatform[0]?.name,
          applicationName: next.application[0]?.name,
          connectorName: next.connector[0]?.name,
        });
      roleBaseline.current = nextRoleModel;
      permissionBaseline.current = nextPermissionModel;
      setInitialValues(next);
      form.setFormData(next);
      setRowVersion(nextVersion);
      setImpactedPeople(nextImpacted);
      setPendingChanges(nextPending);
      setModelChangeTaskId(nextTask);
      setTechnicalPermissionRoles(nextRoles);
    } catch (reason) {
      if (!controller.signal.aborted && request === loadSequence.current) {
        const message = reason instanceof Error ? reason.message : 'No se pudo abrir la ficha técnica.';
        setLoadError(message);
        setError(message);
        notifyError(message);
      }
    } finally {
      if (request === loadSequence.current) setLoading(false);
    }
  }
  async function toggleStatus(item: TechnicalAccessItem) {
    if (statusInProgress.current || saving || form.isSaving) return;
    statusInProgress.current = true;
    const activate = !isActiveConfiguredStatus(item.status);
    const label = isActiveConfiguredStatus(item.status) ? 'Desactivar' : 'Activar';
    const policy = resolveReasonPolicy(kind, [activate ? 'Activate' : 'Deactivate']);
    if (!policy) { statusInProgress.current = false; return; }
    setStatusChangingId(item.id);
    setError('');
    setNotice('');
    const path = `/api/technicalaccessmodels/${kind === 'technicalRole' ? 'technicalroles' : 'technicalpermissions'}/${item.id}`;
    const confirmStatus = async (patch: NonNullable<ReturnType<typeof buildTechnicalRolePatch> | ReturnType<typeof buildTechnicalPermissionPatch>>) => {
      const message = `¿Querés ${label.toLowerCase()} "${item.name}"? El cambio seguirá su política de gobierno.`;
      const preview = policy.requiredByApproval ? approvalPreviewConfirmation(
        await api.post<ApprovalPreview>(`${path}/approval-preview`, patch, { query: true }), message,
      ) : undefined;
      return confirmOperationReason('edit', policy, '', () => {}, {
        message: preview?.message ?? message, title: `${label} definición`, confirmLabel: label, cancelLabel: 'Cancelar',
      });
    };
    try {
      if (kind === 'technicalRole') {
        const model = await requestTechnicalRoleModel(path);
        if (model.modelChangeTaskId)
          throw new Error('El Rol Técnico tiene un cambio gobernado en curso y no puede cambiar de estado.');
        if (!canToggleConfiguredStatus(model.status))
          throw new Error('El estado configurado del Rol Técnico no admite la acción rápida Activar/Desactivar.');
        if (isActiveConfiguredStatus(model.status) === activate) {
          notifySuccess(`La definición ya está ${activate ? 'activa' : 'inactiva'}.`);
          await refresh();
          return;
        }
        const patch = buildTechnicalRolePatch(
          model,
          { ...model, status: activate ? 'Active' : 'Inactive' },
          model.rowVersion,
          null
        );
        if (!patch) return;
        const reason = await confirmStatus(patch);
        if (reason === null) return;
        const saved = await requestTechnicalRoleModel(path, {
          method: 'PATCH',
          body: JSON.stringify({ ...patch, operationReason: reason || null }),
        });
        const meta = extractGovernedResultMetadata(saved, String(item.id));
        trackOperation({
          kind: 'technicalRole',
          action: activate ? 'activate' : 'deactivate',
          entityId: String(item.id),
          taskId: meta.taskId,
          initialStatus: meta.initialStatus,
          itemLabel: model.name,
        });
        await refresh();
        if (selectedId === item.id) await open(saved);
        setNotice('');
      } else {
        const model = await api.raw<TechnicalPermissionModel>(path);
        if (model.modelChangeTaskId)
          throw new Error('El Permiso Técnico tiene un cambio gobernado en curso y no puede cambiar de estado.');
        if (!canToggleConfiguredStatus(model.status))
          throw new Error('El estado configurado del Permiso Técnico no admite la acción rápida Activar/Desactivar.');
        if (isActiveConfiguredStatus(model.status) === activate) {
          notifySuccess(`La definición ya está ${activate ? 'activa' : 'inactiva'}.`);
          await refresh();
          return;
        }
        const patch = buildTechnicalPermissionPatch(
          model,
          { ...model, status: activate ? 'Active' : 'Inactive' },
          model.rowVersion,
          null
        );
        if (!patch) return;
        const reason = await confirmStatus(patch);
        if (reason === null) return;
        const saved = await api.raw<TechnicalPermissionModel>(
          path,
          { method: 'PATCH', body: JSON.stringify({ ...patch, operationReason: reason || null }) }
        );
        const meta = extractGovernedResultMetadata(saved, String(item.id));
        trackOperation({
          kind: 'technicalPermission',
          action: activate ? 'activate' : 'deactivate',
          entityId: String(item.id),
          taskId: meta.taskId,
          initialStatus: meta.initialStatus,
          itemLabel: model.name,
        });
        await refresh();
        if (selectedId === item.id) await open(saved);
        setNotice('');
      }
    } catch (reason) {
      const message = reason instanceof Error ? reason.message : 'No se pudo cambiar el estado configurado.';
      setError(message);
      notifyError(message);
    } finally {
      setStatusChangingId(null);
      statusInProgress.current = false;
    }
  }
  function updateApplication(items: EnterpriseLookupItem[]) {
    ++connectorSequence.current;
    connectorCancellation.current?.abort();
    setConnectorLoading(false);
    setApplication(items);
    setConnector([]);
    const id = enterpriseId(items[0]);
    if (kind === 'technicalRole')
      setTechnicalRoleDraft((value) => ({
        ...value,
        businessApplicationId: id,
        connectorId: null,
        accessMechanismId: null,
        technicalAccessResourceId: null,
        resource: emptyTechnicalAccessResource(),
        action: '', accessRight: '', allowedActions: [],
      }));
    else
      setTechnicalPermissionDraft((value) => ({
        ...value,
        businessApplicationId: id,
        connectorId: null,
        accessMechanismId: null,
        technicalAccessResourceId: null,
        action: '',
        allowedActions: [],
        resource: emptyTechnicalAccessResource(),
      }));
  }
  async function updateConnector(items: EnterpriseLookupItem[]) {
    const request = ++connectorSequence.current;
    connectorCancellation.current?.abort();
    const controller = new AbortController();
    connectorCancellation.current = controller;
    setConnectorLoading(true);
    setError('');
    setConnector(items);
    if (kind === 'technicalRole')
      setTechnicalRoleDraft((value) => ({
        ...value,
        connectorId: null,
        accessMechanismId: null,
        action: '', accessRight: '', allowedActions: [],
      }));
    else
      setTechnicalPermissionDraft((value) => ({
        ...value,
        connectorId: null,
        accessMechanismId: null,
        action: '',
        allowedActions: [],
      }));
    const selected = items[0];
    const id = enterpriseId(selected);
    if (kind === 'technicalRole') {
      const connectorId = selected?.id;
      let operations = emptyRoleOperations();
      let allowedActions: string[] = [];
      let connectorType = '';
      try {
        const defaults = connectorId
          ? await api.raw<ConnectorOperationDefault[]>(
              `/api/connectors/${connectorId}/operationconfigurations`, { signal: controller.signal }
            )
          : [];
        const capabilities = connectorId
          ? await api.raw<ConnectorTechnicalCapabilities>(`/api/connectors/${connectorId}/technicalcapabilities`, { signal: controller.signal })
          : { connectorType: "", supportedActions: [] };
        allowedActions = capabilities.supportedActions ?? [];
        connectorType = capabilities.connectorType;
        operations = operations.map((operation) => {
          const effective = defaults.find((item) => item.operationType === operation.operationType);
          return effective
            ? {
                ...operation,
                effectiveExecutionMode: effective.executionMode,
                effectiveCommandTemplate: effective.commandTemplate,
                effectiveTimeoutSeconds: effective.timeoutSeconds,
                effectiveMaxRetries: effective.maxRetries,
                effectiveIdempotencyMode: effective.idempotencyMode,
                effectiveSource: effective.source,
                supportsCommandTemplate: effective.supportsCommandTemplate,
                executorKind: effective.executorKind,
              }
            : operation;
        });
      } catch (reason) {
        if (!controller.signal.aborted && request === connectorSequence.current) {
          setConnectorLoading(false);
          setError('No se pudieron cargar las operaciones del Rol Técnico. Volvé a seleccionar el Conector.');
          notifyError(reason);
        }
        return;
      }
      if (controller.signal.aborted || request !== connectorSequence.current) return;
      setConnectorLoading(false);
      const activeDirectory = connectorType === 'ActiveDirectoryLdap';
      setTechnicalRoleDraft((value) => ({
        ...value,
        connectorId: id,
        technicalAccessResourceId: null,
        allowedActions,
        action: value.materializationMode === 'PlatformEntitlement' && allowedActions.length === 1 ? allowedActions[0] : '',
        accessRight: '',
        operations: value.materializationMode === 'PlatformEntitlement' ? operations : [],
        resource: {
          ...emptyTechnicalAccessResource(),
          resourceType: activeDirectory ? 'ActiveDirectoryGroup' : 'PlatformRole',
          externalReferenceType: activeDirectory ? 'SamAccountName' : '',
        },
      }));
      return;
    }
    let allowedActions: string[] = [];
    let connectorType = "";
    const connectorId = selected?.id;
    try {
      const capabilities = connectorId
        ? await api.raw<ConnectorTechnicalCapabilities>(`/api/connectors/${connectorId}/technicalcapabilities`, { signal: controller.signal })
        : { connectorType: "", supportedActions: [] };
      allowedActions = capabilities.supportedActions ?? [];
        connectorType = capabilities.connectorType;
    } catch (reason) {
      if (!controller.signal.aborted && request === connectorSequence.current) {
        setConnectorLoading(false);
        setError('No se pudieron cargar las capacidades del Conector. Volvé a seleccionarlo.');
        notifyError(reason);
      }
      return;
    }
    if (controller.signal.aborted || request !== connectorSequence.current) return;
    setConnectorLoading(false);
    const activeDirectory = connectorType === 'ActiveDirectoryLdap';
    setTechnicalPermissionDraft((value) => {
      const action = allowedActions.includes(value.action)
        ? value.action
        : allowedActions.length === 1
          ? allowedActions[0]
          : '';
      const resourceType = defaultTechnicalAccessResourceType(action);
      const reference = activeDirectory
        ? activeDirectoryGroupReference(value.resource.externalReference || value.resource.resourcePath)
        : value.resource.externalReference;
      return {
        ...value,
        connectorId: id,
        accessMechanismId: null,
        technicalAccessResourceId: null,
        allowedActions,
        action,
        resource: {
          ...value.resource,
          id: null,
          shared: true,
          code: '',
          resolvedExternalReference: '',
          resolvedExternalReferenceType: '',
          resolvedResourcePath: '',
          resourceType,
          externalReference: reference,
          externalReferenceType: activeDirectory
            ? reference
              ? 'SamAccountName'
              : ''
            : action,
          externalScope: action === 'SqlCustomCommand' ? value.resource.externalScope : '',
          resourcePath: activeDirectory ? '' : value.resource.resourcePath,
        },
      };
    });
  }
  function buildTechnicalRolePayload() { return buildTechnicalRoleDefinition(form.formData, rowVersion); }
  async function previewRole(operationType: TechnicalRoleResolutionPreview['operationType']) {
    const request = ++previewSequence.current;
    previewCancellation.current?.abort();
    const controller = new AbortController();
    previewCancellation.current = controller;
    setError('');
    setNotice('');
    try {
      const payload = buildTechnicalRolePayload();
      const path =
        mode === 'create'
          ? '/api/technicalaccessmodels/technicalroles/preview'
          : `/api/technicalaccessmodels/technicalroles/${selectedId}/preview`;
      const preview = await api.raw<TechnicalRoleResolutionPreview>(`${path}?operation=${operationType}`, {
        method: 'POST',
        body: JSON.stringify(payload),
        query: true, signal: controller.signal,
      });
      if (controller.signal.aborted || request !== previewSequence.current) return;
      setTechnicalRolePreview(preview);
      setNotice(
        `Vista previa ${operationType}: ${preview.physicalTargets.length} objetivos físicos y ${preview.effectiveCapabilities.length} capacidades efectivas.`
      );
    } catch (reason) {
      const message = reason instanceof Error ? reason.message : 'No se pudo resolver la vista previa del Rol Técnico.';
      if (!controller.signal.aborted && request === previewSequence.current) {
        setError(message);
        notifyError(message);
      }
    }
  }

  function buildTechnicalPermissionPayload() { return buildTechnicalPermissionDefinition(form.formData, rowVersion); }
  async function submit(): Promise<boolean> {
    if (reasonInProgress.current || definitionBlocked || saving || form.isSaving || connectorLoading || savePermissionDenied) return false;
    const confirmation = { skipConfirmation: true };
    if (options.draftSession) {
      if (!functionalAccessSchema(kind).safeParse(form.formData).success) return form.handleSave(confirmation);
      if (!await confirmFormSubmission(mode === 'create' ? 'create' : 'edit')) return false;
      return form.handleSave(confirmation);
    }
    if (!functionalAccessSchema(kind).safeParse(form.formData).success || (mode !== 'create' && !form.isDirty))
      return form.handleSave(confirmation);
    try {
      const { definition, patch, operations, requiredPermissions } = describeDraft(form.formData);
      if (mode !== 'create' && !patch) return form.handleSave(confirmation);
      reasonInProgress.current = true;
      setRequestingReason(true);
      const creating = mode === 'create';
      const entity = kind === 'technicalRole' ? 'Rol Técnico' : 'Permiso Técnico';
      const draft = kind === 'technicalRole' ? technicalRoleDraft : technicalPermissionDraft;
      const policy = resolveReasonPolicy(kind, operations);
      if (!policy) return false;
      const path = kind === 'technicalRole' ? 'technicalroles' : 'technicalpermissions';
      const message = creating ? '¿Querés crear esta definición?' : '¿Querés guardar los cambios de esta definición?';
      const preview = policy.requiredByApproval ? await api.post<ApprovalPreview>(
        `/api/technicalaccessmodels/${path}${creating ? '' : `/${selectedId}`}/approval-preview`,
        patch ?? definition, { query: true }
      ) : undefined;
      const reason = await confirmOperationReason(creating ? 'create' : 'edit', policy, draft.reason,
        value => kind === 'technicalRole'
          ? setTechnicalRoleDraft(previous => ({ ...previous, reason: value }))
          : setTechnicalPermissionDraft(previous => ({ ...previous, reason: value })), {
          title: (creating ? 'Confirmar alta de ' : 'Confirmar cambios de ') + entity,
          message: preview ? approvalPreviewConfirmation(preview, message)?.message ?? message : message,
          confirmLabel: creating ? 'Crear' : 'Guardar',
          cancelLabel: 'Volver',
        });
      if (reason === null) return false;
      const refreshed = await refreshResourcePermissions?.();
      if (requiredPermissions.some(permission => !(refreshed?.resourcePermissionKeys ?? latestGrants.current)?.includes(permission))) return false;
      const key = kind === 'technicalRole' ? 'technicalRoleDraft' : 'technicalPermissionDraft';
      return await form.handleSave(confirmation, {
        ...form.formData,
        [key]: { ...form.formData[key], reason: reason.trim() },
      });
    } catch (error) {
      notifyError(error, 'No se pudo guardar');
      return false;
    } finally {
      reasonInProgress.current = false;
      setRequestingReason(false);
    }
  }

  async function save(event?: FormEvent, submittedReason?: string): Promise<boolean> {
    event?.preventDefault();
    if (definitionBlocked || saving || connectorLoading) return false;
    setSaving(true);
    setError('');
    setNotice('');
    try {
      if (options.draftSession) {
        if (kind === 'technicalRole') {
          const definition = buildTechnicalRolePayload();
          options.draftSession.onSave({ kind: 'technicalroles', id: selectedId,
            values: structuredClone(form.formData), definition, rowVersion, original: roleBaseline.current });
        } else {
          const definition = buildTechnicalPermissionPayload();
          options.draftSession.onSave({ kind: 'technicalpermissions', id: selectedId,
            values: structuredClone(form.formData), definition, rowVersion, original: permissionBaseline.current });
        }
        notifySuccess('Cambios incorporados al borrador de la Aplicación. Se guardarán al guardar la Aplicación.');
        return true;
      }
      if (kind === 'technicalRole') {
        const payload = { ...buildTechnicalRolePayload(), reason: submittedReason ?? technicalRoleDraft.reason };
        const patch =
          mode === 'create'
            ? null
            : buildTechnicalRolePatch(
                roleBaseline.current ?? {},
                payload,
                roleBaseline.current?.rowVersion,
                payload.reason
              );
        if (mode !== 'create' && !patch) {
          setNotice('No hay cambios para guardar.');
          return true;
        }
        const saved =
          mode === 'create'
            ? await requestTechnicalRoleModel('/api/technicalaccessmodels/technicalroles', {
                method: 'POST',
                body: JSON.stringify(payload),
              })
            : await requestTechnicalRoleModel(`/api/technicalaccessmodels/technicalroles/${selectedId}`, {
                method: 'PATCH',
                body: JSON.stringify(patch),
              });
        const meta = extractGovernedResultMetadata(saved, String(saved.id ?? selectedId ?? ''));
        trackOperation({
          kind: 'technicalRole',
          action: mode === 'create' ? 'create' : 'update',
          entityId: String(saved.id ?? meta.entityId ?? ''),
          taskId: meta.taskId,
          initialStatus: meta.initialStatus,
          itemLabel: String(technicalRoleDraft.name || saved.name || '').trim(),
        });
        await open({
          id: saved.id,
          technicalPlatformId: saved.technicalPlatformId,
        });
      } else {
        const payload = { ...buildTechnicalPermissionPayload(), reason: submittedReason ?? technicalPermissionDraft.reason };
        const patch =
          mode === 'create'
            ? null
            : buildTechnicalPermissionPatch(
                permissionBaseline.current ?? {},
                payload,
                permissionBaseline.current?.rowVersion,
                payload.reason
              );
        if (mode !== 'create' && !patch) {
          setNotice('No hay cambios para guardar.');
          return true;
        }
        const saved =
          mode === 'create'
            ? await api.raw<TechnicalPermissionModel>('/api/technicalaccessmodels/technicalpermissions', {
                method: 'POST',
                body: JSON.stringify(payload),
              })
            : await api.raw<TechnicalPermissionModel>(`/api/technicalaccessmodels/technicalpermissions/${selectedId}`, {
                method: 'PATCH',
                body: JSON.stringify(patch),
              });
        const meta = extractGovernedResultMetadata(saved, String(saved.id ?? selectedId ?? ''));
        trackOperation({
          kind: 'technicalPermission',
          action: mode === 'create' ? 'create' : 'update',
          entityId: String(saved.id ?? meta.entityId ?? ''),
          taskId: meta.taskId,
          initialStatus: meta.initialStatus,
          itemLabel: String(technicalPermissionDraft.name || saved.name || '').trim(),
        });
        await open({
          id: saved.id,
          technicalPlatformId: selectedItem?.technicalPlatformId ?? technicalPlatform[0]?.id ?? null,
        });
      }
      setNotice('');
      setPage(1);
      try { await refresh(); }
      catch (reason) { notifyError(reason, 'La propuesta se registró, pero no se pudo actualizar el catálogo técnico'); }
      try { await options.onSaved?.(); }
      catch (reason) { notifyError(reason, 'La propuesta se registró, pero no se pudo actualizar la Aplicación'); }
      return true;
    } catch (reason) {
      const message = reason instanceof Error ? reason.message : 'No se pudo guardar la ficha.';
      setError(message);
      notifyError(message, 'No se pudo guardar');
      return false;
    } finally {
      setSaving(false);
    }
  }
  function updateIncludedTechnicalRoles(items: TechnicalAccessItem[]) {
    const selected = items.filter((item) => item.id !== selectedId);
    setIncludedTechnicalRoles(selected);
    setTechnicalRoleDraft((value) => ({
      ...value,
      roleRelations: selected.map(
        (role) =>
          value.roleRelations.find((relation) => relation.contributingTechnicalRoleId === role.id) ?? {
            contributingTechnicalRoleId: role.id,
            role,
          }
      ),
    }));
  }
  return {
    draftSession: options.draftSession,
    form,
    refresh,
    definitionItem,
    persistedStatus: kind === 'technicalRole' ? roleBaseline.current?.status : permissionBaseline.current?.status,
    loadError,
    connectorLoading,
    catalogSuccess: table.catalogSuccess,
    catalogLoading: table.catalogLoading,
    catalogRefreshing: table.catalogRefreshing,
    sort,
    changeSort,
    submit,
    savePermissionDenied,
    requestingReason,
    pageSize,
    setPageSize,
    statusFilter,
    setStatusFilter,
    kind,
    mode,
    modelChangeTaskId, governedOperations, pendingOperations, definitionBlocked, clearSelection,
    statusChangingId,
    selectedId,
    search,
    page,
    catalog,
    technicalRoleDraft,
    technicalRolePreview,
    technicalPermissionDraft,
    technicalRolePermissions,
    includedTechnicalRoles,
    technicalPermissionRoles,
    technicalPlatform,
    application,
    connector,
    impactedPeople,
    pendingChanges,
    loading,
    saving,
    notice,
    error,
    pages,
    selectedItem,
    setSearch,
    setPage,
    setTechnicalRoleDraft,
    setTechnicalPermissionDraft,
    setTechnicalRolePermissions,
    setIncludedTechnicalRoles,
    changeKind,
    createNew,
    open,
    toggleStatus,
    updateApplication,
    updateConnector,
    previewRole,
    save,
    updateIncludedTechnicalRoles,
  };
}
export type FunctionalAccessController = ReturnType<typeof useFunctionalAccessCatalog>;
