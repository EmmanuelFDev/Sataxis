// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { ApprovalProgress } from './ApprovalProgress';
import { ApprovalFlowSummary } from './ApprovalFlowSummary';
import type { ApprovalFlow, ApprovalStep } from './approvalFlow';

const originalScrollIntoView = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'scrollIntoView');
beforeEach(() => {
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: vi.fn() });
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
});
afterEach(() => {
  cleanup(); vi.unstubAllGlobals();
  if (originalScrollIntoView) Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', originalScrollIntoView);
  else Reflect.deleteProperty(HTMLElement.prototype, 'scrollIntoView');
});

function steps(count = 80): ApprovalStep[] {
  return Array.from({ length: count }, (_, index) => ({
    obligationId: `obligation-${index}`, cycleId: 'cycle', level: index % 2 + 1,
    approver: `Designación ${index}`, approverUsername: `usuario${index}`,
    approverPersonName: index === 79 ? 'María Álvarez' : `Persona ${index}`,
    status: 'Pending', decidedBy: null, comment: null, decidedAt: null,
  }));
}

it.each(['stacked', 'properties'] as const)('carga al desplazarse y permite buscar fuera del tramo visible en %s', async layout => {
  render(<ApprovalProgress steps={steps()} layout={layout} />);
  expect(screen.getAllByRole('listitem')).toHaveLength(25);
  const list = screen.getByRole('list');
  const scroll = list.querySelector('.overflow-y-auto')!;
  fireEvent.scroll(scroll);
  expect(screen.getAllByRole('listitem')).toHaveLength(50);
  await userEvent.type(screen.getByRole('textbox', { name: 'Buscar por nombre, apellido, cuenta o Grupo' }), 'alvarez MARIA');
  await waitFor(() => expect(screen.getAllByRole('listitem')).toHaveLength(1));
  expect(screen.getByRole('listitem').textContent).toContain('usuario79 (María Álvarez)');
  expect(screen.getByRole('status').textContent).toBe('1 de 80 designaciones');
  await userEvent.click(screen.getByRole('button', { name: 'Limpiar búsqueda' }));
  await waitFor(() => expect(screen.getAllByRole('listitem')).toHaveLength(25));
});

it('combina búsqueda y nivel sobre todo el circuito, sin cambiar el estado ni la evidencia', async () => {
  const source = steps();
  source[79] = { ...source[79], comment: 'Decisión histórica conservada', status: 'Approved' };
  render(<ApprovalProgress steps={source} layout="properties" />);
  fireEvent.keyDown(screen.getByRole('combobox', { name: 'Filtrar por nivel' }), { key: 'ArrowDown' });
  fireEvent.click(await screen.findByRole('option', { name: 'Nivel 1' }));
  expect(screen.getByRole('status').textContent).toBe('40 de 80 designaciones');
  await userEvent.type(screen.getByRole('textbox'), 'alvarez');
  await screen.findByText('No hay designaciones que coincidan con los filtros.');
  fireEvent.keyDown(screen.getByRole('combobox', { name: 'Filtrar por nivel' }), { key: 'ArrowDown' });
  fireEvent.click(await screen.findByRole('option', { name: 'Nivel 2' }));
  expect(screen.getAllByRole('listitem')).toHaveLength(1);
  expect(screen.getByRole('listitem').textContent).toContain('Aprobado');
  expect(screen.getByText('Decisión histórica conservada')).toBeTruthy();
  expect(source).toHaveLength(80);
});

it('permite cargar con teclado, informa la posición y termina sin duplicar filas', async () => {
  render(<ApprovalProgress steps={steps(26)} />);
  const list = screen.getByRole('list');
  fireEvent.keyDown(list.querySelector('.overflow-y-auto')!, { key: 'PageDown' });
  expect(screen.getAllByRole('listitem')).toHaveLength(26);
  expect(screen.getAllByRole('listitem')[25].getAttribute('aria-posinset')).toBe('26');
  expect(screen.getAllByRole('listitem')[25].getAttribute('aria-setsize')).toBe('26');
  fireEvent.keyDown(list.querySelector('.overflow-y-auto')!, { key: 'PageDown' });
  expect(screen.getAllByRole('listitem')).toHaveLength(26);
  expect(screen.getByRole('region', { name: 'Designaciones del circuito' }).getAttribute('tabindex')).toBe('0');
});

it('busca Grupos y conserva los filtros al refrescar la evidencia del mismo circuito', async () => {
  const source = steps(2);
  source[1] = { ...source[1], approver: 'Administradores SATAxis', approverType: 'Group',
    approverUsername: null, approverPersonName: null };
  const view = render(<ApprovalProgress steps={source} />);
  await userEvent.type(screen.getByRole('textbox'), 'administradores');
  await waitFor(() => expect(screen.getAllByRole('listitem')).toHaveLength(1));
  view.rerender(<ApprovalProgress steps={[source[0], { ...source[1], status: 'Approved' }]} />);
  expect(screen.getAllByRole('listitem')).toHaveLength(1);
  expect(screen.getByRole('listitem').textContent).toContain('Aprobado');
  expect(screen.getByRole('status').textContent).toBe('1 de 2 designaciones');
});

it('no agrega filtros a una lista de una sola designación', () => {
  render(<ApprovalProgress steps={steps(1)} />);
  expect(screen.queryByRole('textbox')).toBeNull();
  expect(screen.queryByRole('combobox')).toBeNull();
  expect(screen.getAllByRole('listitem')).toHaveLength(1);
});

it('reinicia los filtros al navegar a otro flujo', async () => {
  const flow: ApprovalFlow = { workflowId: 'flujo-a', operationLabel: 'Trasladar', policyName: '',
    status: 'Pending', requiredApprovalCount: 1, approvalCount: 0, currentLevel: 1,
    canApprove: false, canReject: false, steps: steps() };
  const view = render(<ApprovalFlowSummary flow={flow} />);
  await userEvent.type(screen.getByRole('textbox'), 'alvarez');
  await waitFor(() => expect(screen.getAllByRole('listitem')).toHaveLength(1));
  view.rerender(<ApprovalFlowSummary flow={{ ...flow, workflowId: 'flujo-b', steps: steps(2) }} />);
  expect((screen.getByRole('textbox') as HTMLInputElement).value).toBe('');
  expect(screen.getAllByRole('listitem')).toHaveLength(2);
});

it('busca el nombre histórico visible cuando designado y decisor son la misma cuenta', async () => {
  const source = steps(2);
  source[1] = { ...source[1], approverPersonName: null, decidedBy: source[1].approverUsername!,
    decidedByPersonName: 'Ángela Vélez', status: 'Approved' };
  render(<ApprovalProgress steps={source} />);
  await userEvent.type(screen.getByRole('textbox'), 'velez');
  await waitFor(() => expect(screen.getAllByRole('listitem')).toHaveLength(1));
  expect(screen.getByRole('listitem').textContent).toContain('usuario1 (Ángela Vélez)');
});
