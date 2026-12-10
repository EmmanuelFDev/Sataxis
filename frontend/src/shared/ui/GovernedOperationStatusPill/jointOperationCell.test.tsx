// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import { EntityOperationContext } from '@/shared/governed-operations/EntityOperationContext';
import { GovernedOperationStatusCell } from './GovernedOperationStatusCell';

const operation = governedOperationSummarySchema.parse({
  taskId: '11111111-1111-4111-8111-111111111111', entityType: 'Person', operationType: 'Deactivate',
  operationLabel: 'Desactivar Persona y actualizar Persona', actionLabel: 'Desactivación y edición',
  jobType: 'AgilePersonLifecycle', status: 'Paused', presentationState: 'PendingApproval', summary: '',
  requestedAt: '2026-11-03T20:00:00Z', availableAt: '2026-11-03T20:00:00Z',
  isPending: true, isTerminal: false, applied: false, effectiveState: 'Pending',
  childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 },
});
afterEach(cleanup);

it('propaga el clic del espacio libre de la celda pero no el de la píldora interactiva', () => {
  const onRowClick = vi.fn();
  render(
    <MemoryRouter>
      <div onClick={onRowClick}>
        <GovernedOperationStatusCell operations={[operation]} />
      </div>
    </MemoryRouter>,
  );

  const pill = screen.getByRole('link', { name: /^Desactivación y edición - Pendiente de aprobación/ });
  const cell = pill.closest('.governedOperationStatusCell');
  expect(cell).toBeTruthy();

  fireEvent.click(cell!);
  expect(onRowClick).toHaveBeenCalledTimes(1);

  fireEvent.click(pill);
  expect(onRowClick).toHaveBeenCalledTimes(1);
});

it('puede medir por contenido dentro de una fila compacta sin desplazar sus indicadores hermanos', () => {
  render(
    <MemoryRouter>
      <GovernedOperationStatusCell operations={[operation]} fillAvailableWidth={false} />
    </MemoryRouter>,
  );

  const cell = screen.getByRole('link', { name: /^Desactivación y edición - Pendiente de aprobación/ })
    .closest('.governedOperationStatusCell');
  const classes = cell?.className.split(/\s+/) ?? [];
  expect(classes).toContain('w-auto');
  expect(classes).toContain('shrink-0');
  expect(classes).not.toContain('w-full');
});

it('muestra las dos operaciones en una entrada con el UUID original de la propuesta', () => {
  render(<MemoryRouter><GovernedOperationStatusCell operations={[operation]} /></MemoryRouter>);
  const link = screen.getByRole('link', { name: /^Desactivación y edición - Pendiente de aprobación/ });
  expect(link.getAttribute('data-operation-trigger')).toBe(operation.taskId);
  expect(screen.queryByText('+1 tarea')).toBeNull();
});

it('muestra por defecto la tarea prioritaria y un contador para las restantes', async () => {
  const user = userEvent.setup();
  const own = { ...operation, taskId: '22222222-2222-4222-8222-222222222222', actionLabel: null,
    operationType: 'Activate', operationLabel: 'Activar Persona' };
  render(<MemoryRouter><GovernedOperationStatusCell operations={[own, operation]} /></MemoryRouter>);
  const additionalTasks = screen.getByRole('button', { name: '+1 tarea' });
  expect(additionalTasks.textContent).toContain('+1');
  expect(additionalTasks.textContent).not.toContain('tarea');
  const cell = additionalTasks.closest('.governedOperationStatusCell');
  expect(cell?.className).toContain('flex-nowrap');
  expect(cell?.className).not.toContain('flex-wrap ');
  expect(cell?.querySelector('.governedTaskPillTrigger')?.className).not.toContain('flex-1');
  await user.click(additionalTasks);
  const menu = await screen.findByRole('menu', { name: 'Tareas pendientes' });
  expect(menu.className).toContain('max-h-80');
  expect(menu.className).toContain('overflow-y-auto');
  expect(await screen.findByRole('menuitem', { name: 'Desactivación y edición - Pendiente de aprobación' })).toBeTruthy();
});

it('mantiene un solo popover abierto al alternar entre la píldora y sus tareas adicionales', async () => {
  const user = userEvent.setup();
  const open = vi.fn();
  const closeMenu = vi.fn();
  const second = {
    ...operation,
    taskId: '22222222-2222-4222-8222-222222222222',
    operationType: 'Activate',
    operationLabel: 'Activar Persona',
    actionLabel: 'Activación',
  };
  render(<MemoryRouter><EntityOperationContext.Provider value={{ open, closeMenu, menuTaskId: operation.taskId }}>
    <GovernedOperationStatusCell operations={[operation, second]} />
  </EntityOperationContext.Provider></MemoryRouter>);

  const primaryTrigger = screen.getByRole('link', { name: /^Desactivación y edición - Pendiente de aprobación/ });
  await user.click(screen.getByRole('button', { name: '+1 tarea' }));
  expect(closeMenu).toHaveBeenCalledOnce();
  expect(await screen.findByRole('menu', { name: 'Tareas pendientes' })).toBeTruthy();

  fireEvent.click(primaryTrigger);
  expect(open).toHaveBeenCalledWith(expect.objectContaining({ operation }));
  await waitFor(() => expect(screen.queryByRole('menu', { name: 'Tareas pendientes' })).toBeNull());
});

