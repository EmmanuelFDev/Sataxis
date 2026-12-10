import { connectorPreviewErrorResponse } from '@/shared/diagnostics/externalOperationDiagnostic';
import {
  extractGovernedResultMetadata,
  useGovernedOperationToast,
} from '@/shared/governed-operations/GovernedOperationToastProvider';
import { mergePreservingGovernedEntityMetadata } from '@/shared/governed-operations/governedEntityState';
import { listTechnicalCatalogTable, toConnectorCatalogItem, type TechnicalCatalogTableParameters } from '../api/technicalCatalogTableRepository';
import { useTechnicalCatalogTableQuery } from './useTechnicalCatalogTableQuery';
import { useScopedTechnicalCatalogStates } from './useScopedTechnicalCatalogStates';
import type { TechnicalConnectionOption } from '../components/TechnicalConnectionSelect';
import { FormEvent, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useConnectorRuns } from './useConnectorRuns';
import { useConnectorEntityNavigation } from './useConnectorEntityNavigation';
import { buildConnectorPatch, projectConnectorOperations } from '../connectorUpdate';
import {
  confirmRecipientRetentionReview, effectiveRecipientRetentionMode, readRecipientRetentionDefaults,
  requiresRecipientRetentionReview, type RecipientRetentionDefaults, type RecipientRetentionReviewReceipt,
} from '@/features/accounts/domain/recipientRetentionPolicy';
import { orderConnectorMechanisms } from '../connectorMechanisms';
import { validateConnectorForm, validateGlobalAccountPolicyAvailability, type ConnectorFormValidationErrors } from '../connectorConfigurationValidation';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useModelReasonPolicies, type ModelReasonOperation } from '@/shared/governed-operations/useModelReasonPolicies';
import { useUnsavedChangesBeforeUnload } from '@/shared/hooks/useUnsavedChangesBeforeUnload';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';
import { confirmDiscardUnsavedChanges } from '@/shared/forms/confirmDiscardUnsavedChanges';
import { api } from '../../../services/api';
import { AnyRecord, buildLookup } from '../../../utils/display';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { getAccountPolicy } from '../../account-discovery/accountPolicyRepository';
import type { ActionExecutionMode } from '../../access-approval-policy/domain/accessApprovalPolicyTypes';
import type {
  CatalogItem,
  CatalogResponse,
  Connector,
  ConnectorForm,
  ConnectorRun,
  EditorMode,
  TechnicalConnection,
} from '../connectorTypes';
import {
  buildPayload,
  connectorId,
  connectorMatches,
  connectorName,
  defaultsForType,
  emptyForm,
  formFromConnector,
  normalizeKind,
  typeLabel,
} from '../connectorModel';
import {
  applyGovernedEntityStates,
  hasActiveTechnicalCatalogWork,
} from '../governedConnectorState';
import { canToggleConfiguredStatus, isActiveConfiguredStatus } from '@/shared/status/configuredStatus';

