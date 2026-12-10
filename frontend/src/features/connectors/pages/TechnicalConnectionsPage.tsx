import {
  extractGovernedResultMetadata,
  useGovernedOperationToast,
} from '@/shared/governed-operations/GovernedOperationToastProvider';
import { mergePreservingGovernedEntityMetadata } from '@/shared/governed-operations/governedEntityState';
import { Link2 } from 'lucide-react';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import type { SplitLayoutManager } from '@/shared/ui/SplitLayout/types';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { ModelActionReasonModal } from '@/shared/governed-operations/ModelActionReasonModal';
import { confirmDiscardUnsavedChanges } from '@/shared/forms/confirmDiscardUnsavedChanges';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useModelReasonPolicies, type ModelReasonOperation } from '@/shared/governed-operations/useModelReasonPolicies';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { useUnsavedChangesBeforeUnload } from '@/shared/hooks/useUnsavedChangesBeforeUnload';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';
import { TechnicalConnectionEditor } from '../components/TechnicalConnectionEditor';
import { useConnectorCatalogTable, type CatalogRow } from '../components/useConnectorCatalogTable';
import { useTechnicalCatalogTableQuery } from '../hooks/useTechnicalCatalogTableQuery';
import { useScopedTechnicalCatalogStates } from '../hooks/useScopedTechnicalCatalogStates';
import { toConnectorCatalogItem } from '../api/technicalCatalogTableRepository';
import { useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from 'react';
import { buildTechnicalConnectionEdits } from '../technicalConnectionUpdate';
import { useConnectorEntityNavigation } from '../hooks/useConnectorEntityNavigation';
import { api } from '../../../services/api';
import { entityLabel } from '../../../utils/display';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { connectorMatches } from '../connectorModel';
import type { CatalogItem, CatalogResponse, ConnectorKind, TechnicalConnection, TechnicalConnectionForm } from '../connectorTypes';
import {
  buildTechnicalConnectionPayload,
  defaultsForTechnicalConnectionType,
  emptyTechnicalConnectionForm,
  formFromTechnicalConnection,
} from '../technicalConnectionModel';
import {
  applyGovernedEntityStates,
  hasActiveTechnicalCatalogWork,
} from '../governedConnectorState';
import { canToggleConfiguredStatus, isActiveConfiguredStatus } from '@/shared/status/configuredStatus';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { validateTechnicalConnectionForm, type TechnicalConnectionValidationErrors } from '../technicalConnectionValidation';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { technicalConnectionListColumns } from '@/features/reports-catalog/report-columns/technicalAccessListColumns';

export function TechnicalConnectionsPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps) {
  const permissions = useCatalogPermissions('TechnicalConnection');
  if (!permissions.read) {
    return <PageContainer><p role="status">No tenés permiso para consultar conexiones técnicas.</p></PageContainer>;
  }
  return <TechnicalConnectionsCatalog pageSize={pageSize} permissions={permissions} />;
}

