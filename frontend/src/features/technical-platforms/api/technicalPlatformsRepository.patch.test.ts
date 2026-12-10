import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { updateTechnicalPlatform } from './technicalPlatformsRepository';
import type { TechnicalPlatform } from './technicalPlatformContracts';

vi.mock('@/shared/hooks/usePersonFunctionPolicy', () => ({ validatePersonFunctionDraft: vi.fn().mockResolvedValue(undefined) }));
afterEach(() => vi.restoreAllMocks());

const original: TechnicalPlatform = {
  id: '11111111-1111-4111-8111-111111111111', code: 'PLAT', name: 'Plataforma', type: 'Application',
  description: '', criticality: 'Medium', technicalOwnerPersonId: null, functionalOwnerPersonId: null,
  securityOwnerPersonId: null, environment: 'Development', status: 'Active', rowVersion: 'version',
  createdAt: '', createdBy: null, updatedAt: null, updatedBy: null, deletedAt: null, deletedBy: null,
  isDeleted: false, deletionPending: false, deletionTaskId: null, governedOperations: [],
};

it('envía el Motivo como metadato y omite todos los atributos no modificados', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({ ...original, name: 'Nombre nuevo' });
  await updateTechnicalPlatform(original, { name: 'Nombre nuevo', operationReason: 'Cambio solicitado' });
  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({ rowVersion: 'version',
    operationReason: 'Cambio solicitado', changes: { name: 'Nombre nuevo' } });
});

it('conserva la baja explícita del responsable y el Motivo fuera de changes', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue(original);
  await updateTechnicalPlatform({ ...original, technicalOwnerPersonId: '22222222-2222-4222-8222-222222222222' },
    { technicalOwnerPersonId: null, operationReason: 'Retirar la responsabilidad' });
  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({ rowVersion: 'version',
    operationReason: 'Retirar la responsabilidad', changes: { technicalOwnerPersonId: null } });
});