it('permite agrupar explícitamente todas las tareas sin perder el orden ni el estado individual', async () => {
  const user = userEvent.setup();
  const failed = {
    ...operation,
    presentationState: 'Failed' as const,
    status: 'Failed',
  };
  const running = {
    ...operation,
    taskId: '22222222-2222-4222-8222-222222222222',
    operationType: 'Activate',
    operationLabel: 'Activar Persona',
    actionLabel: null,
    presentationState: 'Running' as const,
    status: 'Running',
  };
  render(<MemoryRouter><GovernedOperationStatusCell
    operations={[failed, running]}
    multipleOperationsPresentation="bundle"
  /></MemoryRouter>);

  const bundle = screen.getByRole('button', { name: '2 tareas pendientes' });
  expect(bundle.textContent).toContain('2 tareas pendientes');
  expect(bundle.className).toContain('governedTaskPillTrigger');
  expect(screen.queryByRole('link', { name: /Desactivación y edición/ })).toBeNull();
  expect(screen.queryByRole('button', { name: '+1 tarea' })).toBeNull();

  await user.click(bundle);
  const items = await screen.findAllByRole('menuitem');
  expect(items).toHaveLength(2);
  expect(items[0].textContent).toBe('Desactivación y edición - Fallida');
  expect(items[1].textContent).toBe('Activación en curso');
});

it('cierra el tooltip de una tarea agrupada al desplazar el menú', async () => {
  const user = userEvent.setup();
  const second = {
    ...operation,
    taskId: '22222222-2222-4222-8222-222222222222',
    operationType: 'Activate',
    operationLabel: 'Activar Persona',
    actionLabel: null,
  };
  render(<MemoryRouter><GovernedOperationStatusCell
    operations={[operation, second]}
    multipleOperationsPresentation="bundle"
  /></MemoryRouter>);

  await user.click(screen.getByRole('button', { name: '2 tareas pendientes' }));
  const menu = await screen.findByRole('menu', { name: 'Tareas pendientes' });
  const firstItem = (await screen.findAllByRole('menuitem'))[0];
  await user.hover(firstItem);
  expect(await screen.findByRole('tooltip', {}, { timeout: 2_500 })).toBeTruthy();

  fireEvent.scroll(menu);
  await waitFor(() => expect(screen.queryByRole('tooltip')).toBeNull());
});

it('mantiene comprensible la tarea principal con un estado visual compacto', () => {
  const requiresAttention = {
    ...operation,
    taskKind: 'AccessRemediationTask' as const,
    operationType: 'Revoke',
    operationLabel: 'Revocar Permiso Técnico',
    actionLabel: null,
    elementTypeLabel: 'Acceso',
    presentationState: 'RequiresAttention',
  };
  render(<MemoryRouter><GovernedOperationStatusCell operations={[requiresAttention]} /></MemoryRouter>);
  expect(screen.getByText('Revocar Permiso Técnico · Error')).toBeTruthy();
  expect(screen.queryByText('Ejecución fallida')).toBeNull();
  expect(screen.getByRole('link', {
    name: /^Revocar Permiso Técnico - Error pendiente de resolución/,
  })).toBeTruthy();
});

it('puede mostrar todas las tareas como un listado vertical sin resumen adicional', () => {
  const second = {
    ...operation,
    taskId: '22222222-2222-4222-8222-222222222222',
    taskKind: 'AccessRemediationTask' as const,
    operationLabel: 'Revocar Permiso Técnico',
    actionLabel: null,
  };
  render(
    <MemoryRouter>
      <GovernedOperationStatusCell operations={[operation, second]} showAllOperations />
    </MemoryRouter>,
  );

  const cell = screen.getByText('Desactivación y edición por aprobar').closest('.governedOperationStatusCell');
  expect(cell?.className).toContain('flex-col');
  expect(screen.getByText('Revocar Permiso Técnico por aprobar')).toBeTruthy();
  expect(screen.queryByRole('button', { name: '+1 tarea' })).toBeNull();
});

it('el tooltip real distingue la operación que necesita aprobación y la que no', async () => {
  const user = userEvent.setup();
  const joint = { ...operation, operationApprovals: [
    { entityType: 'Person', operationType: 'Deactivate', operationLabel: 'Desactivación', status: 'Pending', requiredApprovalCount: 1, approvalCount: 0 },
    { entityType: 'Person', operationType: 'UpdateAttributes', operationLabel: 'Edición', status: 'NotRequired', requiredApprovalCount: 0, approvalCount: 0 },
  ] };
  render(<MemoryRouter><GovernedOperationStatusCell operations={[joint]} /></MemoryRouter>);
  await user.hover(screen.getByText('Desactivación y edición por aprobar'));
  const tooltip = await screen.findByRole('tooltip', {}, { timeout: 2500 });
  expect(tooltip.textContent).toContain('Desactivación: aprobación pendiente (0/1)');
  expect(tooltip.textContent).toContain('Edición: sin aprobación requerida');
  expect(tooltip.textContent).toContain('Aplicación conjunta');
});
