// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import type { EntityId } from '@/shared/entityId';
import { CertificationHierarchyRepository } from '../api/certificationHierarchyRepository';
import { useCertificationHierarchyEngine } from './useCertificationHierarchyEngine';
import type { CertificationHierarchyRemoteNode, HierarchyStatistics } from '../domain/certificationHierarchy.types';

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it('en modo remoto conserva el error y permite reintentar sin inventar un árbol local vacío', async () => {
  const runId = '00000000-0000-0000-0000-000000000094' as EntityId;
  const source = new CertificationHierarchyRepository();
  const fetch = vi.spyOn(source, 'fetchNodePage').mockRejectedValueOnce(new Error('Jerarquía temporalmente indisponible'))
    .mockResolvedValue({ runId, parentKey: '', page: 1, pageSize: 50, totalCount: 0, parentFound: true, items: [] });
  const { result } = renderHook(() => useCertificationHierarchyEngine({ runId, dataSource: source, allowLocalFallback: false }));
  await waitFor(() => expect(result.current.isRootLoading).toBe(false));
  expect(result.current.rootError).toBe('Jerarquía temporalmente indisponible');
  expect(result.current.isFallbackActive).toBe(false);
  expect(result.current.isRemoteAvailable).toBe(false);
  expect(result.current.getPagination('')).toBeUndefined();
  await act(async () => { await result.current.retry(''); });
  expect(result.current.rootError).toBeNull();
  expect(result.current.isRemoteAvailable).toBe(true);
  expect(result.current.isFallbackActive).toBe(false);
  expect(result.current.getPagination('')?.totalCount).toBe(0);
  expect(fetch).toHaveBeenCalledTimes(2);
});

it('envía la Aplicación ancestro al cargar una rama profunda y conserva las páginas remotas', async () => {
  const runId = '00000000-0000-0000-0000-000000000097' as EntityId;
  const statistics: HierarchyStatistics = { people: 1,ok: 1,deviation: 0,coverageIncomplete: 0,
    noApplicableAccess: 0,okPercentage: 100,deviationPercentage: 0,coverageIncompletePercentage: 0,
    noApplicableAccessPercentage: 0,accesses: 1,evaluatedAccesses: 1,compliantAccesses: 1,findings: 0,notEvaluableAccesses: 0 };
  const node = (key: string,type: CertificationHierarchyRemoteNode['type']): CertificationHierarchyRemoteNode => ({
    key,type,code: key,name: key,isAdditionalLaborRoleGroup: false,statistics,hasChildren: true,
  });
  const source = new CertificationHierarchyRepository();
  const fetch = vi.spyOn(source,'fetchNodePage').mockImplementation(async (_run,parentKey,_page,pageSize) => ({
    runId,parentKey,page: 1,pageSize,totalCount: 1,parentFound: true,
    items: parentKey === '' ? [node('platform','TechnicalPlatform')]
      : parentKey === 'platform' ? [node('app','Application')]
        : parentKey === 'app' ? [node('unit','OrganizationUnit')] : [node('position','Position')],
  }));
  const { result } = renderHook(() => useCertificationHierarchyEngine({ runId,dataSource: source,allowLocalFallback: false }));
  await waitFor(() => expect(result.current.getNode('platform')).toBeDefined());
  await act(async () => { await result.current.expand('platform'); });
  await waitFor(() => expect(result.current.getNode('app')).toBeDefined());
  await act(async () => { await result.current.expand('app'); });
  await waitFor(() => expect(result.current.getNode('unit')).toBeDefined());
  await act(async () => { await result.current.expand('unit'); });
  await waitFor(() => expect(result.current.getNode('position')).toBeDefined());
  expect(fetch).toHaveBeenCalledWith(runId,'unit',1,50,expect.any(AbortSignal),'app');
  expect(result.current.getNode('position')?.parentKey).toBe('unit');
  expect(result.current.getPagination('unit')?.totalCount).toBe(1);
});
