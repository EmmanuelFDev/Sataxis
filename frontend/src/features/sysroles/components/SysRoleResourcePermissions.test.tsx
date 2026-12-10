// @vitest-environment jsdom
import { useState } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { SysRoleResourcePermissions } from './SysRoleResourcePermissions';

vi.mock('../api/sysRolesRepository', () => ({
  getResourcePermissionOptions: vi.fn(async () => [
    { key: 'OrganizationUnit.Read', resource: 'Unidad organizativa', action: 'Consultar' },
    { key: 'Person.Read', resource: 'Identidad', action: 'Consultar' },
    { key: 'SysRole.Create', resource: 'Rol de acceso del Sistema', action: 'Crear', requiredForRecovery: true },
    { key: 'Person.AssignOrganizationalPosition', resource: 'Identidades', action: 'Asignar posición' },
  ]),
}));

beforeEach(() => {
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: vi.fn() });
});
afterEach(cleanup);

function Editor({ readOnly = false }: { readOnly?: boolean }) {
  const [keys, setKeys] = useState(['OrganizationUnit.Read']);
  return <SysRoleResourcePermissions selectedKeys={keys} readOnly={readOnly} onChange={setKeys} />;
}

describe('editor de permisos del rol', () => {
  it('muestra vista compacta por defecto, permite expandir y filtra conservando selecciones ocultas', async () => {
    const queryClient = new QueryClient();
    render(<QueryClientProvider client={queryClient}><Editor /></QueryClientProvider>);

    const list = screen.getByRole('region', { name: 'Lista de permisos por recurso' });
    expect(list.classList.contains('overflow-y-auto')).toBe(true);
    expect(list.classList.contains('min-h-0')).toBe(true);
    expect(list.tabIndex).toBe(0);

    // Vista compacta por defecto con selector estilo Menú
    expect(await screen.findByRole('button', { name: 'Permisos de Unidad organizativa: Gestión completa' })).toBeTruthy();

    // Expandir vista completa desde el selector Vista: oculta los selectores de fila y muestra los checkboxes
    fireEvent.click(screen.getByRole('combobox', { name: 'Vista' }));
    fireEvent.click(await screen.findByRole('option', { name: 'Expandida' }));
    expect(screen.queryByRole('button', { name: /Permisos de Unidad organizativa:/ })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Ocultar permisos de Unidad organizativa' })).toBeNull();
    expect(await screen.findByRole('checkbox', { name: 'Unidad organizativa · Consultar' })).toHaveProperty('checked', true);

    fireEvent.change(screen.getByLabelText('Buscar'), { target: { value: 'identidad posicion' } });
    await waitFor(() => expect(screen.queryByRole('checkbox', { name: 'Unidad organizativa · Consultar' })).toBeNull());
    fireEvent.click(screen.getByRole('checkbox', { name: 'Identidad · Asignar posición' }));

    fireEvent.click(screen.getByRole('button', { name: 'Limpiar búsqueda' }));
    expect(screen.getByLabelText('Buscar')).toHaveProperty('value', '');
    expect(document.activeElement).toBe(screen.getByLabelText('Buscar'));
    await screen.findByRole('checkbox', { name: 'Unidad organizativa · Consultar' });

    fireEvent.click(screen.getByRole('combobox', { name: 'Mostrar' }));
    fireEvent.click(await screen.findByRole('option', { name: 'Seleccionados' }));
    expect(screen.getByRole('checkbox', { name: 'Unidad organizativa · Consultar' })).toHaveProperty('checked', true);
    expect(screen.getByRole('checkbox', { name: 'Identidad · Asignar posición' })).toHaveProperty('checked', true);
    expect(screen.queryByRole('checkbox', { name: 'Identidad · Consultar' })).toBeNull();
  });

  it('conserva visible y tildado un permiso protegido que el usuario no puede quitar', async () => {
    const onChange = vi.fn();
    render(<QueryClientProvider client={new QueryClient()}>
      <SysRoleResourcePermissions selectedKeys={['SysRole.Create']} readOnly={false} protectRecovery onChange={onChange} />
    </QueryClientProvider>);

    fireEvent.click(await screen.findByRole('button', { name: 'Ver permisos de Rol de acceso del Sistema' }));
    const permission = await screen.findByRole('checkbox', { name: 'Rol de acceso del Sistema · Crear' });
    expect(permission).toHaveProperty('checked', true);
    expect(permission.matches(':disabled')).toBe(true);
    fireEvent.click(permission);
    expect(onChange).not.toHaveBeenCalled();
  });

  it('permite buscar y expandir en modo consulta sin habilitar cambios de permisos', async () => {
    const queryClient = new QueryClient();
    render(<QueryClientProvider client={queryClient}><Editor readOnly /></QueryClientProvider>);

    fireEvent.click(await screen.findByRole('button', { name: 'Ver permisos de Unidad organizativa' }));
    expect((await screen.findByRole('checkbox', { name: 'Unidad organizativa · Consultar' })).matches(':disabled')).toBe(true);
    expect(screen.getByLabelText('Buscar')).toHaveProperty('disabled', false);
  });
});
