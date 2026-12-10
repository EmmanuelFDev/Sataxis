import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { updateBusinessProcess, updateBusinessProcessStatus } from './businessProcessesRepository';
import type { BusinessProcessItem } from '../types/businessProcess.types';

afterEach(() => vi.restoreAllMocks());
const original: BusinessProcessItem = { id: '11111111-1111-4111-8111-111111111111', rowVersion: 'version',
  companyId: null, code: 'PROCESO', name: 'Proceso', description: 'Original', status: 'Active' };

it('envía sólo la descripción cambiada y el Motivo, sin cambiar la empresa', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue(original);
  await updateBusinessProcess(original, { ...original, description: 'Nueva', operationReason: 'Pedido del área' });
  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({ rowVersion: 'version',
    changes: { description: 'Nueva' }, operationReason: 'Pedido del área' });
});

it('transporta el Motivo al cambiar el estado', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue(original);
  await updateBusinessProcessStatus(original, 'Inactive', 'Ya no se utiliza');
  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({ rowVersion: 'version',
    changes: { status: 'Inactive' }, operationReason: 'Ya no se utiliza' });
});
