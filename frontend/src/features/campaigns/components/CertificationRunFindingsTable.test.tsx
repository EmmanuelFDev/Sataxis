// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import type { CertificationAccessDeviationDto } from '@/features/certification-process/domain/certificationExecution.types';
import { CertificationRunFindingsTable } from './CertificationRunFindingsTable';

const permissions = vi.hoisted(() => new Set<string>());
vi.mock('@/features/auth/AuthContext', () => ({ useResourcePermission: (key: string) => permissions.has(key) }));
vi.mock('./CertificationRunFindingFilters', () => ({ CertificationRunFindingFilters: () => null }));
vi.mock('@/features/access-deviations/components/AccessDeviationDetailContainer', () => ({
  AccessDeviationDetailContainer: () => <div role="dialog" aria-label="Detalle del desvío" />,
}));

afterEach(() => {
  cleanup();
  permissions.clear();
  vi.unstubAllGlobals();
});

const finding: CertificationAccessDeviationDto = {
  id: '10000000-0000-0000-0000-000000000001',
  itemId: '20000000-0000-0000-0000-000000000001',
  deviationNumber: 'DES-1', type: 'Excess', status: 'Open', severity: 'High',
  description: 'Acceso excedente', recommendation: 'Revocar', personId: 1, accountId: 2,
  technicalPlatformId: 3, businessApplicationId: 4, technicalPermissionId: 5,
  personPublicId: '30000000-0000-0000-0000-000000000001',
  businessApplicationPublicId: '40000000-0000-0000-0000-000000000001',
  personDisplayName: 'Identidad de prueba', employeeNumber: '1', accountName: 'cuenta',
  technicalPlatformName: 'Plataforma', applicationName: 'Aplicación', permissionName: 'Permiso',
  findingType: 'Excess', justification: 'Acceso excedente', technicalRoleId: null, roleName: '',
  createdAt: null, updatedAt: null, dueDate: null, accessDisplayName: 'Permiso', accessCode: 'PERMISO',
};

it('abre la ficha sólo con permiso de Desvíos y la cierra si se revoca el permiso', () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  const table = () => <CertificationRunFindingsTable runId="30000000-0000-0000-0000-000000000001" ianaTimeZone="UTC"
    deviations={[finding]} evaluations={[]} />;
  const view = render(table());
  fireEvent.click(screen.getByText('Identidad de prueba'));
  expect(screen.queryByRole('dialog')).toBeNull();

  permissions.add('AccessDeviation.Read');
  view.rerender(table());
  fireEvent.click(screen.getByText('Identidad de prueba'));
  expect(screen.getByRole('dialog', { name: 'Detalle del desvío' })).toBeTruthy();

  permissions.delete('AccessDeviation.Read');
  view.rerender(table());
  expect(screen.queryByRole('dialog')).toBeNull();
  permissions.add('AccessDeviation.Read');
  view.rerender(table());
  expect(screen.queryByRole('dialog')).toBeNull();
});
