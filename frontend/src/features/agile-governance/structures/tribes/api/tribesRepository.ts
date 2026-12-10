import type { PagedResult } from '@/services/api';
import type { PatchRequest } from '@/shared/api/partialUpdate';
import type { EntityId } from '@/shared/entityId';
import type { SaveAgileStructureDto } from '../../shared/api/agileStructure.contracts';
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
import type { AgileStructureDetailDto, AgileStructureSummaryDto } from '../../shared/api/agileStructure.contracts';
import type { TribeDetail, TribeSummary } from '../domain/tribe.types';

const RESOURCE_PATH = '/api/agile/tribes';

function mapTribeSummary(dto: AgileStructureSummaryDto): TribeSummary {
  return mapAgileStructureSummaryBase(dto);
}

function mapTribeDetail(dto: AgileStructureDetailDto): TribeDetail {
  assertAgileStructureContract(dto.ownerPersonId !== null, 'La respuesta de Tribe no contiene responsable.');
  return {
    ...mapAgileStructureDetailBase(dto),
    description: dto.description,
    ownerPersonId: dto.ownerPersonId,
    ownerPersonDisplayName: dto.ownerPersonDisplayName,
    sponsorOrganizationUnitId: dto.sponsorOrganizationUnitId,
    sponsorOrganizationUnitName: dto.sponsorOrganizationUnitName,
    businessProcessIds: dto.businessProcessIds,
    validFrom: dto.validFrom,
    validTo: dto.validTo,
  };
}

export async function listTribes(request: AgileStructureListRequest, signal?: AbortSignal): Promise<PagedResult<TribeSummary>> {
  const page = await listAgileStructureDtos(RESOURCE_PATH, request, signal);
  return { ...page, items: page.items.map(mapTribeSummary) };
}

export async function getTribe(id: EntityId, signal?: AbortSignal): Promise<TribeDetail> {
  return mapTribeDetail(await getAgileStructureDto(RESOURCE_PATH, id, signal));
}

export function loadTribeRecords(
  ids: readonly string[],
): Promise<readonly TribeSummary[]> {
  return Promise.all(ids.map(item => getTribe(item)));
}

export async function createTribe(payload: SaveAgileStructureDto): Promise<TribeDetail> {
  return mapTribeDetail(await createAgileStructureDto(RESOURCE_PATH, payload));
}

export async function updateTribe<TChanges extends object>(
  original: TribeDetail,
  request: PatchRequest<TChanges>,
): Promise<TribeDetail> {
  return mapTribeDetail(await updateAgileStructureDto(RESOURCE_PATH, original.id, request));
}

export function deleteTribe(id: EntityId, reason: string) {
  return deleteAgileStructureDto(RESOURCE_PATH, id, reason);
}
