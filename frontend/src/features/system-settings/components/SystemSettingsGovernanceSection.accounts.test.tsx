// @vitest-environment jsdom
import { useState } from 'react';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { SystemSettingsGovernanceSection } from './SystemSettingsGovernanceSection';

vi.mock('../hooks/useAgileExpirationPolicies', () => ({
  useAgileExpirationPolicies: () => ({ policies: [], busy: false, save: vi.fn(), remove: vi.fn() }),
}));
vi.mock('./SystemSettingsAccountDiscoverySection', () => ({ SystemSettingsAccountDiscoverySection: () => null }));
vi.mock('./AgileExpirationPolicyPanel', () => ({ AgileExpirationPolicyPanel: () => null }));
const originalScroll = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'scrollIntoView');
beforeEach(() => { Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: vi.fn() }); });
afterEach(() => {
  cleanup(); vi.restoreAllMocks();
  if (originalScroll) Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', originalScroll);
  else Reflect.deleteProperty(HTMLElement.prototype, 'scrollIntoView');
});

it('usa resolución explícita e incidencia sin generar cambios iniciales y mantiene los destinatarios al automatizar la creación', async () => {
  const changed = vi.fn();
  function Scenario() {
    const [values, setValues] = useState<{ [key: string]: string }>({});
    return <SystemSettingsGovernanceSection value={key => values[key] ?? ''} setValue={(key, value) => {
      changed(key, value); setValues(previous => ({ ...previous, [key]: value }));
    }} />;
  }
  render(<Scenario />);
  expect(screen.getByRole('combobox', { name: 'Vinculación de una Cuenta existente' }).textContent).toBe('Requiere resolución explícita');
  const action = () => screen.getByRole('combobox', { name: 'Cuando falta una Cuenta y no hay usuario' });
  expect(action().textContent).toBe('Derivar a una incidencia');
  expect(changed).not.toHaveBeenCalled();
  const principal = () => screen.getByRole('combobox', { name: 'Destinatario principal' });
  fireEvent.keyDown(principal(), { key: 'ArrowDown' });
  fireEvent.keyDown(await screen.findByRole('option', { name: 'Responsable técnico del Conector' }), { key: 'Enter' });
  await waitFor(() => expect(principal().textContent).toBe('Responsable técnico del Conector'));
  fireEvent.keyDown(action(), { key: 'ArrowDown' });
  fireEvent.keyDown(await screen.findByRole('option', { name: 'Preparar Cuenta lógica automáticamente' }), { key: 'Enter' });
  await screen.findByText(/Si la preparación automática no puede resolver la Cuenta lógica/);
  expect(screen.getByRole('combobox', { name: 'Destinatario principal' }).textContent).toBe('Responsable técnico del Conector');
  expect(screen.getByRole('combobox', { name: 'Destinatario de respaldo' }).textContent).toBe('Responsable técnico de la Plataforma');
  fireEvent.keyDown(action(), { key: 'ArrowDown' });
  fireEvent.keyDown(await screen.findByRole('option', { name: 'Derivar a una incidencia' }), { key: 'Enter' });
  await waitFor(() => expect(action().textContent).toBe('Derivar a una incidencia'));
  expect(principal().textContent).toBe('Responsable técnico del Conector');
}, 15000);
