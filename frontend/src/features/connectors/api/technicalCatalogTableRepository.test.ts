import { beforeEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { listTechnicalCatalogTable, toConnectorCatalogItem } from './technicalCatalogTableRepository';

vi.mock('@/services/api', () => ({ api: { raw: vi.fn() } }));

const id = '10000000-0000-4000-8000-000000000001';
const platformId = '10000000-0000-4000-8000-000000000002';
const connectionId = '10000000-0000-4000-8000-000000000003';
const query = { page: 2, pageSize: 100, search: '', status: 'All', sortBy: 'name', sortDir: 'asc' } as const;
const connection = {
  id, rowVersion: 'AQ==', code: 'CONN', name: 'Conexión de prueba', type: 'SqlServer',
  description: '', status: 'Active', technicalPlatformId: platformId,
  technicalPlatformCode: 'SQL', technicalPlatformName: 'SQL Server',
  technicalConnectionCode: '', technicalConnectionName: '', connectorCount: 6,
  environment: 'QA', creationPending: false, createdAt: '2026-11-01T12:00:00Z', updatedAt: null,
  usedForAuthentication: false, authenticationEnabled: false, deletionPending: false,
  governedOperations: [], pendingOperations: [],
};

function page(item: object) {
  return { items: [item], page: 2, pageSize: 100, total: 101, totalCount: 101 };
}

beforeEach(() => vi.resetAllMocks());

it('acepta los IDs nulos omitidos por la proyección pública de una Conexión', async () => {
  vi.mocked(api.raw).mockResolvedValueOnce(page(connection));
  const result = await listTechnicalCatalogTable('technicalconnections', query);
  expect(result).toMatchObject({ page: 2, pageSize: 100, total: 101 });
  expect(result.items[0]).toMatchObject({ technicalPlatformId: platformId,
    technicalConnectionId: null, deletionTaskId: null, connectorCount: 6, updatedAt: null });
  expect(toConnectorCatalogItem(result.items[0]).technicalConnectionId).toBeUndefined();
  expect(api.raw).toHaveBeenCalledExactlyOnceWith(
    '/api/technicalconnections/table?page=2&pageSize=100&search=&status=all&sortBy=name&sortDir=asc',
    { signal: undefined },
  );
});

it('conserva el padre del Conector y acepta la ausencia de tarea de baja', async () => {
  vi.mocked(api.raw).mockResolvedValueOnce(page({ ...connection,
    technicalConnectionId: connectionId, technicalConnectionCode: 'CONN',
    technicalConnectionName: 'Conexión de prueba', connectorCount: null }));
  const result = await listTechnicalCatalogTable('connectors', query);
  expect(result.items[0]).toMatchObject({ technicalConnectionId: connectionId,
    deletionTaskId: null, connectorCount: null });
  expect(toConnectorCatalogItem(result.items[0]).technicalConnectionId).toBe(connectionId);
});

it('normaliza sólo los IDs opcionales y conserva los null explícitos', async () => {
  vi.mocked(api.raw).mockResolvedValueOnce(page({ ...connection,
    technicalPlatformId: undefined, technicalConnectionId: null, deletionTaskId: null }));
  const result = await listTechnicalCatalogTable('technicalconnections', query);
  expect(result.items[0]).toMatchObject({ technicalPlatformId: null,
    technicalConnectionId: null, deletionTaskId: null });
});

it.each(['id', 'code', 'connectorCount', 'updatedAt'] as const)(
  'rechaza una respuesta sin el campo obligatorio %s', async field => {
    vi.mocked(api.raw).mockResolvedValueOnce(page({ ...connection, [field]: undefined }));
    await expect(listTechnicalCatalogTable('technicalconnections', query)).rejects.toThrow();
  },
);

it.each(['technicalPlatformId', 'technicalConnectionId', 'deletionTaskId'] as const)(
  'rechaza un ID presente inválido en %s', async field => {
    vi.mocked(api.raw).mockResolvedValueOnce(page({ ...connection, [field]: '42' }));
    await expect(listTechnicalCatalogTable('technicalconnections', query)).rejects.toThrow();
  },
);