function TechnicalConnectionsCatalog({ pageSize, permissions }: { pageSize: number; permissions: ReturnType<typeof useCatalogPermissions> }) {
  const canRotate = useResourcePermission('TechnicalConnection.RotateCredentials');
  const canChangeAuthentication = useResourcePermission('TechnicalConnection.UpdateAuthenticationConnection');
  const canChangeAuthenticationRef = useRef(canChangeAuthentication);
  canChangeAuthenticationRef.current = canChangeAuthentication;
  const canEdit = permissions.update || canRotate;
  const resolveReasonPolicies = useModelReasonPolicies('TechnicalConnection');
  const rotatePolicy = useActionExecutionPolicy({ entityType: 'TechnicalConnection', operationType: 'RotateCredentials' });
  const queryClient = useQueryClient();
  const entityNavigation = useConnectorEntityNavigation('technicalConnectionId');
  const { notifySuccess, notifyError } = useToastNotification();
  const [deleteTarget, setDeleteTarget] = useState<TechnicalConnection | null>(null);
  const [catalog, setCatalog] = useState<CatalogItem[]>([]);
  const [form, setForm] = useState<TechnicalConnectionForm>(emptyTechnicalConnectionForm);
  const governedStatesQuery = useScopedTechnicalCatalogStates('technicalconnections', [form.id]);
  const [validationErrors, setValidationErrors] = useState<TechnicalConnectionValidationErrors>({});
  const [validationAttempted, setValidationAttempted] = useState(false);
  const [editing, setEditing] = useState(false);
  const [loading, setLoading] = useState(false);
  const [detailLoading, setDetailLoading] = useState(false);
  const [catalogLoading, setCatalogLoading] = useState(false);
  const [catalogLoaded, setCatalogLoaded] = useState(false);
  const setError = useCallback((message: string) => { if (message) notifyError(message); }, [notifyError]);
  const setMessage = useCallback((message: string) => { if (message) notifySuccess(message); }, [notifySuccess]);
  useEffect(() => {
    const error = governedStatesQuery.error;
    if (error) notifyError(error);
  }, [governedStatesQuery.error, notifyError]);
  const [editorOpen, setEditorOpen] = useState(false);
  const { trackOperation } = useGovernedOperationToast();
  const [openedConnection, setOpenedConnection] = useState<TechnicalConnection | null>(null);
  const [search, setSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState<'All' | 'Active' | 'Inactive'>('All');
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'name', direction: 'asc' });
  const [pagination, setPagination] = useState({ page: 1, pageSize });
  const catalogTrackingQuery = useTechnicalCatalogTableQuery('technicalconnections', {
    ...pagination, search, status: statusFilter, sortBy: sort?.field ?? 'name', sortDir: sort?.direction ?? 'asc',
  });
  const connections = useMemo(() => catalogTrackingQuery.data?.items.map(toConnectorCatalogItem) ?? [], [catalogTrackingQuery.data]);
  useEffect(() => {
    if (catalogTrackingQuery.error) setError(catalogTrackingQuery.error instanceof Error
      ? catalogTrackingQuery.error.message : 'No se pudo actualizar el catálogo técnico.');
  }, [catalogTrackingQuery.error, setError]);
  const editBaseline = useRef<{ form: TechnicalConnectionForm; rowVersion?: string } | undefined>(undefined);
  const submitting = useRef(false);
  const credentialsPending = useRef(false);
  const navigationRequest = useRef(0);
  const detailCancellation = useRef<AbortController | null>(null);
  useEffect(() => () => { detailCancellation.current?.abort(); navigationRequest.current += 1; }, []);
  const observedCatalogVersion = useRef<string | undefined>(undefined);
  const pendingViewNavigationId = useRef<string | null>(null);
  const hasUnsavedChanges = editing && (credentialsPending.current || !isDeepEqual(form, editBaseline.current?.form));
  const busy = loading || detailLoading || catalogLoading;
  const tableLoading = catalogTrackingQuery.isPending || catalogLoading;
  useUnsavedChangesBeforeUnload(editorOpen && hasUnsavedChanges, loading);
  const effectiveConnections = useMemo(
    () => applyGovernedEntityStates(connections, governedStatesQuery.data),
    [connections, governedStatesQuery.data],
  );
  useEffect(() => { const controller = new AbortController(); void load(controller.signal); return () => controller.abort(); }, []);
  useEffect(() => {
    if (!editorOpen || busy || !form.id || !governedStatesQuery.data?.some(state => state.entityId === form.id && state.isDeleted)) return;
    if (!editing) {
      pendingViewNavigationId.current = null;
      entityNavigation.clearSelection();
      return;
    }
    setError('La Conexión Técnica ya no está disponible. Se conserva el formulario; no es posible guardar.');
  }, [governedStatesQuery.data, form.id, editorOpen, editing, busy, entityNavigation.clearSelection, setError]);
  useEffect(() => {
    if (!editorOpen || editing || busy || !form.id) return;
    const current = effectiveConnections.find(item => connectorMatches(item, form.id));
    if (!current || current.rowVersion === observedCatalogVersion.current) return;
    if (observedCatalogVersion.current === undefined) { observedCatalogVersion.current = current.rowVersion; return; }
    observedCatalogVersion.current = current.rowVersion;
    let active = true;
    const controller = new AbortController();
    void api.raw<TechnicalConnection>(`/api/technicalconnections/${form.id}/operationaldetail`, { signal: controller.signal })
      .then(fresh => {
        if (!active) return;
        const next = formFromTechnicalConnection(fresh);
        setOpenedConnection(mergePreservingGovernedEntityMetadata(current, fresh));
        setForm(next);
        editBaseline.current = { form: next, rowVersion: fresh.rowVersion };
      })
      .catch(reason => { if (active) setError(reason instanceof Error ? reason.message : 'No se pudo actualizar la Conexión Técnica.'); });
    return () => { active = false; controller.abort(); };
  }, [effectiveConnections, editorOpen, editing, busy, form.id]);

  async function load(signal?: AbortSignal) {
    setCatalogLoading(true);
    setError('');
    try {
      const [, connectorCatalog] = await Promise.all([
        catalogTrackingQuery.refetch({ throwOnError: true }),
        api.raw<CatalogResponse>('/api/connectors/catalog', { signal }),
        governedStatesQuery.refetch(),
      ]);
      if (signal?.aborted) return;
      if (!connectorCatalog.tipos?.length) throw new Error('No se pudo obtener el catálogo de tipos de Conector.');
      setCatalog(connectorCatalog.tipos);
      setCatalogLoaded(true);
    } catch (reason) {
      if (signal?.aborted) return;
      setError(reason instanceof Error ? reason.message : 'No se pudieron cargar las Conexiones Técnicas.');
    } finally {
      if (!signal?.aborted) setCatalogLoading(false);
    }
  }

  function update<K extends keyof TechnicalConnectionForm>(key: K, value: TechnicalConnectionForm[K]) {
    setForm((current) => {
      const next = { ...current, [key]: value };
      if (validationAttempted) setValidationErrors(validateTechnicalConnectionForm(next));
      return next;
    });
  }

  function changeType(type: ConnectorKind) {
    setForm(current => {
      const next = defaultsForTechnicalConnectionType(current, type);
      if (validationAttempted) setValidationErrors(validateTechnicalConnectionForm(next));
      return next;
    });
  }

  function createNew() {
    credentialsPending.current = false;
    const type: ConnectorKind = 'ActiveDirectoryLdap';
    const next = defaultsForTechnicalConnectionType({
      ...emptyTechnicalConnectionForm,
      type,
      technicalPlatformId: '',
    }, type);
    setForm(next);
    setValidationErrors({});
    setValidationAttempted(false);
    editBaseline.current = { form: structuredClone(next) };
    setEditorOpen(true);
    setEditing(true);
    setError('');
    setMessage('');
  }

  async function select(connection: TechnicalConnection, edit = false) {
    detailCancellation.current?.abort();
    const controller = new AbortController();
    detailCancellation.current = controller;
    setDetailLoading(true);
    setEditorOpen(false);
    const request = navigationRequest.current;
    try {
      const fresh = await api.raw<TechnicalConnection>(`/api/technicalconnections/${connection.id}/operationaldetail`, { signal: controller.signal });
      if (controller.signal.aborted || request !== navigationRequest.current) return;
      credentialsPending.current = false;
      observedCatalogVersion.current = connection.rowVersion;
      const next = formFromTechnicalConnection(fresh);
      setOpenedConnection(mergePreservingGovernedEntityMetadata(connection, fresh));
      setForm(next);
      setValidationErrors({});
      setValidationAttempted(false);
      editBaseline.current = { form: next, rowVersion: fresh.rowVersion };
      setEditorOpen(true);
      setEditing(edit);
      setError('');
      setMessage('');
    } catch (reason) {
      if (!controller.signal.aborted && request === navigationRequest.current) {
        setError(reason instanceof Error ? reason.message : 'No se pudo cargar la ficha de la Conexión Técnica.');
        entityNavigation.clearSelection();
      }
    } finally {
      if (request === navigationRequest.current) setDetailLoading(false);
    }
  }

  function requestCreate() {
    if (permissions.create) entityNavigation.selectCreate();
  }

  function requestSelect(connection: TechnicalConnection, mode: 'view' | 'edit' = 'view') {
    entityNavigation.selectEntity(String(connection.id), mode === 'edit' && !canEdit ? 'view' : mode);
  }

  async function save(event: FormEvent) {
    event.preventDefault();
    if (form.id ? !canEdit : !permissions.create) return;
    if (!editing || submitting.current) return;
    if (authenticationPermissionMissing) {
      setError('Ya no tenés permiso para modificar la conexión usada para autenticar. Se conserva el borrador.');
      return;
    }
    setValidationAttempted(true);
    const fieldErrors = validateTechnicalConnectionForm(form);
    if (Object.keys(fieldErrors).length > 0) {
      setValidationErrors(fieldErrors);
      return;
    }
    setValidationErrors({});
    const current = effectiveConnections.find(connection => connectorMatches(connection, form.id));
    if (form.id && (!current || hasActiveTechnicalCatalogWork(current) || catalogTrackingQuery.isError)) {
      setError('La Conexión Técnica no está disponible o tiene trabajo pendiente. No se puede guardar; se conserva el borrador.');
      return;
    }
    setLoading(true);
    setError('');
    submitting.current = true;
    let savedConfiguration = false;
    try {
      const preview = form.id && editBaseline.current
        ? buildTechnicalConnectionEdits(editBaseline.current.form, form, editBaseline.current.rowVersion) : null;
      if (form.id && !preview?.patch && !Object.keys(preview?.credentials ?? {}).length) {
        setError('No hay cambios en la definición para guardar. Se conserva el borrador.'); return;
      }
      const operations: ModelReasonOperation[] = [];
      const rotating = Boolean(form.id && !current?.creationPending && Object.keys(preview?.credentials ?? {}).length);
      if (!form.id || current?.creationPending) operations.push('Create');
      else {
        if (Object.keys(preview?.patch?.changes ?? {}).some(key => key !== 'status')) operations.push('UpdateAttributes');
        if (Object.hasOwn(preview?.patch?.changes ?? {}, 'status')) operations.push(form.status === 'Active' ? 'Activate' : 'Deactivate');
      }
      const modelPolicy = resolveReasonPolicies(operations);
      if (!modelPolicy || rotating && (!rotatePolicy.isReady || !rotatePolicy.operationReasonMode)) {
        setError('No se pudo resolver la política de Motivo. Se conserva el borrador.'); return;
      }
      const policy = rotating ? {
        mode: modelPolicy.mode === 'Required' || rotatePolicy.operationReasonMode === 'Required' ? 'Required' as const
          : modelPolicy.mode === 'Optional' || rotatePolicy.operationReasonMode === 'Optional' ? 'Optional' as const : 'Hidden' as const,
        requiredByApproval: modelPolicy.requiredByApproval || rotatePolicy.operationReasonRequiredByApproval === true,
      } : modelPolicy;
      const reason = await confirmOperationReason(form.id ? 'edit' : 'create', policy, form.operationReason,
        operationReason => setForm(current => ({ ...current, operationReason })));
      if (reason === null) return;
      if (changesAuthentication && !canChangeAuthenticationRef.current) {
        setError('Ya no tenés permiso para modificar la conexión usada para autenticar. Se conserva el borrador.');
        return;
      }
      const payload = { ...buildTechnicalConnectionPayload(form), operationReason: reason };
      const isCreate = !form.id;
      let saved: TechnicalConnection;
      if (form.id) {
        const baseline = editBaseline.current;
        if (!baseline || baseline.form.id !== form.id) throw new Error('Falta la versión original. Recargue la Conexión Técnica.');
        const edits = buildTechnicalConnectionEdits(baseline.form, form, baseline.rowVersion);
        credentialsPending.current = Object.keys(edits.credentials).length > 0;
        const command = edits.patch || Object.keys(edits.credentials).length
          ? {
            rowVersion: baseline.rowVersion, operationReason: reason, changes: {
              ...edits.patch?.changes,
              ...(Object.keys(edits.credentials).length ? { credentials: edits.credentials } : {})
            }
          } : null;
        saved = command
          ? await api.raw<TechnicalConnection>(`/api/technicalconnections/${form.id}`, { method: 'PATCH', body: JSON.stringify(command) })
          : { id: form.id, name: form.name, rowVersion: baseline.rowVersion };
        editBaseline.current = { form: structuredClone(form), rowVersion: saved.rowVersion };
        savedConfiguration = command !== null;
        if (edits.patch && !saved.governedTask && baseline.form.technicalPlatformId !== form.technicalPlatformId) {
          // La respuesta ya confirmó el cambio de Conexión y de sus Cuentas.
          // Invalidar sólo las consultas de pertenencia actual, una vez por mutación.
          const domains = [DOMAIN_QUERIES.technicalConnections.keys.domain, DOMAIN_QUERIES.connectors.keys.domain,
          DOMAIN_QUERIES.accounts.keys.domain, DOMAIN_QUERIES.technicalRoles.keys.domain,
          DOMAIN_QUERIES.technicalPermissions.keys.domain];
          await Promise.all([
            ...domains.map(queryKey => queryClient.invalidateQueries({ queryKey })),
            queryClient.invalidateQueries({
              predicate: query =>
                query.queryKey[0] === DOMAIN_QUERIES.persons.keys.accountsTab('')[0]
                || (query.queryKey[0] === DOMAIN_QUERIES.persons.keys.domain[0]
                  && ['accounts', 'access-summary', 'current-account-access'].includes(String(query.queryKey[2])))
            }),
          ]);
        }
        if (Object.keys(edits.credentials).length) {
          credentialsPending.current = false;
          const clean = formFromTechnicalConnection(saved);
          setForm(clean);
          editBaseline.current = { form: clean, rowVersion: saved.rowVersion };
        }
        if (!edits.patch && !Object.keys(edits.credentials).length) {
          setEditing(false);
          setEditorOpen(false);
          entityNavigation.clearSelection();
          setMessage('No hay cambios para guardar.');
          return;
        }
      } else saved = await api.post<TechnicalConnection>('/api/technicalconnections/create', payload);
      const meta = extractGovernedResultMetadata(saved, String(saved.id ?? form.id ?? ''));
      trackOperation({
        kind: 'technicalConnection',
        action: isCreate ? 'create' : 'update',
        entityId: String(saved.id ?? meta.entityId ?? ''),
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: String(form.name || saved.name || '').trim(),
      });
      setValidationAttempted(false);
      setEditing(false);
      setEditorOpen(false);
      entityNavigation.clearSelection();
      await load();
    } catch (reason) {
      const detail = reason instanceof Error ? reason.message : 'No se pudo guardar la Conexión Técnica.';
      setError(savedConfiguration ? `Los datos generales ya se guardaron; las credenciales no. Se conservó la edición para reintentar. ${detail}` : detail);
    } finally {
      submitting.current = false;
      setLoading(false);
    }
  }

  async function deleteConnection(connection: TechnicalConnection, operationReason: string | null): Promise<boolean> {
    if (hasActiveTechnicalCatalogWork(connection)) {
      setError('La Conexión Técnica ya tiene un cambio gobernado en curso.');
      return false;
    }
    setLoading(true);
    setError('');
    try {
      const result = await api.post<{ deleted?: boolean; Deleted?: boolean }>(`/api/technicalconnections/${connection.id}/delete`, { operationReason });
      const deleted = Boolean(result.deleted ?? result.Deleted);
      const meta = extractGovernedResultMetadata(result, String(connection.id));
      trackOperation({
        kind: 'technicalConnection',
        action: 'delete',
        entityId: String(connection.id),
        taskId: deleted ? null : meta.taskId,
        initialStatus: deleted ? null : meta.initialStatus,
        itemLabel: String(connection.name || entityLabel(connection)).trim(),
      });
      if (form.id === connection.id) {
        setEditorOpen(false);
        setEditing(false);
        entityNavigation.clearSelection();
      }
      if (deleted) {
        setForm(emptyTechnicalConnectionForm);
        setEditing(false);
        await load();
      } else {
        await catalogTrackingQuery.refetch();
      }
      return true;
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'No se pudo eliminar la Conexión Técnica.');
      return false;
    } finally {
      setLoading(false);
    }
  }

  async function toggleConnectionStatus(connection: TechnicalConnection) {
    if (submitting.current) return;
    if (hasUnsavedChanges) { setError('Guarde o descarte la edición antes de cambiar el estado de la Conexión Técnica.'); return; }
    if (hasActiveTechnicalCatalogWork(connection)) {
      setError('La Conexión Técnica ya tiene un cambio gobernado en curso.');
      return;
    }
    submitting.current = true;
    setLoading(true); setError('');
    try {
      const before = formFromTechnicalConnection(connection);
      if (!canToggleConfiguredStatus(before.status)) throw new Error('El estado configurado de la Conexión Técnica no admite la acción rápida Activar/Desactivar.');
      const activate = !isActiveConfiguredStatus(before.status);
      const policy = resolveReasonPolicies([activate ? 'Activate' : 'Deactivate']);
      if (!policy) { setError('No se pudo resolver la política de Motivo.'); return; }
      const operationReason = await confirmOperationReason('edit', policy, '', () => { }, {
        title: `${activate ? 'Activar' : 'Desactivar'} Conexión Técnica`, confirmLabel: activate ? 'Activar' : 'Desactivar',
        message: `¿${activate ? 'Activar' : 'Desactivar'} la Conexión Técnica "${entityLabel(connection)}"?`,
      });
      if (operationReason === null) return;
      const edits = buildTechnicalConnectionEdits(before, { ...before, status: activate ? 'Active' : 'Inactive' }, connection.rowVersion);
      if (!edits.patch) return;
      const saved = await api.raw<TechnicalConnection>(`/api/technicalconnections/${connection.id}`, { method: 'PATCH', body: JSON.stringify({ ...edits.patch, operationReason }) });
      const meta = extractGovernedResultMetadata(saved, String(connection.id));
      trackOperation({
        kind: 'technicalConnection',
        action: activate ? 'activate' : 'deactivate',
        entityId: String(connection.id),
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: String(connection.name || entityLabel(connection)).trim(),
      });
      await load();
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'No se pudo cambiar el estado de la Conexión Técnica.');
    } finally {
      submitting.current = false;
      setLoading(false);
    }
  }

  const catalogSelected = effectiveConnections.find(item => connectorMatches(item, form.id));
  const selectedSource = catalogSelected && openedConnection && connectorMatches(openedConnection, form.id)
    ? {
      ...catalogSelected, ...openedConnection,
      governedOperations: catalogSelected.governedOperations,
      pendingOperations: catalogSelected.pendingOperations
    } : catalogSelected ?? (openedConnection && connectorMatches(openedConnection, form.id) ? openedConnection : undefined);
  const selected = selectedSource ? applyGovernedEntityStates([selectedSource], governedStatesQuery.data)[0] : undefined;
  const authenticationEdits = selected?.usedForAuthentication && editing && editBaseline.current?.rowVersion
    ? buildTechnicalConnectionEdits(editBaseline.current.form, form, editBaseline.current.rowVersion) : null;
  const changesAuthentication = Boolean(authenticationEdits && (
    Object.keys(authenticationEdits.credentials).length
    || Object.hasOwn(authenticationEdits.patch?.changes ?? {}, 'configuration')
    || Object.hasOwn(authenticationEdits.patch?.changes ?? {}, 'type')));
  const authenticationPermissionMissing = changesAuthentication && !canChangeAuthentication;

  async function confirmDiscardChanges() {
    return !hasUnsavedChanges || await confirmDiscardUnsavedChanges();
  }

  async function cancelEditing() {
    if (busy || !editing || !await confirmDiscardChanges()) return;
    credentialsPending.current = false;
    const baseline = editBaseline.current;
    if (form.id && baseline?.form.id === form.id) {
      setForm(structuredClone(baseline.form));
      setValidationErrors({});
      setValidationAttempted(false);
      pendingViewNavigationId.current = String(form.id);
      setEditing(false);
      entityNavigation.replaceSelection(String(form.id), 'view');
      return;
    }
    setEditorOpen(false);
    setEditing(false);
    setForm(emptyTechnicalConnectionForm);
    setValidationErrors({});
    setValidationAttempted(false);
    entityNavigation.clearSelection();
  }

  async function closeEditor() {
    if (busy) return false;
    if (!await confirmDiscardChanges()) return false;
    detailCancellation.current?.abort();
    navigationRequest.current += 1;
    credentialsPending.current = false;
    setEditorOpen(false);
    setEditing(false);
    setForm(emptyTechnicalConnectionForm);
    setValidationErrors({});
    setValidationAttempted(false);
    entityNavigation.clearSelection();
    return true;
  }
  function requestDelete(connection: TechnicalConnection) {
    if (hasUnsavedChanges) {
      setError('Guarde o descarte los cambios de la edición antes de eliminar la Conexión Técnica.');
      return;
    }
    setDeleteTarget(connection);
  }

  useEffect(() => {
    if (busy || !catalogLoaded) return;

    const routeMode = entityNavigation.navigation.mode;
    const requestedMode = routeMode === 'edit' && !canEdit && !editing ? 'view'
      : routeMode === 'create' && !permissions.create && (!editorOpen || form.id) ? null : routeMode;
    const requestedId = entityNavigation.navigation.id === null
      ? null
      : String(entityNavigation.navigation.id);
    const currentMode = !editorOpen
      ? null
      : !form.id
        ? 'create'
        : editing
          ? 'edit'
          : 'view';
    const currentId = currentMode === 'create' ? null : form.id ? String(form.id) : null;
    if (pendingViewNavigationId.current) {
      const reachedView = requestedMode === 'view'
        && requestedId === pendingViewNavigationId.current;
      if (!reachedView) return;
      pendingViewNavigationId.current = null;
    }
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
        setEditorOpen(false);
        setEditing(false);
        setForm(emptyTechnicalConnectionForm);
        return;
      }

      if (requestedMode === 'create') {
        createNew();
        return;
      }

      const requested = requestedId
        ? effectiveConnections.find(connection => connectorMatches(connection, requestedId))
        ?? (openedConnection && connectorMatches(openedConnection, requestedId) ? openedConnection : { id: requestedId })
        : undefined;
      if (!requested) {
        if (!catalogTrackingQuery.isSuccess) return;
        setEditorOpen(false);
        setEditing(false);
        setForm(emptyTechnicalConnectionForm);
        entityNavigation.clearSelection();
        return;
      }

      if (currentMode === 'view' && requestedMode === 'edit' && requestedId === currentId) {
        if (hasActiveTechnicalCatalogWork(requested)) {
          entityNavigation.replaceSelection(currentId, 'view');
          setError('La Conexión Técnica tiene un cambio gobernado en curso y no puede modificarse.');
          return;
        }
        // Cambia el modo local; el guardado mantiene la versión leída al abrir la ficha.
        editBaseline.current = { form: structuredClone(form), rowVersion: editBaseline.current?.rowVersion };
        setValidationErrors({});
        setValidationAttempted(false);
        setEditing(true);
        return;
      }

      await select(requested, requestedMode === 'edit');
    })();
  }, [
    catalogLoaded,
    catalogTrackingQuery.isSuccess,
    canEdit,
    permissions.create,
    editing,
    editorOpen,
    effectiveConnections,
    entityNavigation.clearSelection,
    entityNavigation.navigation.id,
    entityNavigation.navigation.mode,
    entityNavigation.replaceSelection,
    form,
    hasUnsavedChanges,
    busy,
    setError,
  ]);

  const { rows, columns, selectedRow } = useConnectorCatalogTable({
    items: effectiveConnections, kind: 'connections', catalog, serverPaging: true,
    selectedId: editorOpen ? form.id : undefined,
    selectedItem: selected,
    platformMap: new Map(),
    onSelect: row => requestSelect(row as TechnicalConnection), onOpen: row => requestSelect(row as TechnicalConnection),
    onEdit: canEdit ? row => requestSelect(row as TechnicalConnection, 'edit') : undefined,
    onDelete: permissions.delete ? row => void requestDelete(row as TechnicalConnection) : undefined,
    onToggleStatus: row => void toggleConnectionStatus(row as TechnicalConnection), busy, sort,
    canToggleStatus: status => isActiveConfiguredStatus(status) ? permissions.deactivate : permissions.activate,
    onSort: field => { setSort(current => nextColumnSort(current, field)); setPagination(current => ({ ...current, page: 1 })); }
  });
  const page = catalogTrackingQuery.data?.page ?? pagination.page;
  const total = catalogTrackingQuery.data?.total ?? 0;
  const visibleColumns = columns.filter(column => column.field !== 'createdAt' && column.field !== 'updatedAt');
  const manager: SplitLayoutManager<CatalogRow> = {
    selectedItem: selectedRow, isOpen: editorOpen,
    isCreating: editorOpen && !form.id, isEditing: editing && Boolean(form.id),
    openView: row => { requestSelect(row.raw as TechnicalConnection); },
    openEdit: row => { requestSelect(row.raw as TechnicalConnection, 'edit'); },
    setSelectedItem: row => { if (row) requestSelect(row.raw as TechnicalConnection); },
    openModal: requestCreate,
    closeModal: closeEditor,
  };
  const editor = <TechnicalConnectionEditor key={form.id || 'new'} form={form} selected={selected} catalog={catalog}
    errors={validationErrors}
    editing={editing} loading={busy} unavailable={Boolean(form.id && !selected) || catalogTrackingQuery.isError} update={update}
    changeType={changeType} authenticationPermissionMissing={authenticationPermissionMissing}
    beforeTaskNavigate={closeEditor}
    onSubmit={event => void save(event)}
    onEdit={canEdit && (permissions.update || !selected?.usedForAuthentication || canChangeAuthentication)
      ? () => selected && requestSelect(selected, 'edit') : undefined}
    onDelete={permissions.delete ? () => selected && void requestDelete(selected) : undefined} onCancel={() => void cancelEditing()}
    onClose={() => void closeEditor()} />;
  const reportContext = useMemo<Readonly<Record<string, string>>>(() => ({
    search: search.trim(),
    status: statusFilter === 'All' ? '' : statusFilter,
    sortBy: sort?.field ?? 'name',
    sortDir: sort?.direction ?? 'asc',
  }), [search, sort?.direction, sort?.field, statusFilter]);
  return <PageContainer className="connectorCatalogPage">
    <SplitLayout<CatalogRow> pageHeader={<PageHeader title="Conexiones técnicas" icon={<IconBadge icon={<Link2 size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" className="rounded-lg shrink-0" />}
      description="Destinos y credenciales reutilizados por los Conectores." />}
      breadcrumbActionsSlot={
        <CatalogReportExportAction
          reportCode="LIST_TECHNICAL_CONNECTIONS"
          title="Listado de Conexiones técnicas"
          columns={technicalConnectionListColumns}
          total={total}
          loading={tableLoading}
          filters={reportContext}
        />
      }
      title="Listado" rows={rows} columns={visibleColumns} expandedColumns={visibleColumns}
      getRowId={row => row.id} getItemTitle={row => row.name || row.code || 'Conexión'} loading={tableLoading}
      total={total} totalCount={catalogTrackingQuery.data?.totalCount ?? 0} page={page} pageSize={pagination.pageSize}
      onPageChange={(next, pageSize) => setPagination({ page: next, pageSize })} manager={manager}
      layoutMode="modal" modalMinHeight="small" modalHeight="auto" modalWidth="extra-wide" hasTabs expandedMaxWidth="wide"
      enableItemNavigation={!busy && !editing} onNavigateNext={manager.openView} onNavigatePrevious={manager.openView}
      createAction={permissions.create ? { label: 'Crear', tooltip: 'Crear conexión', disabled: busy } : undefined} createTitle="Nueva Conexión Técnica" editTitle={form.name || 'Conexión Técnica'}
      entitySingular="conexión" entityPlural="conexiones" showColumnHeaders showListHeader={false}
      searchSlot={<SearchInput value={search} placeholder="Buscar por código, nombre o descripción..." onSearchChange={value => { setSearch(value); setPagination(current => ({ ...current, page: 1 })); }} />}
      filterSlot={<PillGroup groups={{
        id: 'status',
        options: [
          { label: 'Todos', value: 'All' },
          { label: 'Activos', value: 'Active' },
          { label: 'Inactivos', value: 'Inactive' },
        ],
        value: statusFilter,
        onChange: value => {
          setStatusFilter(value as 'All' | 'Active' | 'Inactive');
          setPagination(current => ({ ...current, page: 1 }));
        },
      }} />}
      actionsSlot={<RefreshButton onRefresh={() => void load()} loading={catalogLoading} disabled={editing || detailLoading || loading} />}
      createSlot={permissions.create ? editor : undefined} editSlot={editor} />
    {deleteTarget && <ModelActionReasonModal item={{
      id: String(deleteTarget.id), name: entityLabel(deleteTarget),
      status: String(deleteTarget.status ?? 'Inactive')
    }} entityType="TechnicalConnection" entityLabel="conexión técnica"
      entityArticle="la" action="Delete" onClose={() => setDeleteTarget(null)}
      onSave={(_, reason) => deleteConnection(deleteTarget, reason)} />}
  </PageContainer>;
}
