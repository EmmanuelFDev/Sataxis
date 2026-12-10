// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it } from 'vitest';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import { OperationalAlerts } from './OperationalAlerts';

const own = governedOperationSummarySchema.parse({
  taskId: '11111111-1111-4111-8111-111111111111',
  entityType: 'Person',
  entityId: '22222222-2222-4222-8222-222222222222',
  operationType: 'AssignRelation',
  operationLabel: 'Asignación',
  jobType: 'AccessModelReconciliation',
  status: 'Completed',
  presentationState: 'RequiresAttention',
  summary: 'La tarea propia requiere atención.',
  requestedAt: '2026-11-23T12:00:00Z',
  availableAt: '2026-11-23T12:00:00Z',
  isPending: false,
  isTerminal: true,
  applied: true,
  effectiveState: 'Applied',
  childSummary: { total: 1, active: 0, failed: 1, completed: 0, cancelled: 0 },
});
const related = governedOperationSummarySchema.parse({
  ...own,
  taskId: '33333333-3333-4333-8333-333333333333',
  entityType: 'Account',
  operationType: 'Revoke',
  operationLabel: 'Revocar Permiso Técnico',
  elementTypeLabel: 'Acceso',
  compactElementLabel: 'ana.sql',
  elementLabel: 'Cuenta ana.sql · SQL Server · Permiso Técnico de prueba',
  compactSummary: 'No se pudo verificar la Cuenta ana.sql porque falló la consulta de identidad externa.',
  summary: 'La tarea relacionada requiere atención.',
});
const secondRelated = governedOperationSummarySchema.parse({
  ...related,
  taskId: '44444444-4444-4444-8444-444444444444',
  compactElementLabel: 'ana.ad',
  compactSummary: 'No se pudo verificar la Cuenta ana.ad porque falló la consulta de identidad externa.',
});
const thirdRelated = governedOperationSummarySchema.parse({
  ...related,
  taskId: '55555555-5555-4555-8555-555555555555',
  compactElementLabel: 'ana.sap',
  compactSummary: 'No se pudo verificar la Cuenta ana.sap porque falló la consulta de identidad externa.',
});

afterEach(cleanup);

it('mantiene la vista inline sin doble scroll y abre un modal con todo el detalle al pulsar Ver más', () => {
  const extraOwn = [2, 3, 4, 5].map(idx => governedOperationSummarySchema.parse({
    ...own,
    taskId: `11111111-1111-4111-8111-11111111111${idx}`,
    summary: `Operación propia ${idx}.`,
  }));

  render(<MemoryRouter><OperationalAlerts
    governedOperations={[own, ...extraOwn]}
    pendingOperations={[own, ...extraOwn, related]}
  /></MemoryRouter>);

  expect(document.querySelector('.scroll-mask-container')).toBeNull();
  expect(screen.getByText('La tarea propia requiere atención.')).toBeTruthy();
  expect(screen.getByText('Operación propia 2.')).toBeTruthy();
  expect(screen.getByText('Operación propia 3.')).toBeTruthy();
  expect(screen.queryByText('Operación propia 4.')).toBeNull();
  expect(screen.queryByText(/No se pudo verificar la Cuenta ana\.sql/)).toBeNull();

  fireEvent.click(screen.getByRole('button', { name: 'Ver 3 actividades más' }));

  const dialogs = screen.getAllByRole('dialog');
  expect(dialogs.length).toBeGreaterThan(0);
  expect(screen.getByText('5 propias · 1 relacionada (6 en total)')).toBeTruthy();
  expect(screen.getByText('Operación propia 4.')).toBeTruthy();
  expect(screen.getByText('Operación propia 5.')).toBeTruthy();
  expect(screen.getByText('ana.sql').tagName).toBe('STRONG');

  fireEvent.click(screen.getByText('Cerrar'));
  expect(screen.queryByRole('dialog')).toBeNull();
});

