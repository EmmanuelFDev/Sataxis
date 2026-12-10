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
import type { SquadDetail, SquadSummary } from '../domain/squad.types';

const RESOURCE_PATH = '/api/agile/squads';

function mapSquadSummary(dto: AgileStructureSummaryDto): SquadSummary {
  return {
    ...mapAgileStructureSummaryBase(dto),
    productOwnerName: dto.productOwnerName ?? null,
    technicalLeadName: dto.technicalLeadName ?? null,
    functionalOwnerName: dto.functionalOwnerName ?? null,
  };
}

function mapSquadDetail(dto: AgileStructureDetailDto): SquadDetail {
  assertAgileStructureContract(dto.tribeId !== null, 'La respuesta de Squad no contiene Tribe.');
  assertAgileStructureContract(dto.productOwnerPersonId !== null, 'La respuesta de Squad no contiene Product Owner.');
  assertAgileStructureContract(dto.technicalLeadPersonId !== null, 'La respuesta de Squad no contiene líder técnico.');
  return {
    ...mapAgileStructureDetailBase(dto),
    objective: dto.objective,
    tribeId: dto.tribeId,
    tribeName: dto.tribeName,
    productOwnerPersonId: dto.productOwnerPersonId,
    productOwnerDisplayName: dto.productOwnerDisplayName,
    technicalLeadPersonId: dto.technicalLeadPersonId,
    technicalLeadDisplayName: dto.technicalLeadDisplayName,
    functionalOwnerPersonId: dto.functionalOwnerPersonId,
    functionalOwnerDisplayName: dto.functionalOwnerDisplayName,
    validFrom: dto.validFrom,
    validTo: dto.validTo,
  };
}

export async function listSquads(request: AgileStructureListRequest, signal?: AbortSignal): Promise<PagedResult<SquadSummary>> {
  const page = await listAgileStructureDtos(RESOURCE_PATH, request, signal);
  return { ...page, items: page.items.map(mapSquadSummary) };
}

export async function getSquad(id: EntityId, signal?: AbortSignal): Promise<SquadDetail> {
  return mapSquadDetail(await getAgileStructureDto(RESOURCE_PATH, id, signal));
}

export function loadSquadRecords(
  ids: readonly string[],
): Promise<readonly SquadSummary[]> {
  return Promise.all(ids.map(item => getSquad(item)));
}

export async function createSquad(payload: SaveAgileStructureDto): Promise<SquadDetail> {
  return mapSquadDetail(await createAgileStructureDto(RESOURCE_PATH, payload));
}

export async function updateSquad<TChanges extends object>(
  original: SquadDetail,
  request: PatchRequest<TChanges>,
): Promise<SquadDetail> {
  return mapSquadDetail(await updateAgileStructureDto(RESOURCE_PATH, original.id, request));
}

export function deleteSquad(id: EntityId, reason: string) {
  return deleteAgileStructureDto(RESOURCE_PATH, id, reason);
}
