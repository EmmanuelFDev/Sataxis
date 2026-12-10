import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { organizationUnitDtoSchema } from '../api/organizationUnitSchemas';
import { organizationUnitDraftFrom } from '../domain/organizationUnitModel';
import { saveOrganizationUnitUpdate } from './saveOrganizationUnitWithPositions';

const unit = organizationUnitDtoSchema.parse({
  id: '11111111-1111-4111-8111-111111111111', code: 'UNI', name: 'Unidad', description: 'Anterior',
  organizationUnitTypeId: '22222222-2222-4222-8222-222222222222', typeCode: 'TIPO', typeName: 'Tipo',
  companyId: '33333333-3333-4333-8333-333333333333', status: 'Active',
  createdAt: '2026-11-05T12:00:00Z', isDeleted: false, deletionPending: false, rowVersion: 'version',
});
const positionId = '44444444-4444-4444-8444-444444444444';
const relationId = '55555555-5555-4555-8555-555555555555';
const snapshot = {
  selectedPositionIds: [positionId],
  additionalRoleIdsByPositionId: { [positionId]: [] },
  relationsByPositionId: { [positionId]: {
    relationId, rowVersion: 'version-relacion', positionId, laborRoleIds: [], pendingLaborRoleIds: [], deletionPending: false,
  } },
};

afterEach(() => vi.restoreAllMocks());

it('envía sólo la descripción si Empresa y Posiciones no cambiaron', async () => {
  const send = vi.spyOn(api, 'raw').mockResolvedValue({ saved: true, type: 'unit', id: unit.id });
  const initial = organizationUnitDraftFrom(unit);
  await saveOrganizationUnitUpdate({
    currentUnit: unit, initialGeneralValues: initial, form: { ...initial, description: 'Nueva' },
    initialPositionsSnapshot: snapshot, selectedPositionIds: [positionId], additionalRoleIdsByPositionId: { [positionId]: [] },
  });
  const [, request] = send.mock.calls[0];
  const body = JSON.parse((request as { body: string }).body) as { changes: Record<string, unknown> };
  expect(body.changes).toEqual({ description: 'Nueva' });
});

it('envía la composición y sus versiones si se quitaron Posiciones', async () => {
  const send = vi.spyOn(api, 'raw').mockResolvedValue({ saved: true, type: 'unit', id: unit.id });
  const initial = organizationUnitDraftFrom(unit);
  await saveOrganizationUnitUpdate({
    currentUnit: unit, initialGeneralValues: initial, form: initial, initialPositionsSnapshot: snapshot,
    selectedPositionIds: [], additionalRoleIdsByPositionId: {},
  });
  const [, request] = send.mock.calls[0];
  const body = JSON.parse((request as { body: string }).body) as { changes: Record<string, unknown> };
  expect(body.changes).toEqual({ positions: [], positionVersions: [{ id: relationId, rowVersion: 'version-relacion' }] });
});
