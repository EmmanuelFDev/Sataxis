import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { activateGovernedPersonAccount, updateGovernedPersonAccount } from './identityGovernanceRepository';

afterEach(() => vi.restoreAllMocks());

it('envía sólo el atributo cambiado y mantiene Motivo fuera de changes', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({ accountId: 'cuenta', changed: true, task: null });
  const original = { username: 'jgarcia', domain: 'CORP', isPrivileged: false,
    notes: 'Anterior', status: 'Active', rowVersion: 'version' };
  await updateGovernedPersonAccount('persona', 'cuenta', original, {
    username: 'jgarcia', domain: 'CORP', isPrivileged: false,
    notes: 'Revisada', reason: 'Revisión de titularidad',
  });
  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({
    rowVersion: 'version', operationReason: 'Revisión de titularidad', changes: { notes: 'Revisada' },
  });
});

it('envía el cambio de estado con Motivo opcional vacío', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({ accountId: 'cuenta', changed: true, task: null });
  await activateGovernedPersonAccount('persona', 'cuenta', 'version', '');
  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({
    rowVersion: 'version', operationReason: '', changes: { status: 'Active' },
  });
});
