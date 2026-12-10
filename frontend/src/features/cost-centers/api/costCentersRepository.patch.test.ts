import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { updateCostCenter } from './costCentersRepository';
import type { CostCenter } from '../domain/costCenterTypes';

afterEach(() => vi.restoreAllMocks());

const firstId = '11111111-1111-4111-8111-111111111111';
const secondId = '22222222-2222-4222-8222-222222222222';
const costCenterId = '33333333-3333-4333-8333-333333333333';
const person = (id: string) => ({ id, employeeNumber: id, firstName: 'Persona', lastName: id,
  fullName: `Persona ${id}`, email: '', employmentStatus: 'Active' });
const original: CostCenter = { id: costCenterId, code: 'CC', name: 'Centro', companyId: null,
  status: 'Active', isDeleted: false, deletionPending: false, deletionTaskId: null, rowVersion: 'version',
  persons: [person(secondId), person(firstId)] };

it('no solicita reemplazar Identidades cuando sólo cambia su orden', async () => {
  const raw = vi.spyOn(api, 'raw');
  const saved = await updateCostCenter(costCenterId, original, { code: 'CC', name: 'Centro',
    companyId: null, status: 'Active', personIds: [firstId, secondId] });
  expect(saved).toBe(original);
  expect(raw).not.toHaveBeenCalled();
});

it('al cambiar el nombre conserva la selección de Identidades sin reenviarla', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({ ...original, name: 'Centro nuevo',
    createdAt: '', createdBy: null, updatedAt: null, updatedBy: null, deletedAt: null, deletedBy: null });
  await updateCostCenter(costCenterId, original, { code: 'CC', name: 'Centro nuevo',
    companyId: null, status: 'Active', personIds: [firstId, secondId] });
  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({ rowVersion: 'version', changes: { name: 'Centro nuevo' } });
});
