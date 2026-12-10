import type { PagedResult } from '@/services/api';
import type { PatchRequest } from '@/shared/api/partialUpdate';
import type { EntityId } from '@/shared/entityId';
import type { SaveAgileStructureDto, AgileStructureDetailDto, AgileStructureSummaryDto } from '../../shared/api/agileStructure.contracts';
import {
  createAgileStructureDto,
  deleteAgileStructureDto,
  getAgileStructureDto,
  listAgileStructureDtos,
  updateAgileStructureDto,
  type AgileStructureListRequest,
} from '../../shared/api/agileStructureApi';
import {
  assertAgileStructureContract,
  mapAgileStructureDetailBase,
  mapAgileStructureSummaryBase,
} from '../../shared/api/agileStructureMapperSupport';
import type { GuildDetail, GuildSummary } from '../domain/guild.types';

const RESOURCE_PATH = '/api/agile/guilds';

function mapGuildSummary(dto: AgileStructureSummaryDto): GuildSummary {
  return mapAgileStructureSummaryBase(dto);
}

function mapGuildDetail(dto: AgileStructureDetailDto): GuildDetail {
  assertAgileStructureContract(dto.ownerPersonId !== null, 'La respuesta de Guild no contiene responsable.');
  return {
    ...mapAgileStructureDetailBase(dto),
    description: dto.description,
    ownerPersonId: dto.ownerPersonId,
    ownerPersonDisplayName: dto.ownerPersonDisplayName,
  };
}

export async function listGuilds(request: AgileStructureListRequest, signal?: AbortSignal): Promise<PagedResult<GuildSummary>> {
  const page = await listAgileStructureDtos(RESOURCE_PATH, request, signal);
  return { ...page, items: page.items.map(mapGuildSummary) };
}

export async function getGuild(id: EntityId, signal?: AbortSignal): Promise<GuildDetail> {
  return mapGuildDetail(await getAgileStructureDto(RESOURCE_PATH, id, signal));
}

export function loadGuildRecords(
  ids: readonly string[],
): Promise<readonly GuildSummary[]> {
  return Promise.all(ids.map(item => getGuild(item)));
}

export async function createGuild(payload: SaveAgileStructureDto): Promise<GuildDetail> {
  return mapGuildDetail(await createAgileStructureDto(RESOURCE_PATH, payload));
}

export async function updateGuild<TChanges extends object>(
  original: GuildDetail,
  request: PatchRequest<TChanges>,
): Promise<GuildDetail> {
  return mapGuildDetail(await updateAgileStructureDto(RESOURCE_PATH, original.id, request));
}

export function deleteGuild(id: EntityId, reason: string) {
  return deleteAgileStructureDto(RESOURCE_PATH, id, reason);
}
