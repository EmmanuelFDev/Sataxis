// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { ApproverSelector } from './ApproverSelector';

vi.mock('@/services/api', () => ({
  api: { raw: vi.fn() },
}));

const originalScrollIntoView = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'scrollIntoView');

beforeEach(() => {
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: vi.fn() });
  vi.stubGlobal('ResizeObserver', class {
    observe() { }
    unobserve() { }
    disconnect() { }
  });
  vi.mocked(api.raw).mockResolvedValue({
    items: [
      { id: 'group-1', type: 'Group', name: 'Administradores', description: 'SATAXIS_ADMINISTRATORS', isActive: true },
      { id: 'group-2', type: 'Group', name: 'Auditores', description: 'SATAXIS_AUDITORS', isActive: true },
    ],
    total: 2,
    page: 1,
    pageSize: 20,
  });

});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  vi.clearAllMocks();
  if (originalScrollIntoView) Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', originalScrollIntoView);
  else Reflect.deleteProperty(HTMLElement.prototype, 'scrollIntoView');
});

describe('ApproverSelector', () => {
  it.each(['Any', 'All'] as const)('conserva el requisito del nivel pendiente %s al agregar otro grupo', async decisionMode => {
    const onChange = vi.fn();
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(<QueryClientProvider client={client}>
      <ApproverSelector value={{ groupId: 'group-1', userId: null, label: 'Administradores', decisionMode, levelId: 'nivel-original' }}
        structureLocked onChange={onChange} />
      <SataxisDialogHost />
    </QueryClientProvider>);
    fireEvent.click(screen.getByText('Administradores'));
    fireEvent.click(await screen.findByRole('option', { name: /Auditores/ }));
    expect(screen.getAllByRole('option', { selected: true })).toHaveLength(2);
    expect((screen.getByRole('group', { name: '¿Cuántas aprobaciones se requieren?' }) as HTMLFieldSetElement).disabled).toBe(true);
    const accept = screen.getByRole('button', { name: 'Aceptar' }) as HTMLButtonElement;
    expect(accept.disabled).toBe(decisionMode === 'All');
    if (decisionMode === 'All') {
      fireEvent.click(accept);
      expect(onChange).not.toHaveBeenCalled();
      return;
    }
    fireEvent.keyDown(screen.getByRole('dialog'), { key: 'Escape' });
    const discard = within(await screen.findByRole('dialog', { name: 'Cambios sin guardar' }));
    fireEvent.click(discard.getByRole('button', { name: /seguir|cancelar/i }));
    expect(screen.getAllByRole('option', { selected: true })).toHaveLength(2);
    fireEvent.click(screen.getByRole('button', { name: 'Aceptar' }));
    expect(onChange).toHaveBeenCalledWith(expect.objectContaining({
      decisionMode: 'Any', levelId: 'nivel-original',
      approvers: [expect.objectContaining({ groupId: 'group-1' }), expect.objectContaining({ groupId: 'group-2' })],
    }));
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('presenta responsables disponibles y no disponibles en una lista plana filtrable', async () => {
    const onChange = vi.fn();
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    vi.mocked(api.raw).mockImplementation(async path => {
      if (path.startsWith('/api/approval-responsibilities/options')) return [
        { id: 'Unit.Primary', label: 'Responsable de la Unidad principal', multiple: false, incompatibleReason: null },
        { id: 'Unit.Destination', label: 'Responsable de la Unidad de destino', multiple: false, incompatibleReason: 'No disponible para Modificar atributos.' },
      ] as never;
      return { items: [], total: 0, page: 1, pageSize: 20 } as never;
    });
    render(<QueryClientProvider client={client}>
      <ApproverSelector value={{ userId: null, groupId: null, label: '' }} onChange={onChange}
        context={{ entityType: 'Person', operations: ['UpdateAttributes', 'MoveOrganizationalPosition'], flowName: 'Identidad y traslado' }} />
    </QueryClientProvider>);
    fireEvent.click(screen.getByText('Seleccionar aprobador'));
    expect(await screen.findByText('No disponible para Modificar atributos.')).toBeTruthy();
    expect(screen.getByRole('option', { name: /Responsable de la Unidad principal/ }).getAttribute('aria-disabled')).toBeNull();
    expect(screen.getByRole('option', { name: /Responsable de la Unidad de destino/ }).getAttribute('aria-disabled')).toBe('true');
    expect(screen.queryByRole('button', { name: 'Responsables no disponibles' })).toBeNull();

    fireEvent.click(screen.getByRole('combobox'));
    fireEvent.keyDown(await screen.findByRole('option', { name: /^Responsables$/ }), { key: 'Enter' });
    expect(await screen.findByPlaceholderText('Buscar responsable…')).toBeTruthy();
    expect(screen.getByText('Responsable de la Unidad principal')).toBeTruthy();
    expect(screen.getByText('Responsable de la Unidad de destino')).toBeTruthy();

    fireEvent.click(screen.getByText('Responsable de la Unidad de destino'));
    expect(onChange).not.toHaveBeenCalled();
    fireEvent.click(screen.getByText('Responsable de la Unidad principal'));
    expect(onChange).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Aceptar' }));
    expect(onChange).toHaveBeenCalledWith({
      userId: null, groupId: null, sourceId: 'Unit.Primary', label: 'Responsable de la Unidad principal', decisionMode: 'Any',
    });
  });

  it('muestra el nombre y el motivo completos en el tooltip de una responsabilidad incompatible', async () => {
    const label = 'Responsables funcionales de todas las Aplicaciones relacionadas con los Permisos Técnicos';
    const reason = 'No disponible para Modificar atributos de la Identidad ni para Trasladar la asignación organizacional.';
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    vi.mocked(api.raw).mockImplementation(async path => {
      if (path.startsWith('/api/approval-responsibilities/options')) return [
        { id: 'Targets.ApplicationFunctional', label, multiple: true, incompatibleReason: reason },
      ] as never;
      return { items: [], total: 0, page: 1, pageSize: 20 } as never;
    });
    render(<QueryClientProvider client={client}>
      <ApproverSelector value={{ userId: null, groupId: null, label: '' }} onChange={vi.fn()}
        context={{ entityType: 'Person', operations: ['UpdateAttributes', 'MoveOrganizationalPosition'], flowName: 'Identidad y traslado' }} />
    </QueryClientProvider>);

    fireEvent.click(screen.getByText('Seleccionar aprobador'));
    fireEvent.pointerEnter(await screen.findByText(label));

    const tooltip = within(await screen.findByRole('tooltip'));
    expect(tooltip.getByText(label)).toBeTruthy();
    expect(tooltip.getByText(reason)).toBeTruthy();
  });

  it('permite desmarcar en el listado una selección guardada que se volvió incompatible', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    const label = 'Responsable de la Unidad de destino';
    vi.mocked(api.raw).mockImplementation(async path => path.startsWith('/api/approval-responsibilities/options')
      ? [{ id: 'Unit.Destination', label, incompatibleReason: 'No disponible para Modificar atributos.' }] as never
      : { items: [], total: 0, page: 1, pageSize: 20 } as never);
    render(<QueryClientProvider client={client}>
      <ApproverSelector value={{ userId: null, groupId: null, label, sourceId: 'Unit.Destination' }} onChange={vi.fn()}
        context={{ entityType: 'Person', operations: ['UpdateAttributes'], flowName: 'Identidad' }} />
    </QueryClientProvider>);

    fireEvent.click(screen.getByText(label));
    await screen.findByText('No disponible para Modificar atributos.');
    const option = screen.getByRole('option', { name: /Responsable de la Unidad de destino/, selected: true });
    expect((screen.getByRole('button', { name: 'Aceptar' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.click(option);
    expect(screen.getByRole('option', { name: /Responsable de la Unidad de destino/, selected: false }).getAttribute('aria-disabled')).toBe('true');
  });

  it.each(['BusinessApplication', 'Access'])('combina usuarios, grupos y responsables para %s', async entityType => {
    const onChange = vi.fn();
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    const sourceId = entityType === 'Access' ? 'Targets.ApplicationFunctional' : 'Application.Functional';
    const label = 'Responsable funcional de Aplicación';
    vi.mocked(api.raw).mockImplementation(async path => path.startsWith('/api/approval-responsibilities/options')
      ? [{ id: sourceId, label, incompatibleReason: null }] as never
      : { items: [
          { id: 'ana', type: 'User', name: 'Ana Vera', isActive: true },
          { id: 'auditores', type: 'Group', name: 'Auditores', isActive: true },
        ], total: 2, page: 1, pageSize: 20 } as never);
    render(<QueryClientProvider client={client}>
      <ApproverSelector value={{ userId: null, groupId: null, label: '' }} onChange={onChange}
        context={{ entityType, operations: [entityType === 'Access' ? 'Grant' : 'UpdateAttributes'], flowName: 'Flujo principal' }} />
      <SataxisDialogHost />
    </QueryClientProvider>);

    fireEvent.click(screen.getByText('Seleccionar aprobador'));
    const mode = screen.getByRole('group', { name: '¿Cuántas aprobaciones se requieren?' }) as HTMLFieldSetElement;
    expect(mode.disabled).toBe(true);
    const user = await screen.findByRole('option', { name: /Ana Vera/ });
    expect(screen.queryByText('Usuarios')).toBeNull();
    expect(screen.queryByText('Grupos')).toBeNull();
    fireEvent.click(user);
    expect(user.getAttribute('aria-selected')).toBe('true');
    expect(mode.disabled).toBe(false);
    fireEvent.click(user);
    expect(user.getAttribute('aria-selected')).toBe('false');
    expect(mode.disabled).toBe(true);
    fireEvent.click(user);
    fireEvent.click(await screen.findByText('Auditores'));
    fireEvent.click(await screen.findByText(label));
    expect(screen.getAllByRole('option', { selected: true })).toHaveLength(3);
    expect(screen.queryByText('Selección del nivel')).toBeNull();
    expect(screen.queryByText('La primera aprobación válida completa el nivel.')).toBeNull();
    expect(screen.getByRole('radio', { name: /^Una aprobación/ }).getAttribute('aria-checked')).toBe('true');
    fireEvent.keyDown(screen.getByRole('dialog'), { key: 'Escape' });
    const discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
    const dialog = within(discard);
    fireEvent.click(dialog.getByRole('button', { name: /seguir|cancelar/i }));
    expect(screen.getByRole('radio', { name: /^Una aprobación/ }).getAttribute('aria-checked')).toBe('true');
    expect(onChange).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Aceptar' }));
    expect(onChange).toHaveBeenCalledWith(expect.objectContaining({
      decisionMode: 'Any',
      approvers: [
        { userId: 'ana', groupId: null, label: 'Ana Vera' },
        { userId: null, groupId: 'auditores', label: 'Auditores' },
        { userId: null, groupId: null, label, sourceId },
      ],
    }));
  });

  it('oculta los aprobadores asignados en otros niveles', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={client}>
        <ApproverSelector
          value={{ userId: null, groupId: null, label: '' }}
          excludedIds={['Group:GROUP-1'.toLowerCase()]}
          onChange={vi.fn()}
        />
      </QueryClientProvider>,
    );

    fireEvent.click(screen.getByText('Seleccionar aprobador'));
    await screen.findByText('Auditores');

    expect(screen.queryByText('Administradores')).toBeNull();
    expect(screen.getByText('Auditores')).toBeTruthy();
  });

  it('oculta un grupo ya asignado aunque su identificador tenga otra capitalización', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={client}>
        <ApproverSelector
          value={{ userId: null, groupId: null, label: '' }}
          excludedIds={['Group:GROUP-1']}
          onChange={vi.fn()}
        />
      </QueryClientProvider>,
    );

    fireEvent.click(screen.getByText('Seleccionar aprobador'));
    await screen.findByText('Auditores');

    expect(screen.queryByText('Administradores')).toBeNull();
  });

  it('mantiene la selección como borrador hasta aceptar y no muestra paginado', async () => {
    const onChange = vi.fn();
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={client}>
        <ApproverSelector
          value={{ userId: null, groupId: null, label: '' }}
          onChange={onChange}
        />
      </QueryClientProvider>,
    );

    fireEvent.click(screen.getByText('Seleccionar aprobador'));
    await screen.findByText('Administradores');

    const fixedPanel = document.querySelector('[style*="height: 270px"]');
    expect(fixedPanel).toBeTruthy();
    expect(fixedPanel?.classList.contains('flex-initial')).toBe(true);
    expect((fixedPanel as HTMLElement | null)?.style.minHeight).toBe('270px');
    fireEvent.click(screen.getByText('Administradores'));

    expect(onChange).not.toHaveBeenCalled();
    expect(screen.getByRole('dialog')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Ir a la página siguiente' })).toBeNull();
    expect(screen.queryByText(/Seleccionado\s+1/i)).toBeNull();

    fireEvent.click(screen.getByRole('button', { name: 'Aceptar' }));
    await waitFor(() => expect(onChange).toHaveBeenCalledWith({
      userId: null,
      groupId: 'group-1',
      label: 'Administradores',
      decisionMode: 'Any',
    }));
  });

  it('mantiene el borrador seleccionado fuera de los resultados de búsqueda remota', async () => {
    vi.mocked(api.raw).mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 });
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={client}>
        <ApproverSelector
          value={{ userId: 'user-1', groupId: null, label: 'Ana Acosta' }}
          onChange={vi.fn()}
        />
      </QueryClientProvider>,
    );

    fireEvent.click(screen.getByText('Ana Acosta'));
    fireEvent.change(screen.getByPlaceholderText('Buscar usuario o grupo...'), { target: { value: 'ananan' } });

    expect(await screen.findByText('No se encontraron ítems para "ananan"')).toBeTruthy();
    expect(screen.queryByRole('option', { name: /Ana Acosta/ })).toBeNull();
    fireEvent.change(screen.getByPlaceholderText('Buscar usuario o grupo...'), { target: { value: '' } });
    const savedApprover = await screen.findByRole('option', { name: /Ana Acosta/, selected: true });
    fireEvent.click(savedApprover);
    expect(savedApprover.getAttribute('aria-selected')).toBe('false');
    expect((screen.getByRole('group', { name: '¿Cuántas aprobaciones se requieren?' }) as HTMLFieldSetElement).disabled).toBe(true);
  });
});
