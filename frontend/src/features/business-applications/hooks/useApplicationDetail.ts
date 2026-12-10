import { useEffect, useRef, useState } from 'react';
import { isCancelledError, useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { mergePreservingGovernedEntityMetadata } from '@/shared/governed-operations/governedEntityState';
import { governedOperationsOf } from '../domain/businessApplicationRecords';
import { api, ApiError } from '@/services/api';
import { isQueryCancellation } from '@/services/queryCancellation';
import type { AnyRecord } from '../../../utils/display';
import type { AppDetail } from '../components/BusinessApplicationDetailPanels';
import type { ApplicationRecord } from '../domain/businessApplicationTypes';
import {
  loadApplicationAccessModel,
  loadApplicationConnectorLinks,
  loadBusinessApplicationRecords,
  loadApplicationOwnerPeople,
  loadApplicationRoleHierarchy,
} from '../api/businessApplicationRepository';
import type { ActiveTab } from '../domain/businessApplicationModel';

type DetailScope = 'people-directory' | 'connectors' | 'access-model' | 'role-hierarchy';
type DetailSlice = Partial<AppDetail>;

export interface ApplicationDetailAvailability {
  connectors: boolean;
  accessModel: boolean;
}

interface ApplicationDetailOptions {
  canReadTechnicalAccess?: boolean;
  initialTab: ActiveTab;
  setError: (message: string) => void;
  ensureConnectors: () => Promise<AnyRecord[]>;
}

export function useApplicationDetail({
  canReadTechnicalAccess = true,
  initialTab,
  setError,
  ensureConnectors,
}: ApplicationDetailOptions) {
  const queryClient = useQueryClient();
  const [detail, setDetail] = useState<AppDetail | null>(null);
  const [activeTab, setActiveTab] = useState<ActiveTab>(initialTab);
  const [loadingScopes, setLoadingScopes] = useState<Set<string>>(() => new Set());
  const loadedScopes = useRef(new Set<string>());
  const scopeData = useRef(new Map<string, DetailSlice>());
  const pendingScopes = useRef(new Map<string, Promise<DetailSlice>>());
  const scopeControllers = useRef(new Map<string, AbortController>());

  const detailId = detail?.application?.id ?? '';
  useEffect(() => () => {
    for (const [key, controller] of scopeControllers.current)
      if (detailId && key.startsWith(`${detailId}:`)) controller.abort();
  }, [detailId]);
  useEffect(() => () => { for (const controller of scopeControllers.current.values()) controller.abort(); }, []);
  const detailQuery = useQuery<ApplicationRecord>({
    ...DOMAIN_QUERIES.businessApplications.item,
    queryKey: DOMAIN_QUERIES.businessApplications.keys.item(String(detailId)),
    enabled: Boolean(detailId),
    queryFn: ({ signal }) => api.get<ApplicationRecord>('applications', String(detailId), signal),
    meta: governedOperationItemQueryMeta<ApplicationRecord>(
      'BusinessApplication',
      loadBusinessApplicationRecords,
    ),
    refetchOnMount: 'always',
    refetchOnWindowFocus: false,
    refetchInterval: governedOperationFallbackInterval(governedOperationsOf(detail?.application)),
    refetchIntervalInBackground: false,
    retry: false,
  });
  useEffect(() => {
    const fresh = detailQuery.data;
    if (!fresh || String(fresh.id) !== String(detailId)) return;
    // La identidad provisional de una apertura espera la lectura explícita del servidor.
    setDetail(previous => previous && String(previous.application.id) === String(fresh.id)
      && (previous.application.code || previous.application.name)
      ? { ...previous, application: mergePreservingGovernedEntityMetadata(previous.application, fresh) }
      : previous);
  }, [detailQuery.dataUpdatedAt, detailId]);
  useEffect(() => {
    if (!detailQuery.error) return;
    setError(detailQuery.error.message || 'No se pudo actualizar la Aplicación.');
    if (detailQuery.error instanceof ApiError && detailQuery.error.status === 404)
      setDetail(previous => previous ? { ...previous, application: { ...previous.application, isDeleted: true } } : previous);
  }, [detailQuery.error]);
  const loadingDetail = detailQuery.isLoading || loadingScopes.size > 0
    || Boolean(detailId && !detailQuery.isError && !detail?.application.code && !detail?.application.name);
  const detailAvailability: ApplicationDetailAvailability = {
    connectors: Boolean(detailId && loadedScopes.current.has(scopeKey(detailId, 'connectors'))),
    accessModel: Boolean(detailId && loadedScopes.current.has(scopeKey(detailId, 'access-model'))),
  };

  useEffect(() => {
    if (!detail || !detailId) return;
    void loadTabData(activeTab, detail);
  }, [activeTab, canReadTechnicalAccess, detailId]);
  useEffect(() => {
    if (canReadTechnicalAccess) return;
    for (const [key, controller] of scopeControllers.current)
      if (key.endsWith(':access-model') || key.endsWith(':role-hierarchy')) controller.abort();
  }, [canReadTechnicalAccess]);

  function scopeKey(businessApplicationId: string, scope: DetailScope) {
    return `${businessApplicationId}:${scope}`;
  }

  function setScopeLoading(key: string, loading: boolean) {
    setLoadingScopes(previous => {
      const next = new Set(previous);
      if (loading) next.add(key);
      else next.delete(key);
      return next;
    });
  }

  async function requestScope(
    scope: DetailScope,
    sourceDetail: AppDetail,
    loader: (signal: AbortSignal) => Promise<DetailSlice>,
    force = false,
  ): Promise<DetailSlice> {
    const businessApplicationId = String(sourceDetail.application?.id ?? '');
    if (!businessApplicationId) return {};
    const key = scopeKey(businessApplicationId, scope);

    if (force) {
      loadedScopes.current.delete(key);
      scopeData.current.delete(key);
    }
    if (loadedScopes.current.has(key)) return scopeData.current.get(key) ?? {};

    const pending = pendingScopes.current.get(key);
    if (pending) return pending;

    const controller = new AbortController();
    scopeControllers.current.set(key, controller);
    const request = loader(controller.signal);
    pendingScopes.current.set(key, request);
    setScopeLoading(key, true);
    try {
      const data = await request;
      if (controller.signal.aborted) throw new DOMException('Consulta cancelada.', 'AbortError');
      loadedScopes.current.add(key);
      scopeData.current.set(key, data);
      setDetail(previous => previous && previous.application?.id === businessApplicationId
        ? { ...previous, ...data }
        : previous);
      return data;
    } finally {
      if (pendingScopes.current.get(key) === request) {
        pendingScopes.current.delete(key);
        setScopeLoading(key, false);
      }
      if (scopeControllers.current.get(key) === controller) scopeControllers.current.delete(key);
    }
  }

  async function loadTabData(tab: ActiveTab, sourceDetail: AppDetail, force = false) {
    try {
      if (tab === 'responsables') {
        await requestScope('people-directory', sourceDetail,
          signal => loadApplicationOwnerPeople(sourceDetail.application, signal), force);
        return;
      }
      if (tab === 'conectores') {
        await Promise.all([
          ensureConnectors(),
          requestScope(
            'connectors',
            sourceDetail,
            signal => loadApplicationConnectorLinks(sourceDetail.application, signal),
            force,
          ),
        ]);
        return;
      }
      if (tab === 'technicalroles') {
        if (!canReadTechnicalAccess) return;
        const [, accessModel] = await Promise.all([
          ensureConnectors(),
          requestScope(
            'access-model',
            sourceDetail,
            signal => loadApplicationAccessModel(sourceDetail.application, signal),
            force,
          ),
          requestScope('connectors', sourceDetail, signal => loadApplicationConnectorLinks(sourceDetail.application, signal), force),
        ]);
        await requestScope(
          'role-hierarchy',
          { ...sourceDetail, ...accessModel },
          () => loadApplicationRoleHierarchy(accessModel.technicalRoles ?? sourceDetail.technicalRoles),
          force,
        );
        return;
      }
      if (tab === 'permisos') {
        if (!canReadTechnicalAccess) return;
        await Promise.all([
          ensureConnectors(),
          requestScope(
            'access-model',
            sourceDetail,
            signal => loadApplicationAccessModel(sourceDetail.application, signal),
            force,
          ),
          requestScope('connectors', sourceDetail, signal => loadApplicationConnectorLinks(sourceDetail.application, signal), force),
        ]);
        return;
      }
    } catch (error) {
      if (isQueryCancellation(error)) return;
      setError(error instanceof Error
        ? error.message
        : 'No se pudieron cargar los datos de la sección seleccionada.');
    }
  }

  async function openDetail(app: AnyRecord, tab: ActiveTab = initialTab) {
    for (const controller of scopeControllers.current.values()) controller.abort();
    scopeControllers.current.clear();
    loadedScopes.current.clear();
    scopeData.current.clear();
    pendingScopes.current.clear();
    setLoadingScopes(new Set());
    setError('');
    setActiveTab(tab);
    setDetail({
      application: app,
      links: [],
      technicalRoles: [],
      technicalPermissions: [],
      technicalRolePermissions: [],
      technicalRoleCompositions: [],
      persons: [],
    });
  }

  async function openDetailById(
    applicationId: string,
    tab: ActiveTab = initialTab,
  ): Promise<AnyRecord | null> {
    await openDetail({ id: applicationId }, tab);
    try {
      const fresh = await queryClient.fetchQuery({
        queryKey: DOMAIN_QUERIES.businessApplications.keys.item(applicationId),
        queryFn: ({ signal }) => api.get<ApplicationRecord>('applications', applicationId, signal),
        meta: governedOperationItemQueryMeta<ApplicationRecord>(
          'BusinessApplication',
          loadBusinessApplicationRecords,
        ),
        staleTime: 0,
      });
      setDetail(previous => previous
        && String(previous.application.id) === applicationId
        ? { ...previous, application: mergePreservingGovernedEntityMetadata(previous.application, fresh) }
        : previous);
      return fresh;
    } catch (error) {
      if (isQueryCancellation(error) || isCancelledError(error)) return null;
      setError(error instanceof Error
        ? error.message
        : 'No se pudo cargar la ficha de la Aplicación.');
      if (error instanceof ApiError && error.status === 404) {
        setDetail(previous => previous
          && String(previous.application.id) === applicationId
          ? { ...previous, application: { ...previous.application, isDeleted: true } }
          : previous);
      }
      return null;
    }
  }

  async function reloadDetail(tab = activeTab, onApplicationReloaded?: (application: AnyRecord) => void) {
    if (!detail) return;
    const appId = detail.application?.id;
    if (!appId) return;
    // Los cambios de vínculos también avanzan la versión del agregado.
    try {
      const fresh = await queryClient.fetchQuery({
        queryKey: DOMAIN_QUERIES.businessApplications.keys.item(String(appId)),
        queryFn: ({ signal }) => api.get<ApplicationRecord>('applications', appId, signal),
        meta: governedOperationItemQueryMeta<ApplicationRecord>(
          'BusinessApplication',
          loadBusinessApplicationRecords,
        ),
        staleTime: 0,
      });
      const currentApplication = mergePreservingGovernedEntityMetadata(detail.application, fresh);
      const current = { ...detail, application: currentApplication };
      setDetail(previous => previous?.application?.id === appId
        ? { ...previous, application: mergePreservingGovernedEntityMetadata(previous.application, fresh) }
        : previous);
      await loadTabData(tab, current, true);
      onApplicationReloaded?.(fresh);
    } catch (error) {
      if (isQueryCancellation(error) || isCancelledError(error)) return;
      setError(error instanceof Error ? error.message : 'No se pudo actualizar la ficha de la Aplicación.');
    }
  }

  return {
    detail,
    setDetail,
    activeTab,
    setActiveTab,
    loadingDetail,
    detailAvailability,
    detailUnavailable: detailQuery.isError || Boolean(detail?.application.isDeleted),
    openDetail,
    openDetailById,
    reloadDetail,
  };
}
