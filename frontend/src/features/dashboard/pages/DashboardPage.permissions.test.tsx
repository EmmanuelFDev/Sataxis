// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { DashboardPage } from './DashboardPage';

const { getGrants, loadDashboard } = vi.hoisted(() => ({
  getGrants: vi.fn<() => string[]>(),
  loadDashboard: vi.fn(),
}));

vi.mock('@/features/auth/AuthContext', () => ({ useGrantedResourcePermissions: getGrants }));
vi.mock('../hooks/useDashboardData', () => ({ useDashboardData: loadDashboard }));

afterEach(() => {
  cleanup();
  vi.clearAllMocks();
});

it.each([
  { profile: 'sin concesiones', grants: [] },
  { profile: 'con permiso ejecutivo y sin acceso a las fuentes', grants: ['Dashboard.ReadExecutive'] },
])('muestra el tablero vacío $profile sin consultar indicadores', ({ grants }) => {
  getGrants.mockReturnValue(grants);
  render(<DashboardPage />);

  expect(screen.getByRole('heading', { name: 'Tablero de control' })).toBeTruthy();
  expect(screen.getByText('Sin indicadores disponibles')).toBeTruthy();
  expect(loadDashboard).not.toHaveBeenCalled();
});
