import { api, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { Connector } from '../connectorTypes';

// Contrato de ConnectorDynamicQueryDto con TechnicalConnection expandida.
interface ConnectorSelectorRecord {
  id: EntityId;
  rowVersion?: string;
  code: string;
  name: string;
  description: string;
  status: string;
  technicalConnectionId: EntityId;
  technicalConnection: {
    id: EntityId;
    code: string;
    name: string;
    type: string;
    technicalPlatformId: EntityId;
  } | null;
}

interface ConnectorSelectorSearchResult {
  records: ConnectorSelectorRecord[];
  paginationInfo: { recordCount: number; page: number; size: number };
}

export async function searchConnectorSelectorOptions(
  page: number,
  pageSize: number,
  search: string,
  platformId?: string | null, signal?: AbortSignal
): Promise<PagedResult<Connector>> {
  const term = search.trim();
  const result = await api.post<ConnectorSelectorSearchResult>('/api/connectors/search', {
    // El contrato acepta omitir el filtro, pero rechaza un grupo vacío.
    ...(platformId || term ? { filter: {
      operator: 'AND',
      filters: platformId ? [{ field: 'TechnicalConnection.TechnicalPlatformId', operator: 'EQUAL', value: platformId }] : [],
      groups: term ? [{
        operator: 'OR',
        filters: [
          { field: 'Name', operator: 'CONTAINS', value: term },
          { field: 'Code', operator: 'CONTAINS', value: term },
        ],
        groups: [],
      }] : [],
    } } : {}),
    pagination: { page, size: pageSize },
    order: [{ field: 'Name', direction: 'ASC' }],
    fields: ['*'],
    expand: ['TechnicalConnection'],
    getPaginationInfo: true,
  }, { signal: signal, query: true });
  return {
    items: result.records.map(item => ({
      ...item,
      type: item.technicalConnection?.type,
      technicalPlatformId: item.technicalConnection?.technicalPlatformId,
      technicalConnectionCode: item.technicalConnection?.code,
      technicalConnectionName: item.technicalConnection?.name,
    })),
    total: result.paginationInfo.recordCount,
    page: result.paginationInfo.page,
    pageSize: result.paginationInfo.size,
  };
}
