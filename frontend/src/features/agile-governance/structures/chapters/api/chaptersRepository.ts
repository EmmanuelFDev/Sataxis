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
import type { ChapterDetail, ChapterSummary } from '../domain/chapter.types';

const RESOURCE_PATH = '/api/agile/chapters';

function mapChapterSummary(dto: AgileStructureSummaryDto): ChapterSummary {
  return mapAgileStructureSummaryBase(dto);
}

function mapChapterDetail(dto: AgileStructureDetailDto): ChapterDetail {
  assertAgileStructureContract(dto.ownerPersonId !== null, 'La respuesta de Chapter no contiene responsable.');
  return {
    ...mapAgileStructureDetailBase(dto),
    description: dto.description,
    ownerPersonId: dto.ownerPersonId,
    ownerPersonDisplayName: dto.ownerPersonDisplayName,
  };
}

export async function listChapters(request: AgileStructureListRequest, signal?: AbortSignal): Promise<PagedResult<ChapterSummary>> {
  const page = await listAgileStructureDtos(RESOURCE_PATH, request, signal);
  return { ...page, items: page.items.map(mapChapterSummary) };
}

export async function getChapter(id: EntityId, signal?: AbortSignal): Promise<ChapterDetail> {
  return mapChapterDetail(await getAgileStructureDto(RESOURCE_PATH, id, signal));
}

export function loadChapterRecords(
  ids: readonly string[],
): Promise<readonly ChapterSummary[]> {
  return Promise.all(ids.map(item => getChapter(item)));
}

export async function createChapter(payload: SaveAgileStructureDto): Promise<ChapterDetail> {
  return mapChapterDetail(await createAgileStructureDto(RESOURCE_PATH, payload));
}

export async function updateChapter<TChanges extends object>(
  original: ChapterDetail,
  request: PatchRequest<TChanges>,
): Promise<ChapterDetail> {
  return mapChapterDetail(await updateAgileStructureDto(RESOURCE_PATH, original.id, request));
}

export function deleteChapter(id: EntityId, reason: string) {
  return deleteAgileStructureDto(RESOURCE_PATH, id, reason);
}
