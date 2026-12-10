// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { EMPTY_PERSON_FORM } from '../../form/domain/personFormMappers';
import type { PersonOrganizationalAssignment } from '../domain/personOrganization.types';
import { PersonOrganizationalAssignmentsSection } from './PersonOrganizationalAssignmentsSection';

const state = vi.hoisted(() => ({
  assignments: [] as PersonOrganizationalAssignment[],
  grants: ['Person.Read', 'Person.AssignOrganizationalPosition', 'Person.CancelOrganizationalSchedule', 'Position.Read'],
}));
vi.mock('../hooks/usePersonOrganizationalAssignments', () => ({
  usePersonOrganizationalAssignments: () => ({ assignments: state.assignments, movements: [],
    isLoading: false, isFetching: false, isBusy: false, isAssigning: false }),
}));
vi.mock('@/features/access-approval-policy/api/accessApprovalPolicyRepository', () => ({
  getAccessApprovalPolicy: async () => ({ actionPolicies: [] }),
}));
vi.mock('@/features/auth/AuthContext', () => ({
  useAuth: () => ({ currentSysUser: null }),
  useGrantedResourcePermissions: () => state.grants,
  useResourcePermission: (permission: string) => state.grants.includes(permission),
}));
vi.mock('@/services/systemTimeZone', async original => ({
  ...await original<typeof import('@/services/systemTimeZone')>(),
  useSystemTimeZone: () => ({ data: { ianaId: 'UTC' } }),
}));
vi.mock('./PersonAssignPositionModal', () => ({ PersonAssignPositionModal: () => null }));
vi.mock('./PersonAssignmentActionModal', () => ({ PersonAssignmentActionModal: () => null }));

let client: QueryClient;
beforeEach(() => {
  client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  state.assignments = [{ id: 'asignacion', rowVersion: 'version', organizationUnitPositionId: 'pareja',
    organizationUnitId: 'unidad', positionId: 'puesto', organizationUnitName: 'Sucursal', positionName: 'Cajero',
    isPrimary: true, validFrom: '2099-01-01T00:00:00Z', status: 'Programada', normalizedStatus: 'Scheduled',
    statusLabel: 'Programada', isHistorical: false, governedOperations: [] }];
});
afterEach(() => { cleanup(); client.clear(); vi.unstubAllGlobals(); });

it.each([false, true])('el bloqueo de edición conserva sólo la cancelación ya autorizada (%s)', async canCancelPlans => {
  render(<MemoryRouter><QueryClientProvider client={client}>
    <PersonOrganizationalAssignmentsSection personId="persona" formData={EMPTY_PERSON_FORM}
      setFormData={vi.fn()} disabled canCancelPlans={canCancelPlans} />
  </QueryClientProvider></MemoryRouter>);
  fireEvent.click(screen.getByRole('tab', { name: 'Programados' }));
  expect(screen.queryByRole('button', { name: 'Asignar puesto' })).toBeNull();
  const button = await screen.findByRole('button', { name: 'Acciones de contexto' });
  if (!canCancelPlans) {
    fireEvent.pointerDown(button, { button: 0, ctrlKey: false });
    expect(await screen.findByRole('menuitem', { name: 'Ver Posición' })).toBeTruthy();
    expect(screen.queryByRole('menuitem', { name: 'Ver Unidad organizativa' })).toBeNull();
    expect(screen.queryByRole('menuitem', { name: 'Cancelar asignación' })).toBeNull();
    return;
  }
  fireEvent.pointerDown(button, { button: 0, ctrlKey: false });
  expect(await screen.findByRole('menuitem', { name: 'Cancelar asignación' })).toBeTruthy();
  expect(screen.queryByRole('menuitem', { name: 'Mover' })).toBeNull();
  expect(screen.queryByRole('menuitem', { name: 'Hacer principal' })).toBeNull();
  expect(screen.queryByRole('menuitem', { name: 'Finalizar' })).toBeNull();
});