export function useConnectorsPage(parameters: TechnicalCatalogTableParameters) {
  const canReadConnections = useResourcePermission('TechnicalConnection.Read');
  const canCreateConnector = useResourcePermission('Connector.Create');
  const canUpdate = useResourcePermission('Connector.UpdateAttributes');
  const canConfigureOperations = useResourcePermission('Connector.ConfigureOperations');
  const canEdit = canUpdate || canConfigureOperations;
  const canEditType = useCallback((type: string) => canUpdate || canConfigureOperations && type === 'ActiveDirectoryLdap',
    [canUpdate, canConfigureOperations]);
  const canPreview = useResourcePermission('Connector.PreviewData');
  const canReadRuns = useResourcePermission('Connector.ReadExecutionDetails');
  const canCreate = canCreateConnector && canReadConnections;
  const resolveReasonPolicies = useModelReasonPolicies('Connector');
  const entityNavigation = useConnectorEntityNavigation('connectorId');
  const { notifyError, notifySuccess, notifyPromise } = useToastNotification();
  const { trackOperation } = useGovernedOperationToast();
  const catalogTrackingQuery = useTechnicalCatalogTableQuery('connectors', parameters);
  useEffect(() => {
    if (catalogTrackingQuery.error) setError(catalogTrackingQuery.error instanceof Error
      ? catalogTrackingQuery.error.message : 'No se pudo actualizar el catálogo técnico.');
  }, [catalogTrackingQuery.error]);
  const deletePolicy = useActionExecutionPolicy({ entityType: 'Connector', operationType: 'Delete' });
  const deleteMode: ActionExecutionMode = deletePolicy.mode ?? 'Governed';
  const [catalog, setCatalog] = useState<CatalogItem[]>([]);
  const connectors = useMemo(() => catalogTrackingQuery.data?.items.map(toConnectorCatalogItem) ?? [], [catalogTrackingQuery.data]);
  const [technicalConnections, setTechnicalConnections] = useState<TechnicalConnection[]>([]);
  const [selectedId, setSelectedId] = useState('');
  const [openedConnector, setOpenedConnector] = useState<Connector | null>(null);
  const [editorMode, setEditorMode] = useState<EditorMode>('idle');
  const [form, setForm] = useState<ConnectorForm>(emptyForm);
  const globalAccountPolicyQuery = useQuery({
    queryKey: DOMAIN_QUERIES.accountPolicies.keys.item('global'),
    queryFn: ({ signal }) => getAccountPolicy(undefined, signal),
    ...DOMAIN_QUERIES.accountPolicies.item,
    enabled: editorMode !== 'idle' && editorMode !== 'view' && form.accountNamePolicyMode === 'Global'
      && (form.id ? canUpdate : canCreate),
  });
  const connectorStatesQuery = useScopedTechnicalCatalogStates('connectors', [selectedId]);
  const technicalConnectionStatesQuery = useScopedTechnicalCatalogStates('technicalconnections', canReadConnections ? [form.technicalConnectionId] : []);
  const runHistory = useConnectorRuns(canReadRuns ? form.id : '');
  useEffect(() => {
    if (runHistory.query.error) notifyError(
      runHistory.query.error,
      'No se pudo cargar el historial',
      7000,
      undefined,
      { presentation: 'toast' },
    );
  }, [runHistory.query.error, notifyError]);
  const [loading, setLoading] = useState(false);
  const [testingConnection, setTestingConnection] = useState(false);
  const connectionTestInProgress = useRef(false);
  const retentionQueryClient = useQueryClient();
  const [detailLoading, setDetailLoading] = useState(false);
  const [catalogLoading, setCatalogLoading] = useState(false);
  const [catalogLoaded, setCatalogLoaded] = useState(false);
  const [message, setMessageState] = useState('');
  const [retentionReviewReceipt, setRetentionReviewReceipt] = useState<RecipientRetentionReviewReceipt | null>(null);
  const [error, setErrorState] = useState('');
  const [validationErrors, setValidationErrors] = useState<ConnectorFormValidationErrors>({});
  const setError = useCallback((value: string) => {
    setErrorState(value);
    if (value) notifyError(value);
  }, [notifyError]);
  const setMessage = useCallback((value: string) => {
    setMessageState(value);
    if (value) notifySuccess(value);
  }, [notifySuccess]);
  useEffect(() => {
    const error = deletePolicy.error || connectorStatesQuery.error || technicalConnectionStatesQuery.error;
    if (error) notifyError(error);
  }, [deletePolicy.error, connectorStatesQuery.error, technicalConnectionStatesQuery.error, notifyError]);
  const [pendingDelete, setPendingDelete] = useState<Connector | null>(null);
  const [testOutput, setTestOutput] = useState<{ title: string; data: unknown } | null>(null);
  const [runDetail, setRunDetail] = useState<ConnectorRun | null>(null);
  const editorRequest = useRef(0);
  const editorCancellation = useRef<AbortController | null>(null);
  useEffect(() => () => { editorCancellation.current?.abort(); editorRequest.current += 1; }, []);
  const formSnapshot = useRef<ConnectorForm>(emptyForm);
  const originalVersion = useRef<string | undefined>(undefined);
  const observedCatalogVersion = useRef<string | undefined>(undefined);
  const submitInProgress = useRef(false);
  const navigationRequest = useRef(0);
  const sameForm = () => isDeepEqual(
    { ...form, mechanisms: orderConnectorMechanisms(form.mechanisms) },
    { ...formSnapshot.current, mechanisms: orderConnectorMechanisms(formSnapshot.current.mechanisms) },
  );
  const hasUnsavedChanges = (editorMode === 'create' || editorMode === 'edit')
    && !sameForm();
  const busy = loading || detailLoading || catalogLoading;
  const tableLoading = catalogTrackingQuery.isPending || catalogLoading;
  useUnsavedChangesBeforeUnload(hasUnsavedChanges, loading);

  const effectiveConnectors = useMemo(
    () => applyGovernedEntityStates(connectors, connectorStatesQuery.data),
    [connectors, connectorStatesQuery.data],
  );
  const effectiveTechnicalConnections = useMemo(
    () => applyGovernedEntityStates(technicalConnections, technicalConnectionStatesQuery.data),
    [technicalConnections, technicalConnectionStatesQuery.data],
  );

  useEffect(() => { const controller = new AbortController(); void load(controller.signal); return () => controller.abort(); }, []);
  useEffect(() => {
    if (busy || !selectedId || !connectorStatesQuery.data?.some(state => state.entityId === selectedId && state.isDeleted)) return;
    if (editorMode === 'view') {
      entityNavigation.clearSelection();
      return;
    }
    // Mantener el borrador y su versión aunque la eliminación llegue desde otro cliente.
    if (editorMode === 'edit') setError('El Conector ya no está disponible. Se conserva el formulario; no es posible guardar.');
  }, [selectedId, connectorStatesQuery.data, busy, editorMode, entityNavigation.clearSelection, setError]);

  const technicalPlatformMap = useMemo(() => buildLookup([]), []);
  const selectedConnector = useMemo(() => {
    const catalog = effectiveConnectors.find(connector => connectorMatches(connector, selectedId));
    const selected = catalog && openedConnector && connectorMatches(openedConnector, selectedId)
      ? { ...catalog, ...openedConnector,
        governedOperations: catalog.governedOperations,
        pendingOperations: catalog.pendingOperations } : catalog ?? (openedConnector && connectorMatches(openedConnector, selectedId) ? openedConnector : undefined);
    return selected ? applyGovernedEntityStates([selected], connectorStatesQuery.data)[0] : undefined;
  }, [effectiveConnectors, openedConnector, selectedId, connectorStatesQuery.data]);
  const editorTitle = editorMode === 'idle'
    ? (selectedConnector ? connectorName(selectedConnector) : 'Seleccioná un conector')
    : editorMode === 'create'
      ? 'Nuevo conector'
      : form.name;
  const editorSubtitle = editorMode === 'idle'
    ? 'Doble click para abrir configuración'
    : editorMode === 'view'
      ? `${typeLabel(form.type, catalog)} · configuración existente`
      : editorMode === 'edit'
        ? `${typeLabel(form.type, catalog)} · edición`
        : 'Alta de conector';

  async function load(signal?: AbortSignal) {
    setCatalogLoading(true);
    setError('');
    try {
      const [cat] = await Promise.all([
        api.raw<CatalogResponse>('/api/connectors/catalog', { signal }),
        catalogTrackingQuery.refetch({ throwOnError: true }),
        connectorStatesQuery.refetch(),
      ]);
      if (signal?.aborted) return;
      if (!cat.tipos?.length) throw new Error('No se pudo obtener el catálogo de tipos de Conector.');
      setCatalog(cat.tipos);
      setCatalogLoaded(true);
    } catch (reason) {
      if (signal?.aborted) return;
      setError(reason instanceof Error ? reason.message : 'No se pudieron cargar los conectores.');
    } finally {
      if (!signal?.aborted) setCatalogLoading(false);
    }
  }

  function selectConnector(connector: Connector) {
    const connId = connectorId(connector);
    if (connId) entityNavigation.selectEntity(connId, 'view');
  }

  const applyConnectorNavigation = useCallback(async (
    connector: Connector,
    mode: 'view' | 'edit',
    refreshView = false,
  ) => {
    const request = ++editorRequest.current;
    editorCancellation.current?.abort();
    const controller = new AbortController();
    editorCancellation.current = controller;
    setDetailLoading(true);
    if (!refreshView) setEditorMode('idle');
    try {
      const fresh = await api.raw<Connector>(`/api/connectors/${connectorId(connector)}/operationaldetail`, { signal: controller.signal });
      const next = formFromConnector(fresh);
      const operationConfigurations = next.id
        ? await api.raw<ConnectorForm['operationConfigurations']>(`/api/connectors/${next.id}/operationconfigurations`, { signal: controller.signal })
        : next.operationConfigurations;
      if (controller.signal.aborted || request !== editorRequest.current) return false;
      const nextForm = { ...next,
        operationConfigurations: operationConfigurations.every(operation => operation.source === 'ConnectorType') ? [] : operationConfigurations,
        operationReason: '' };
      formSnapshot.current = nextForm;
      originalVersion.current = fresh.rowVersion;
      observedCatalogVersion.current = connector.rowVersion;
      setOpenedConnector(mergePreservingGovernedEntityMetadata(connector, fresh));
      if (next.technicalConnectionId) {
        setTechnicalConnections([{ id: next.technicalConnectionId, name: fresh.technicalConnectionName ?? '',
          code: fresh.technicalConnectionCode ?? '', type: next.type, technicalPlatformId: next.technicalPlatformId }]);
      }
      setForm(nextForm);
      setValidationErrors({});
      setSelectedId(connectorId(connector));
      const effectiveMode = mode === 'edit' && !canEditType(next.type) ? 'view' : mode;
      setEditorMode(effectiveMode);
      if (effectiveMode !== mode) entityNavigation.replaceSelection(next.id, effectiveMode);
      setError('');
      setMessage('');
      return true;
    } catch (reason) {
      if (controller.signal.aborted || request !== editorRequest.current) return false;
      setError(reason instanceof Error ? reason.message : 'No se pudo cargar la ficha del Conector.');
      return false;
    } finally {
      if (request === editorRequest.current) setDetailLoading(false);
    }
  }, [canEditType, entityNavigation.replaceSelection, setError, setMessage]);

  useEffect(() => {
    if (busy || editorMode !== 'view' || !selectedId) return;
    const current = effectiveConnectors.find(connector => connectorMatches(connector, selectedId));
    if (!current || current.rowVersion === observedCatalogVersion.current) return;
    if (observedCatalogVersion.current === undefined) { observedCatalogVersion.current = current.rowVersion; return; }
    observedCatalogVersion.current = current.rowVersion;
    void applyConnectorNavigation(current, 'view', true);
  }, [applyConnectorNavigation, editorMode, effectiveConnectors, busy, selectedId]);

  const openConnector = useCallback(async (
    connector: Connector,
    mode: EditorMode = 'view',
  ) => {
    const id = connectorId(connector);
    if (!id || (mode !== 'view' && mode !== 'edit') || (mode === 'edit' && !canEdit)) return false;
    entityNavigation.selectEntity(id, mode);
    return true;
  }, [canEdit, entityNavigation.selectEntity]);

  const newConnector = useCallback(() => {
    if (canCreate) entityNavigation.selectCreate();
  }, [canCreate, entityNavigation.selectCreate]);

  const applyCreateNavigation = useCallback(async () => {
    const request = ++editorRequest.current;
    editorCancellation.current?.abort();
    const controller = new AbortController();
    editorCancellation.current = controller;
    let firstConnection: TechnicalConnection | undefined;
    for (let page = 1; !firstConnection; page += 1) {
      const result = await listTechnicalCatalogTable('technicalconnections', {
        page, pageSize: 20, search: '', status: 'All', sortBy: 'name', sortDir: 'asc',
      }, controller.signal).catch(reason => { if (controller.signal.aborted) return null; throw reason; });
      if (!result || controller.signal.aborted || request !== editorRequest.current) return false;
      const available = result.items.map(toConnectorCatalogItem).find(item => !hasActiveTechnicalCatalogWork(item));
      if (available) firstConnection = available;
      if (page * result.pageSize >= result.total) break;
    }
    if (!firstConnection) {
      setError('Primero debe crear una Conexión Técnica reutilizable.');
      return false;
    }
    setTechnicalConnections([firstConnection]);
    setSelectedId('');
    const kind = normalizeKind(String(firstConnection.type ?? ''));
    const nextForm = defaultsForType({
      ...emptyForm,
      technicalConnectionId: firstConnection.id,
      type: kind,
      technicalPlatformId: String(firstConnection.technicalPlatformId ?? ''),
    }, kind);
    formSnapshot.current = nextForm;
    setForm(nextForm);
    setValidationErrors({});
    setEditorMode('create');
    setMessage('');
    setError('');
    return true;
  }, [setError, setMessage]);

  function chooseTechnicalConnection(technicalConnectionId: string, option?: TechnicalConnectionOption) {
    const connection = option ? { ...option, technicalPlatformId: option.technicalPlatformId ?? undefined }
      : effectiveTechnicalConnections.find((item) => connectorMatches(item, technicalConnectionId));
    if (!connection) return;
    if (hasActiveTechnicalCatalogWork(connection)) {
      setError('La Conexión Técnica tiene un cambio gobernado en curso y no puede recibir nuevos Conectores.');
      return;
    }
    const kind = normalizeKind(String(connection.type ?? ''));
    setTechnicalConnections([connection]);
    setForm((current) => defaultsForType({
      ...current,
      technicalConnectionId,
      mechanisms: current.type === kind ? current.mechanisms : [],
      type: kind,
      technicalPlatformId: String(connection.technicalPlatformId ?? ''),
    }, kind));
    setValidationErrors(current => {
      const next = { ...current };
      delete next.technicalConnectionId;
      delete next.mechanisms;
      return next;
    });
  }

  function update<K extends keyof ConnectorForm>(key: K, value: ConnectorForm[K]) {
    setForm((current) => {
      if (key === 'readOnlyMode' && value === true) {
        return { ...current, readOnlyMode: true, supportsRemediation: false };
      }
      if (key === 'supportsRemediation' && current.readOnlyMode) return current;
      return { ...current, [key]: value };
    });
    setValidationErrors(current => {
      if (!current[key] && key !== 'accountSource' && key !== 'inventoryMode') return current;
      const next = { ...current };
      delete next[key];
      if (key === 'accountSource' || key === 'inventoryMode') {
        for (const dependent of ['lookupByNameCommandTemplate', 'lookupByExternalIdCommandTemplate',
          'accountTableSchema', 'accountTable', 'accountIdColumn', 'accountNameColumn', 'accessQuery', 'scopedAccessQuery', 'mechanisms'] as const) {
          delete next[dependent];
        }
      }
      return next;
    });
  }

  async function saveConnector(event: FormEvent) {
    event.preventDefault();
    if (form.id ? !canEditType(form.type) : !canCreate) return;
    if (editorMode === 'view' || editorMode === 'idle' || submitInProgress.current) return;
    if (form.id && (!selectedConnector || hasActiveTechnicalCatalogWork(selectedConnector) || catalogTrackingQuery.isError)) {
      setError('El Conector no está disponible o tiene trabajo pendiente. No se puede guardar; se conserva el borrador.');
      return;
    }
    if (editorMode === 'edit' && sameForm()) {
      await closeEditor();
      return;
    }
    const checkProfile = !form.id || canUpdate;
    const fieldErrors = checkProfile ? validateConnectorForm(form) : {};
    if (Object.keys(fieldErrors).length > 0) {
      setValidationErrors(fieldErrors);
      return;
    }
    if (checkProfile && form.accountNamePolicyMode === 'Global') {
      const globalPolicy = await globalAccountPolicyQuery.refetch();
      if (globalPolicy.error) {
        setError('No se pudo comprobar la política global de nombres de cuenta. Se conserva el borrador.');
        return;
      }
      const globalPolicyError = globalPolicy.data
        ? validateGlobalAccountPolicyAvailability(form.accountNamePolicyMode, globalPolicy.data)
        : null;
      if (globalPolicyError) {
        setValidationErrors({
          accountNamePolicyMode: globalPolicyError,
        });
        return;
      }
    }
    setValidationErrors({});
    submitInProgress.current = true;
    const request = editorRequest.current;
    let savedPart = false;
    try {
      const previousPatch = form.id ? buildConnectorPatch(formSnapshot.current, form, originalVersion.current) : null;
      if (form.id && !previousPatch) { setError('No hay cambios en la definición para guardar. Se conserva el borrador.'); return; }
      const operations: ModelReasonOperation[] = [];
      if (!form.id || selectedConnector?.creationPending) operations.push('Create');
      else {
        if (Object.keys(previousPatch!.changes).some(key => key !== 'status')) operations.push('UpdateAttributes');
        if (Object.hasOwn(previousPatch!.changes, 'status')) operations.push(form.status === 'Active' ? 'Activate' : 'Deactivate');
      }
      const policy = resolveReasonPolicies(operations);
      if (!policy) { setError('No se pudo resolver la política de Motivo. Se conserva el borrador.'); return; }
      let retentionDefaults: RecipientRetentionDefaults | undefined;
      let retentionChoice: { review: boolean; reason: string } | undefined;
      if (form.id && form.recipientRetentionMode !== formSnapshot.current.recipientRetentionMode) {
        setLoading(true);
        retentionDefaults = await readRecipientRetentionDefaults();
        if (requiresRecipientRetentionReview(
          effectiveRecipientRetentionMode(formSnapshot.current.recipientRetentionMode, retentionDefaults.mode),
          effectiveRecipientRetentionMode(form.recipientRetentionMode, retentionDefaults.mode))) {
          const decision = await confirmRecipientRetentionReview(policy, form.operationReason,
            operationReason => setForm(current => ({ ...current, operationReason })));
          if (decision === null) return;
          retentionChoice = decision;
        }
      }
      const reason = retentionChoice ? retentionChoice.reason
        : await confirmOperationReason(form.id ? 'edit' : 'create', policy, form.operationReason,
          operationReason => setForm(current => ({ ...current, operationReason })));
      if (reason === null || request !== editorRequest.current) return;
      const confirmedForm = { ...form, operationReason: reason };
      setLoading(true);
      setError('');
      setMessage('');
      const payload = { ...buildPayload(confirmedForm), operationReason: reason,
        nativeOperations: projectConnectorOperations(confirmedForm.operationConfigurations) };
      const patch = form.id ? buildConnectorPatch(formSnapshot.current, confirmedForm, originalVersion.current) : null;
      const retentionMetadata = {
        reviewExistingRecipients: retentionChoice?.review ?? false,
        recipientRetentionGeneralVersion: retentionDefaults?.version,
      };
      const isCreate = !form.id;
      const saved: Connector = form.id
        ? patch ? await api.raw<Connector>(`/api/connectors/${form.id}`, { method: 'PATCH', body: JSON.stringify({ ...patch, ...retentionMetadata }) })
          : { id: form.id, name: form.name, rowVersion: originalVersion.current }
        : await api.post<Connector>('/api/connectors/create', payload);
      const savedId = connectorId(saved);
      if (saved.recipientRetentionReview) setRetentionReviewReceipt(saved.recipientRetentionReview);
      if (confirmedForm.recipientRetentionMode !== formSnapshot.current.recipientRetentionMode)
        await Promise.all([
          retentionQueryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accounts.keys.domain }),
          retentionQueryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.domain }),
          retentionQueryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.accountsTabPrefix }),
        ]);
      savedPart = !form.id || patch !== null;
      originalVersion.current = saved.rowVersion;
      // Sólo avanzar la base de la parte confirmada por el servidor; no recargar una versión ajena.
      formSnapshot.current = { ...structuredClone(confirmedForm), id: savedId };
      setForm(current => ({ ...current, id: savedId }));
      setEditorMode('edit');
      const meta = extractGovernedResultMetadata(saved, savedId);
      trackOperation({
        kind: 'connector',
        action: isCreate ? 'create' : 'update',
        entityId: savedId || meta.entityId,
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: String(confirmedForm.name || saved.name || '').trim(),
      });
      setEditorMode('idle');
      formSnapshot.current = emptyForm;
      setForm(emptyForm);
      setValidationErrors({});
      entityNavigation.clearSelection();
      await load();
    } catch (reason) {
      const detail = reason instanceof Error ? reason.message : 'No se pudo guardar el conector.';
      setError(savedPart ? `Una parte de los cambios ya se guardó. Se conservó lo restante para reintentar. ${detail}` : detail);
    } finally {
      submitInProgress.current = false;
      setLoading(false);
    }
  }

  async function deleteConnector(connector: Connector, operationReason: string | null): Promise<boolean> {
    const connId = connectorId(connector);
    if (hasActiveTechnicalCatalogWork(connector)) {
      setError('El Conector ya tiene un cambio gobernado en curso.');
      return false;
    }
    setLoading(true);
    setError('');
    try {
      const result = await api.post<AnyRecord>(`/api/connectors/${connId}/delete`, { operationReason });
      const deleted = Boolean(result.deleted ?? result.Deleted);
      const meta = extractGovernedResultMetadata(result, connId);
      trackOperation({
        kind: 'connector',
        action: 'delete',
        entityId: connId,
        taskId: deleted ? null : meta.taskId,
        initialStatus: deleted ? null : meta.initialStatus,
        itemLabel: connectorName(connector),
      });
      if (deleted) {
        const deletedSelection = connectorMatches(connector, form.id || selectedId);
        await load();
        if (deletedSelection) entityNavigation.clearSelection();
      }
      else await catalogTrackingQuery.refetch();
      return true;
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'No se pudo eliminar el conector.');
      return false;
    } finally {
      setLoading(false);
    }
  }

  async function toggleConnectorStatus(connector: Connector) {
    if (submitInProgress.current) return;
    if (hasUnsavedChanges) { setError('Guarde o descarte la edición antes de cambiar el estado del Conector.'); return; }
    if (hasActiveTechnicalCatalogWork(connector)) {
      setError('El Conector ya tiene un cambio gobernado en curso.');
      return;
    }
    submitInProgress.current = true;
    setLoading(true); setError('');
    try {
      const before = formFromConnector(connector);
      if (!canToggleConfiguredStatus(before.status)) throw new Error('El estado configurado del Conector no admite la acción rápida Activar/Desactivar.');
      const activate = !isActiveConfiguredStatus(before.status);
      const policy = resolveReasonPolicies([activate ? 'Activate' : 'Deactivate']);
      if (!policy) { setError('No se pudo resolver la política de Motivo.'); return; }
      const operationReason = await confirmOperationReason('edit', policy, '', () => {}, {
        title: `${activate ? 'Activar' : 'Desactivar'} Conector`, confirmLabel: activate ? 'Activar' : 'Desactivar',
        message: `¿${activate ? 'Activar' : 'Desactivar'} el Conector "${connectorName(connector)}"?`,
      });
      if (operationReason === null) return;
      const patch = buildConnectorPatch(before, { ...before, status: activate ? 'Active' : 'Inactive', operationReason }, connector.rowVersion);
      if (!patch) return;
      const saved = await api.raw<Connector>(`/api/connectors/${connectorId(connector)}`, { method: 'PATCH', body: JSON.stringify(patch) });
      const meta = extractGovernedResultMetadata(saved, connectorId(connector));
      trackOperation({
        kind: 'connector',
        action: activate ? 'activate' : 'deactivate',
        entityId: connectorId(connector),
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: connectorName(connector),
      });
      await load();
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'No se pudo cambiar el estado del Conector.');
    } finally {
      submitInProgress.current = false;
      setLoading(false);
    }
  }

  async function testConnector() {
    if (!form.id || !canPreview || connectionTestInProgress.current) return;
    if (selectedConnector && hasActiveTechnicalCatalogWork(selectedConnector)) {
      notifyError(
        'El Conector tiene un cambio gobernado en curso y no puede iniciar nuevas operaciones.',
        'No se pudo probar la operación',
        6000,
        undefined,
        { presentation: 'toast' },
      );
      return;
    }
    connectionTestInProgress.current = true;
    setTestingConnection(true);
    setError('');
    setMessage('');
    try {
      const request = api.post<AnyRecord>(`/api/connectors/${form.id}/preview`, { limit: 20 })
        .catch(reason => {
          const failure = connectorPreviewErrorResponse(reason);
          if (failure) setTestOutput({ title: `Validación de conexión · ${form.name || form.code}`, data: failure });
          throw reason;
        });
      const result = await notifyPromise(request, {
        loading: 'Probando la conexión…',
        success: value => String(value.message ?? 'Conexión validada correctamente.'),
        errorMessage: 'No se pudo probar la conexión',
      }, { presentation: 'toast', duration: 4000 });
      if (result === false) return;
      setTestOutput({ title: `Validación de conexión · ${form.name || form.code}`, data: result });
    } finally {
      if (canReadRuns) await runHistory.query.refetch();
      connectionTestInProgress.current = false;
      setTestingConnection(false);
    }
  }

  function startEditing() {
    if (!canEditType(form.type)) return;
    if (selectedConnector && hasActiveTechnicalCatalogWork(selectedConnector)) {
      setError('El Conector tiene un cambio gobernado en curso y no puede modificarse.');
      return;
    }
    const id = connectorId(selectedConnector ?? form);
    if (id) entityNavigation.selectEntity(id, 'edit');
  }

  function requestDelete(connector = selectedConnector) {
    if (!connector) return;
    if (hasUnsavedChanges) {
      setError('Guarde o descarte los cambios de la edición antes de eliminar el Conector.');
      return;
    }
    if (hasActiveTechnicalCatalogWork(connector)) {
      setError('El Conector ya tiene un cambio gobernado en curso.');
      return;
    }
    setPendingDelete(connector);
  }

  async function confirmDiscard() {
    return sameForm() || await confirmDiscardUnsavedChanges();
  }

  async function cancelEditing() {
    if (busy || !await confirmDiscard()) return;
    if (form.id && selectedConnector) {
      editorRequest.current += 1;
      setForm(structuredClone(formSnapshot.current));
      setValidationErrors({});
      // La navegación es la fuente canónica del modo. Cambiarla en la misma
      // entrada evita cerrar/reabrir el modal y deja que el efecto restaure el
      // snapshot sin volver a consultar la ficha.
      entityNavigation.replaceSelection(connectorId(selectedConnector), 'view');
    } else {
      editorRequest.current += 1;
      setForm(emptyForm);
      setValidationErrors({});
      formSnapshot.current = emptyForm;
      entityNavigation.clearSelection();
    }
  }

  async function closeEditor() {
    if (busy || !await confirmDiscard()) return false;
    editorCancellation.current?.abort();
    editorRequest.current += 1;
    setForm(form.id ? structuredClone(formSnapshot.current) : emptyForm);
    setValidationErrors({});
    if (!form.id) formSnapshot.current = emptyForm;
    entityNavigation.clearSelection();
    return true;
  }

  useEffect(() => {
    if (busy || !catalogLoaded) return;

    const routeMode = entityNavigation.navigation.mode;
    const requestedMode = routeMode === 'edit' && !canEdit && editorMode !== 'edit' ? 'view'
      : routeMode === 'create' && !canCreate && editorMode !== 'create' ? null : routeMode;
    const requestedId = entityNavigation.navigation.id === null
      ? null
      : String(entityNavigation.navigation.id);
    const currentMode = editorMode === 'create'
      ? 'create'
      : editorMode === 'edit'
        ? 'edit'
        : editorMode === 'view'
          ? 'view'
          : null;
    const currentId = currentMode === 'create'
      ? null
      : form.id || selectedId || null;
    const selectionMatches = requestedMode === currentMode
      && (requestedMode === 'create'
        || requestedMode === null
        || requestedId === currentId);
    if (selectionMatches) return;

    const request = ++navigationRequest.current;
    void (async () => {
      if (hasUnsavedChanges && !await confirmDiscardUnsavedChanges()) {
        if (request === navigationRequest.current) {
          entityNavigation.replaceSelection(currentId, currentMode);
        }
        return;
      }
      if (request !== navigationRequest.current) return;

      if (!requestedMode) {
        editorRequest.current += 1;
        setOpenedConnector(null);
        setSelectedId('');
        setEditorMode('idle');
        setForm(emptyForm);
        setValidationErrors({});
        formSnapshot.current = emptyForm;
        return;
      }

      if (requestedMode === 'create') {
        try {
          if (!await applyCreateNavigation() && request === navigationRequest.current) entityNavigation.clearSelection();
        } catch (reason) {
          if (request === navigationRequest.current) {
            setError(reason instanceof Error ? reason.message : 'No se pudieron obtener las Conexiones Técnicas.');
            entityNavigation.clearSelection();
          }
        }
        return;
      }

      const requested = requestedId
        ? effectiveConnectors.find(connector => connectorMatches(connector, requestedId))
          ?? (openedConnector && connectorMatches(openedConnector, requestedId) ? openedConnector : { id: requestedId })
        : undefined;
      if (!requested) {
        if (!catalogTrackingQuery.isSuccess) return;
        editorRequest.current += 1;
        setSelectedId('');
        setEditorMode('idle');
        setForm(emptyForm);
        setValidationErrors({});
        formSnapshot.current = emptyForm;
        entityNavigation.clearSelection();
        return;
      }

      if (currentMode === 'view' && requestedMode === 'edit' && requestedId === currentId) {
        if (!canEditType(form.type) || hasActiveTechnicalCatalogWork(requested)) {
          entityNavigation.replaceSelection(currentId, 'view');
          if (hasActiveTechnicalCatalogWork(requested)) setError('El Conector tiene un cambio gobernado en curso y no puede modificarse.');
          return;
        }
        // La ficha ya fue leída al abrir. Conservar sus valores y su versión original.
        formSnapshot.current = structuredClone(form);
        setValidationErrors({});
        setEditorMode('edit');
        return;
      }

      if (currentMode === 'edit' && requestedMode === 'view' && requestedId === currentId) {
        setForm(structuredClone(formSnapshot.current));
        setValidationErrors({});
        setEditorMode('view');
        return;
      }

      const opened = await applyConnectorNavigation(requested, requestedMode);
      if (!opened && request === navigationRequest.current) {
        entityNavigation.clearSelection();
      }
    })();
  }, [
    applyConnectorNavigation,
    applyCreateNavigation,
    canCreate,
    canEdit,
    canEditType,
    catalogLoaded,
    catalogTrackingQuery.isSuccess,
    editorMode,
    effectiveConnectors,
    entityNavigation.clearSelection,
    entityNavigation.navigation.id,
    entityNavigation.navigation.mode,
    entityNavigation.replaceSelection,
    form,
    hasUnsavedChanges,
    busy,
    selectedId,
    setError,
  ]);

  return {
    retentionReviewReceipt,
    canEdit: canEditType(form.type),
    deleteMode,
    catalog,
    connectors: effectiveConnectors,
    technicalConnections: effectiveTechnicalConnections,
    selectedId,
    editorMode,
    form,
    runs: runHistory.items,
    runHistory,
    total: catalogTrackingQuery.data?.total ?? 0,
    totalCount: catalogTrackingQuery.data?.totalCount ?? 0,
    page: catalogTrackingQuery.data?.page ?? parameters.page,
    loading: busy,
    testingConnection,
    tableLoading,
    catalogLoading,
    message,
    error: error
      || (deletePolicy.error instanceof Error ? deletePolicy.error.message : '')
      || (connectorStatesQuery.error instanceof Error ? connectorStatesQuery.error.message : '')
      || (technicalConnectionStatesQuery.error instanceof Error ? technicalConnectionStatesQuery.error.message : ''),
    validationErrors,
    pendingDelete,
    testOutput,
    runDetail,
    technicalPlatformMap,
    selectedConnector,
    editorTitle,
    editorSubtitle,
    load,
    selectConnector,
    openConnector,
    newConnector,
    chooseTechnicalConnection,
    update,
    saveConnector,
    deleteConnector,
    toggleConnectorStatus,
    testConnector,
    startEditing,
    requestDelete,
    cancelEditing,
    closeEditor,
    setPendingDelete,
    setTestOutput,
    setRunDetail,
  };
}
