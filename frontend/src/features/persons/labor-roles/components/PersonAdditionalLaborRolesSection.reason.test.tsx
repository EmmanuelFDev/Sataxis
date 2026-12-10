// @vitest-environment jsdom
import { useState } from 'react';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import * as organization from '@/features/persons/api/personOrganizationRepository';
import { EMPTY_PERSON_FORM } from '@/features/persons/form/domain/personFormMappers';
import { PersonAdditionalLaborRolesSection } from './PersonAdditionalLaborRolesSection';

vi.mock('@/services/displayTimeZone', () => ({ useDisplayTimeZone: () => 'America/Argentina/Buenos_Aires' }));
vi.mock('@/features/auth/AuthContext', () => ({
  useAuth: () => ({ currentSysUser: null }),
  useGrantedResourcePermissions: () => ['Person.Read', 'Person.RemoveAdditionalLaborRole'],
  useResourcePermission: (permission: string) => ['Person.Read', 'Person.RemoveAdditionalLaborRole'].includes(permission),
}));
afterEach(() => { cleanup(); vi.restoreAllMocks(); });

function Example() {
  const [draft, setDraft] = useState(EMPTY_PERSON_FORM);
  return <><PersonAdditionalLaborRolesSection personId="11111111-1111-4111-8111-111111111111"
    formData={draft} setFormData={setDraft} /><SataxisDialogHost /></>;
}

it('quitar un Rol persistido pide una sola confirmación con Motivo antes del DELETE', async () => {
  vi.spyOn(organization, 'getPersonLaborRoles').mockResolvedValue([{
    id: '22222222-2222-4222-8222-222222222222', laborRoleId: '33333333-3333-4333-8333-333333333333',
    laborRoleName: 'Rol QA', laborRoleCode: 'QA', isDirect: true, normalizedStatus: 'Current',
    statusLabel: 'Activo', governedOperations: [],
  }]);
  const request = vi.spyOn(api, 'raw').mockResolvedValue({
    actionPolicies: ['AddAdditionalLaborRole', 'RemoveAdditionalLaborRole'].map(operationType => ({
      entityType: 'Person', operationType, mode: 'Governed', requiredApprovalCount: 0,
      operationReasonMode: 'Optional', operationReasonRequiredByApproval: false,
    })),
  });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<MemoryRouter><QueryClientProvider client={client}><Example /></QueryClientProvider></MemoryRouter>);
  await screen.findByText('Rol QA');
  const actions = screen.getByRole('button', { name: 'Acciones de contexto' });
  fireEvent.pointerDown(actions, { button: 0, ctrlKey: false });
  expect(screen.queryByRole('menuitem', { name: 'Ver Rol laboral' })).toBeNull();
  fireEvent.click(await screen.findByRole('menuitem', { name: 'Remover' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Quitar Rol Laboral' });
  expect(screen.getAllByRole('dialog')).toHaveLength(1);
  expect(request.mock.calls.filter(([, options]) => options?.method === 'DELETE')).toHaveLength(0);
  fireEvent.change(within(confirmation).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Retirar asignación de prueba' } });
  fireEvent.click(within(confirmation).getByRole('button', { name: 'Quitar' }));
  await waitFor(() => expect(request).toHaveBeenCalledWith(
    '/api/personadditionallaborroleassignments/22222222-2222-4222-8222-222222222222',
    { method: 'DELETE', body: JSON.stringify({ operationReason: 'Retirar asignación de prueba' }) },
  ));
  expect(screen.queryByRole('dialog')).toBeNull();
  expect(request.mock.calls.filter(([, options]) => options?.method === 'DELETE')).toHaveLength(1);
  client.clear();
});
