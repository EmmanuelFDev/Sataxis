// @vitest-environment jsdom
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { cleanup, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { LoginPage } from './LoginPage';

vi.mock('../../auth/AuthContext', () => ({ useAuth: () => ({ currentSysUser: null }) }));
vi.mock('../components/LoginForm', () => ({ LoginForm: () => <div>Formulario de ingreso</div> }));
const getProductVersion = vi.hoisted(() => vi.fn());
const getProductBuildInfo = vi.hoisted(() => vi.fn());
vi.mock('@/services/api', () => ({ getProductVersion, getProductBuildInfo }));

beforeEach(() => { getProductBuildInfo.mockResolvedValue(null); });
afterEach(cleanup);

it('muestra la versión de producto recibida desde la instalación', async () => {
  getProductVersion.mockResolvedValue('2.0.0');
  render(<MemoryRouter><LoginPage /></MemoryRouter>);
  expect(await screen.findByText('SATAxis v2.0.0')).toBeTruthy();
});

it('conserva el ingreso sin inventar versión si falta el dato', async () => {
  getProductVersion.mockResolvedValue(null);
  render(<MemoryRouter><LoginPage /></MemoryRouter>);
  expect(await screen.findByText('Formulario de ingreso')).toBeTruthy();
  expect(screen.queryByText(/SATAxis v/)).toBeNull();
});

it.each(['qa', 'release'])('presenta la misma compilación en %s', async channel => {
  const buildId = 'a'.repeat(32);
  getProductVersion.mockResolvedValue('1.1.0');
  getProductBuildInfo.mockResolvedValue(channel === 'qa' ? { channel, qaSequence: 2, buildId } : { channel, buildId });
  render(<MemoryRouter><LoginPage /></MemoryRouter>);
  expect(await screen.findByText(channel === 'qa' ? 'SATAxis v1.1.0-qa.2' : 'SATAxis v1.1.0')).toBeTruthy();
  expect(screen.getByText('Compilación ' + buildId)).toBeTruthy();
});

it('muestra el tag RC en una instalación de QA', async () => {
  getProductVersion.mockResolvedValue('1.0.0');
  getProductBuildInfo.mockResolvedValue({ channel: 'qa', qaSequence: 3, rcTag: 'v1.0.0-rc.3', buildId: 'c'.repeat(32) });
  render(<MemoryRouter><LoginPage /></MemoryRouter>);
  expect(await screen.findByText('SATAxis v1.0.0-rc.3')).toBeTruthy();
});

it('distingue una compilación de desarrollo aunque el producto siga en 1.0.0', async () => {
  getProductVersion.mockResolvedValue('1.0.0');
  getProductBuildInfo.mockResolvedValue({ channel: 'development', buildId: 'b'.repeat(32) });
  render(<MemoryRouter><LoginPage /></MemoryRouter>);
  expect(await screen.findByText('Desarrollo · Compilación ' + 'b'.repeat(32))).toBeTruthy();
});
