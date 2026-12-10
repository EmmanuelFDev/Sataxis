import type { PagedResult } from '@/services/api';
import type { AgileStructureListRequest } from '../../structures/shared/api/agileStructureApi';
import { listAgileStructureDtos } from '../../structures/shared/api/agileStructureApi';
import { mapAgileStructureSummaryBase } from '../../structures/shared/api/agileStructureMapperSupport';
import type { AgileStructureKind } from '../domain/agileStructureKind';
import type { AgileStatus } from '../domain/agileCommon.types';

export interface AgileStructureOption {
  id: string;
  code: string;
  name: string;
  ownerName: string;
  status: AgileStatus;
}

const optionResourcePath: Record<AgileStructureKind, string> = {
  Tribe: '/api/agile/tribes',
  Squad: '/api/agile/squads',
  Chapter: '/api/agile/chapters',
  Guild: '/api/agile/guilds',
};

export async function listAgileStructureOptions(
  kind: AgileStructureKind,
  request: AgileStructureListRequest, signal?: AbortSignal
): Promise<PagedResult<AgileStructureOption>> {
  const page = await listAgileStructureDtos(optionResourcePath[kind], request, signal);
  return {
    ...page,
    items: page.items.map(item => {
      const summary = mapAgileStructureSummaryBase(item);
      return {
        id: String(summary.id),
        code: summary.code,
        name: summary.name,
        ownerName: summary.ownerName,
        status: summary.status,
      };
    }),
  };
}