it('conserva la presentación y oculta las alertas relacionadas detrás de Ver más', () => {
  render(<MemoryRouter><OperationalAlerts
    governedOperations={[own]}
    pendingOperations={[own, related]}
  /></MemoryRouter>);

  expect(screen.getByRole('button', { name: /Actividad operativa/ })).toBeTruthy();
  expect(screen.getByText('La tarea propia requiere atención.')).toBeTruthy();
  expect(screen.queryByText(/No se pudo verificar la Cuenta ana\.sql/)).toBeNull();

  fireEvent.click(screen.getByRole('button', { name: 'Ver 1 alerta relacionada' }));
  expect(screen.queryByRole('dialog')).toBeNull();
  expect(screen.getByText('ana.sql').tagName).toBe('STRONG');
  const relatedRow = screen.getByText('ana.sql').parentElement;
  expect(relatedRow?.textContent).toContain('No se pudo verificar la Cuenta ana.sql porque falló la consulta de identidad externa.');
  expect(relatedRow?.textContent).not.toContain('·');
});

it('permite desactivar únicamente la presentación de alertas relacionadas', () => {
  render(<MemoryRouter><OperationalAlerts
    governedOperations={[own]}
    pendingOperations={[own, related]}
    showRelatedOperations={false}
    variant="trace"
  /></MemoryRouter>);

  expect(screen.getByText('La tarea propia requiere atención.')).toBeTruthy();
  expect(screen.queryByText(/No se pudo verificar la Cuenta ana\.sql/)).toBeNull();
  expect(screen.queryByRole('button', { name: /alerta relacionada/ })).toBeNull();
});

it('permite anticipar una cantidad acotada de alertas relacionadas sin cambiar el valor por defecto', () => {
  render(<MemoryRouter><OperationalAlerts
    governedOperations={[own]}
    pendingOperations={[own, related, secondRelated, thirdRelated]}
    initialRelatedVisibleCount={2}
  /></MemoryRouter>);

  expect(screen.getByText('ana.sql').tagName).toBe('STRONG');
  expect(screen.getByText('ana.ad').tagName).toBe('STRONG');
  expect(screen.queryByText('ana.sap')).toBeNull();
  expect(screen.getByRole('button', { name: 'Ver 1 alerta relacionada' })).toBeTruthy();
});

it('mantiene visibles las tareas propias y las alertas de dominio antes de las relacionadas', () => {
  render(<MemoryRouter><OperationalAlerts
    items={[{
      id: 'domain-alert',
      title: 'Eliminación pendiente',
      variant: 'rose',
    }]}
    governedOperations={[own]}
    pendingOperations={[own, related]}
  /></MemoryRouter>);

  expect(screen.getByText('La tarea propia requiere atención.')).toBeTruthy();
  expect(screen.getByText('Eliminación pendiente')).toBeTruthy();
  expect(screen.queryByText(/No se pudo verificar la Cuenta ana\.sql/)).toBeNull();
  expect(screen.getByRole('button', { name: 'Ver 1 alerta relacionada' })).toBeTruthy();
});

