import { useCallback, useEffect, useMemo, useState } from 'react';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useSystemTimeZone } from '@/services/systemTimeZone';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useAuth } from '@/features/auth/AuthContext';
import {
  buildDashboardRangeQuery,
  fetchWorkbenchDashboard,
  fetchWorkerQueueMetrics,
} from '../api/dashboardRepository';
import {
  mapToAttentionAlerts,
  mapToDashboardData,
  mapToExecutiveKpis,
} from '../domain/mappers/dashboardMapper';
import type {
  AttentionAlert,
  DashboardExecutiveKpis,
  DashboardGovernanceData,
  DashboardOperationsData,
  DashboardRangeMode,
  DashboardTaskProgressData,
} from '../domain/types/dashboardViewModels';

const DASHBOARD_REFRESH_INTERVAL_MS = 30_000;

export function useDashboardData() {
  const { currentSysUser } = useAuth();
  const canReadWorkerMetrics = currentSysUser?.canReadWorkerMetrics === true;
  const systemTimeZoneQuery = useSystemTimeZone();
  const systemTimeZone = systemTimeZoneQuery.data;

  const [rangeMode, setRangeMode] = useState<DashboardRangeMode>('7d');
  const [rangeFrom, setRangeFrom] = useState<string>('');
  const [rangeTo, setRangeTo] = useState<string>('');
  const [isPageVisible, setIsPageVisible] = useState(
    () => document.visibilityState === 'visible',
  );

  // Page Visibility distingue la pestaña activa sin detenerse al inspeccionar DevTools.
  useEffect(() => {
    const updateVisibility = () => {
      setIsPageVisible(document.visibilityState === 'visible');
    };

    document.addEventListener('visibilitychange', updateVisibility);

    return () => {
      document.removeEventListener('visibilitychange', updateVisibility);
    };
  }, []);

  // Inicializar fechas después de conocer la zona horaria real del sistema
  useEffect(() => {
    if (systemTimeZone?.localNow && !rangeFrom) {
      const today = systemTimeZone.localNow.slice(0, 10);
      setRangeFrom(today);
      setRangeTo(today);
    }
  }, [systemTimeZone?.localNow, rangeFrom]);

  const defaultLocalDate = systemTimeZone?.localNow.slice(0, 10) ?? '';
  const effectiveRangeFrom = rangeFrom || defaultLocalDate;
  const effectiveRangeTo = rangeTo || defaultLocalDate;

  const rangeQuery = useMemo(() => {
    if (!systemTimeZone) return '';
    return buildDashboardRangeQuery(
      rangeMode,
      effectiveRangeFrom,
      effectiveRangeTo,
      systemTimeZone.ianaId,
    );
  }, [rangeMode, effectiveRangeFrom, effectiveRangeTo, systemTimeZone]);

  // 1. Query del Tablero Ejecutivo (Workbench)
  const workbenchQuery = useQuery({
    queryKey: DOMAIN_QUERIES.dashboard.keys.workbench(
      rangeMode,
      effectiveRangeFrom,
      effectiveRangeTo,
      systemTimeZone?.ianaId,
    ),
    queryFn: ({ signal }) => fetchWorkbenchDashboard(rangeQuery, signal),
    enabled: Boolean(systemTimeZone && rangeQuery && isPageVisible),
    staleTime: DASHBOARD_REFRESH_INTERVAL_MS,
    gcTime: DOMAIN_QUERIES.dashboard.workbench.gcTime,
    refetchInterval: isPageVisible ? DASHBOARD_REFRESH_INTERVAL_MS : false,
    refetchIntervalInBackground: false,
    refetchOnMount: true,
    refetchOnWindowFocus: false,
    refetchOnReconnect: isPageVisible,
    placeholderData: keepPreviousData,
  });

  // 2. Métricas del Worker: misma política de foco que el resto del tablero.
  const workerQuery = useQuery({
    queryKey: DOMAIN_QUERIES.dashboard.keys.workerMetrics(currentSysUser?.id, canReadWorkerMetrics),
    queryFn: ({ signal }) => fetchWorkerQueueMetrics(signal),
    enabled: isPageVisible && canReadWorkerMetrics,
    staleTime: DASHBOARD_REFRESH_INTERVAL_MS,
    gcTime: DOMAIN_QUERIES.dashboard.workerMetrics.gcTime,
    refetchInterval: isPageVisible && canReadWorkerMetrics ? DASHBOARD_REFRESH_INTERVAL_MS : false,
    refetchIntervalInBackground: false,
    refetchOnMount: true,
    refetchOnWindowFocus: false,
    refetchOnReconnect: isPageVisible && canReadWorkerMetrics,
    placeholderData: keepPreviousData,
  });

  const [isManualRefreshing, setIsManualRefreshing] = useState(false);

  // El refresh manual siempre actúa sobre el rango de esta pestaña.
  const executeServerFetch = useCallback(async () => {
    await Promise.all([
      workbenchQuery.refetch(),
      ...(canReadWorkerMetrics ? [workerQuery.refetch()] : []),
    ]);
  }, [workbenchQuery, workerQuery, canReadWorkerMetrics]);

  const refresh = useCallback(async () => {
    setIsManualRefreshing(true);
    try {
      await executeServerFetch();
    } finally {
      setIsManualRefreshing(false);
    }
  }, [executeServerFetch]);

  // La caché o una respuesta tardía de la sesión anterior no concede acceso.
  const workerMetrics = canReadWorkerMetrics ? workerQuery.data ?? null : null;

  // Transformaciones de ViewModel
  const alerts = useMemo<AttentionAlert[]>(() => {
    if (!workbenchQuery.data) return [];
    return mapToAttentionAlerts(workbenchQuery.data, workerMetrics);
  }, [workbenchQuery.data, workerMetrics]);

  const kpis: DashboardExecutiveKpis | null = useMemo(() => {
    if (!workbenchQuery.data) return null;
    return mapToExecutiveKpis(workbenchQuery.data, workerMetrics);
  }, [workbenchQuery.data, workerMetrics]);

  const { governance, operations, taskProgress } = useMemo<{
    governance: DashboardGovernanceData | null;
    operations: DashboardOperationsData | null;
    taskProgress: DashboardTaskProgressData | null;
  }>(() => {
    if (!workbenchQuery.data) {
      return { governance: null, operations: null, taskProgress: null };
    }
    return mapToDashboardData(workbenchQuery.data, workerMetrics);
  }, [workbenchQuery.data, workerMetrics]);

  // Comunicación de frescura de datos (basada en generación del servidor, no heartbeat)
  const lastUpdatedUtc = workbenchQuery.data?.generatedAtUtc;
  const isStale = useMemo(() => {
    if (!lastUpdatedUtc) return false;
    const diffMs = Date.now() - new Date(lastUpdatedUtc).getTime();
    return diffMs > 5 * 60_000;
  }, [lastUpdatedUtc]);

  const isLoading = workbenchQuery.isLoading || isManualRefreshing;
  const isRefreshing =
    isManualRefreshing ||
    (workbenchQuery.isFetching && !workbenchQuery.isLoading) ||
    (canReadWorkerMetrics && workerQuery.isFetching && !workerQuery.isLoading);
  const workbenchError = workbenchQuery.error instanceof Error ? workbenchQuery.error.message : null;
  const workerError = canReadWorkerMetrics && workerQuery.error instanceof Error ? workerQuery.error.message : null;
  const workerDataOutdated = Boolean(canReadWorkerMetrics && workerMetrics && workerQuery.error);

  const dataUpdatedAt = workbenchQuery.data?.generatedAtUtc
    ? new Date(workbenchQuery.data.generatedAtUtc).getTime()
    : (workbenchQuery.dataUpdatedAt || null);

  return {
    alerts,
    kpis,
    governance,
    operations,
    taskProgress,
    isLoading,
    isRefreshing,
    isManualRefreshing,
    workbenchError,
    workerError,
    workerDataOutdated,
    lastUpdatedUtc,
    dataUpdatedAt,
    isStale,
    rangeMode,
    setRangeMode,
    rangeFrom,
    setRangeFrom,
    rangeTo,
    setRangeTo,
    refresh,
    workbenchQuery,
    workerQuery,
  };
}
