import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { deleteLaborRole, updateLaborRoleModel } from './laborRolesRepository';

afterEach(() => vi.restoreAllMocks());
const id = '11111111-1111-4111-8111-111111111111';
const baseline = { code: 'ROL', name: 'Rol', description: '', criticality: 'Medium', status: 'Active',
  technicalRoleIds: [], technicalPermissionIds: [], rowVersion: 'version', reason: null };

it('envía el Motivo de la edición como metadato y conserva los campos omitidos', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({ ...baseline, id, name: 'Rol actualizado', rowVersion: 'nueva' });
  await updateLaborRoleModel(id, { ...baseline, name: 'Rol actualizado', reason: 'Cambio solicitado' }, baseline);
  const body = JSON.parse(String(raw.mock.calls[0][1]?.body));
  expect(body).toEqual({ rowVersion: 'version', changes: { name: 'Rol actualizado' }, operationReason: 'Cambio solicitado' });
});

it('incluye el Motivo en la baja sin inventar otro texto', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({ deleted: true });
  await deleteLaborRole(id, null);
  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({ operationReason: null });
});
