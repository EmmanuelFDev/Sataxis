import { useReportAccess } from './useReportAccess';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationArrayQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { getReportDefinitions } from '../api/reportsCatalogRepository';
import { hiddenReportTemplateCodes, reportTemplates } from '../reportCatalogDefinitions';
import type { ReportDefinition, ReportTemplate } from '../reportsCatalogTypes';

const unavailableReportCodes = new Set(['SOD_CONFLICTS', 'LOAD_EVENTS']);
const definitionCodes = reportTemplates.map(template => template.code).filter(code => !unavailableReportCodes.has(code));

export function useReportDefinitionsQuery() {
  const access = useReportAccess();
  const allowedCodes = useMemo(() => new Set(access.reports.map(item => item.code)), [access.reports]);
  const visibleCodes = useMemo(() => definitionCodes.filter(code => allowedCodes.has(code)), [allowedCodes]);
  const definitionsQuery = useQuery({
    ...DOMAIN_QUERIES.reportDefinitions.table,
    queryKey: DOMAIN_QUERIES.reportDefinitions.keys.metadata(visibleCodes),
    queryFn: ({ signal }) => getReportDefinitions(visibleCodes, signal),
    enabled: visibleCodes.length > 0,
    meta: governedOperationArrayQueryMeta<ReportDefinition>('ReportDefinition'),
    refetchOnMount: currentQuery => governedOperationRefetchOnMount(
      currentQuery.state.data?.flatMap(item => visibleEntityOperations(item)),
    ),
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      currentQuery.state.data?.flatMap(item => visibleEntityOperations(item)),
    ),
    refetchIntervalInBackground: false,
  });

  const definitionsByCode = useMemo(() => new Map(
    (definitionsQuery.data ?? []).map(definition => [definition.code.toUpperCase(), definition]),
  ), [definitionsQuery.data]);

  const accessibleTemplates: ReportTemplate[] = useMemo(() => reportTemplates.flatMap(template => {
    const code = template.code.toUpperCase();
    if (!allowedCodes.has(code) || unavailableReportCodes.has(code)) return [];
    const definition = definitionsByCode.get(code);
    if (definition && (definition.isDeleted || !definition.isActive)) return [];
    return [{ ...template, governedOperation: definition?.governedOperations?.[0], pendingOperations: visibleEntityOperations(definition) }];
  }), [allowedCodes, definitionsByCode]);
  const availableTemplates = useMemo(() => accessibleTemplates.filter(template =>
    !hiddenReportTemplateCodes.has(template.code.toUpperCase())), [accessibleTemplates]);

  return {
    definitionsQuery,
    definitionsByCode,
    availableTemplates,
    accessibleTemplates,
    exportableCodes: access.reports.filter(item => item.canExport).map(item => item.code),
    refresh: async () => { await access.query.refetch(); if (visibleCodes.length) await definitionsQuery.refetch(); },
    isLoading: access.query.isLoading || definitionsQuery.isLoading,
    error: access.query.error?.message ?? definitionsQuery.error?.message ?? '',
  };
}
