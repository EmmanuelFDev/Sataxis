import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { getTribe } from '../../tribes/api/tribesRepository';
import { getSquad } from '../../squads/api/squadsRepository';
import { getChapter } from '../../chapters/api/chaptersRepository';
import { getGuild } from '../../guilds/api/guildsRepository';
import { tribeFormAdapter } from '../../tribes/domain/tribe.mappers';
import { squadFormAdapter } from '../../squads/domain/squad.mappers';
import { getAgileStructureDto, createAgileStructureDto, listAgileStructureDtos, updateAgileStructureDto } from './agileStructureApi';
import type { AgileStructureDetailResponse, SaveAgileStructureDto } from './agileStructure.contracts';

const id = '11111111-1111-4111-8111-111111111111';
const response: AgileStructureDetailResponse = {
  id, code: 'ESTRUCTURA', name: 'Estructura', parentName: '', ownerName: 'Responsable',
  status: 'Activo', memberCount: 0, structureRoleConfigurationCount: 0, pendingChangeCount: 0,
  description: 'Original', objective: 'Objetivo', businessProcessIds: [], validFrom: null, validTo: null,
  tribeName: '', ownerPersonDisplayName: '', productOwnerDisplayName: '', technicalLeadDisplayName: '',
  functionalOwnerDisplayName: '', sponsorOrganizationUnitName: '', rowVersion: 'original', governedOperations: [],
};
afterEach(() => vi.restoreAllMocks());

it('envía la vigencia y la relación propietaria como filtros del listado', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 });
  await listAgileStructureDtos('/api/agile/squads', {
    page: 1,
    pageSize: 20,
    search: '',
    tribeId: id,
    validityBucket: 'history',
  });
  expect(raw).toHaveBeenCalledWith(
    `/api/agile/squads?page=1&pageSize=20&search=&tribeId=${id}&validityBucket=history`,
    { signal: undefined },
  );
});

it('Tribe no envía una baja de patrocinadora al editar sólo descripción cuando el servidor omite el ID nulo', async () => {
  vi.spyOn(api, 'raw').mockResolvedValue({ ...response, ownerPersonId: id });
  const detail = await getTribe(id);
  const form = tribeFormAdapter.fromDetail(detail);
  expect(tribeFormAdapter.toUpdateRequest(detail, form)).toBeNull();
  expect(tribeFormAdapter.toUpdateRequest(detail, { ...form, description: 'Nueva' })?.changes).toEqual({ description: 'Nueva' });
});

it('Squad conserva el responsable funcional ausente y sólo envía el objetivo modificado', async () => {
  vi.spyOn(api, 'raw').mockResolvedValue({ ...response, tribeId: id, productOwnerPersonId: id, technicalLeadPersonId: id });
  const detail = await getSquad(id);
  const form = squadFormAdapter.fromDetail(detail);
  expect(squadFormAdapter.toUpdateRequest(detail, form)).toBeNull();
  expect(squadFormAdapter.toUpdateRequest(detail, { ...form, objective: 'Nuevo' })?.changes).toEqual({ objective: 'Nuevo' });
});

it.each([['Tribe', getTribe], ['Chapter', getChapter], ['Guild', getGuild]] as const)(
  '%s rechaza la ausencia de su responsable obligatorio', async (_name, get) => {
    vi.spyOn(api, 'raw').mockResolvedValue(response);
    await expect(get(id)).rejects.toThrow('no contiene responsable');
  },
);

it.each(['consultar', 'crear', 'editar'] as const)('%s normaliza los mismos IDs opcionales antes de preparar otra edición', async operation => {
  vi.spyOn(api, 'raw').mockResolvedValue(response);
  const request: SaveAgileStructureDto = { code: 'E', name: 'Estructura', description: '', objective: '',
    status: 'Activo', validFrom: null, validTo: null, tribeId: null, ownerPersonId: null, productOwnerPersonId: null,
    technicalLeadPersonId: null, functionalOwnerPersonId: null, sponsorOrganizationUnitId: null,
    businessProcessIds: [], rowVersion: null, reason: 'Pedido humano' };
  const detail = operation === 'consultar' ? await getAgileStructureDto('/api/agile/tribes', id)
    : operation === 'crear' ? await createAgileStructureDto('/api/agile/tribes', request)
      : await updateAgileStructureDto('/api/agile/tribes', id, { rowVersion: 'original', changes: { description: 'Nueva' } });
  for (const key of ['tribeId', 'ownerPersonId', 'productOwnerPersonId', 'technicalLeadPersonId',
    'functionalOwnerPersonId', 'sponsorOrganizationUnitId'] as const) expect(detail[key]).toBeNull();
});

it('retirar una patrocinadora existente sigue enviando null explícito', async () => {
  vi.spyOn(api, 'raw').mockResolvedValue({ ...response, ownerPersonId: id, sponsorOrganizationUnitId: id });
  const detail = await getTribe(id);
  expect(tribeFormAdapter.toUpdateRequest(detail, { ...tribeFormAdapter.fromDetail(detail), sponsorOrganizationUnit: null })?.changes)
    .toEqual({ sponsorOrganizationUnitId: null });
});