it('agrupa alertas operativas con mensaje y estado idénticos y permite inspeccionar cada tarea en el modal', () => {
  const repeatedA = governedOperationSummarySchema.parse({
    ...related,
    taskId: 'aaaaaaaa-1111-4111-8111-111111111111',
    elementLabel: 'Cuenta ana.sql · Aplicación A',
  });
  const repeatedB = governedOperationSummarySchema.parse({
    ...related,
    taskId: 'bbbbbbbb-2222-4222-8222-222222222222',
    elementLabel: 'Cuenta ana.sql · Aplicación B',
  });
  const repeatedC = governedOperationSummarySchema.parse({
    ...related,
    taskId: 'cccccccc-3333-4333-8333-333333333333',
    elementLabel: 'Cuenta ana.sql · Aplicación C',
  });

  render(<MemoryRouter><OperationalAlerts
    governedOperations={[]}
    pendingOperations={[repeatedA, repeatedB, repeatedC]}
    initialRelatedVisibleCount={2}
    groupIdentical
  /></MemoryRouter>);

  expect(screen.getByText('×3')).toBeTruthy();
  fireEvent.click(screen.getByRole('button', { name: 'Ver 3 tareas' }));

  expect(screen.getAllByRole('dialog').length).toBeGreaterThan(0);
  expect(document.querySelector('[data-operation-trigger="aaaaaaaa-1111-4111-8111-111111111111"]')).toBeTruthy();
  expect(document.querySelector('[data-operation-trigger="bbbbbbbb-2222-4222-8222-222222222222"]')).toBeTruthy();
  expect(document.querySelector('[data-operation-trigger="cccccccc-3333-4333-8333-333333333333"]')).toBeTruthy();
  expect(screen.queryByText('Cuenta ana.sql · Aplicación A')).toBeNull();
});

it('cuenta siempre las alertas reales ocultas (7) y respeta groupIdentical dentro del modal', () => {
  const syncTasks = [1, 2, 3, 4, 5].map(idx => governedOperationSummarySchema.parse({
    ...related,
    taskId: `1000000${idx}-1111-4111-8111-111111111111`,
    operationLabel: 'Sincronizar acceso de la Aplicación',
    elementLabel: `Cuenta aacosta_pr1 · App ${idx}`,
    compactSummary: 'No se pudo verificar la Cuenta aacosta_pr1 porque falló la consulta de identidad externa.',
  }));
  const verifyTasks = [1, 2].map(idx => governedOperationSummarySchema.parse({
    ...related,
    taskId: `2000000${idx}-2222-4222-8222-222222222222`,
    operationType: 'VerifyExternalIdentity',
    operationLabel: 'Verificar identidad externa',
    elementTypeLabel: undefined,
    elementLabel: `Cuenta aacosta_pr1 · Verificación ${idx}`,
    compactSummary: 'No se pudo verificar la Cuenta aacosta_pr1 porque falló la consulta de identidad externa.',
  }));
  const allSeven = [...syncTasks, ...verifyTasks];

  // Por defecto (sin agrupar): muestra 7 y abre las 7 individuales en el modal sin texto adicional
  const { unmount } = render(<MemoryRouter><OperationalAlerts
    governedOperations={[]}
    pendingOperations={allSeven}
  /></MemoryRouter>);

  fireEvent.click(screen.getByRole('button', { name: 'Ver 7 alertas relacionadas' }));
  expect(screen.getByText('7 registros operativos')).toBeTruthy();
  expect(document.querySelector('[data-operation-trigger="10000001-1111-4111-8111-111111111111"]')).toBeTruthy();
  expect(document.querySelector('[data-operation-trigger="20000002-2222-4222-8222-222222222222"]')).toBeTruthy();
  expect(screen.queryByText('Cuenta aacosta_pr1 · App 1')).toBeNull();
  unmount();

  // Con groupIdentical=true: sigue diciendo "Ver 7 alertas relacionadas" y abre agrupado en 2 con opción de ver las 7
  render(<MemoryRouter><OperationalAlerts
    governedOperations={[]}
    pendingOperations={allSeven}
    groupIdentical
  /></MemoryRouter>);

  fireEvent.click(screen.getByRole('button', { name: 'Ver 7 alertas relacionadas' }));
  expect(screen.getByText('7 registros operativos · 2 grupos')).toBeTruthy();
  expect(screen.getByText('×5')).toBeTruthy();
  expect(screen.getByText('×2')).toBeTruthy();

  fireEvent.click(screen.getByRole('button', { name: 'Ver detalle completo (7)' }));
  expect(document.querySelector('[data-operation-trigger="10000001-1111-4111-8111-111111111111"]')).toBeTruthy();
  expect(document.querySelector('[data-operation-trigger="20000002-2222-4222-8222-222222222222"]')).toBeTruthy();
});
