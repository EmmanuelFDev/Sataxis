// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { TableFilters } from './TableFilters';

describe('TableFilters', () => {
  afterEach(cleanup);

  it('restaura el emptyValue al limpiar un filtro de selección única', async () => {
    const onValueChange = vi.fn();
    const { container } = render(<TableFilters filters={[{
      kind: 'single-select',
      id: 'connector',
      label: 'Conector',
      value: 'connector-public-id',
      emptyValue: 'all',
      options: [
        { value: 'all', label: 'Todos los conectores' },
        { value: 'connector-public-id', label: 'Conector LDAP' },
      ],
      isLoading: true,
      onValueChange,
    }]} />);

    const clearButton = screen.getByTitle('Limpiar selección');
    expect(clearButton.className).toContain('!size-4');
    expect(container.querySelector('.lucide-chevron-down')).not.toBeNull();
    expect(container.querySelector('.lucide-loader-circle')).toBeNull();
    expect(clearButton.parentElement?.lastElementChild).toBe(clearButton);
    await userEvent.setup().click(clearButton);

    expect(onValueChange).toHaveBeenCalledWith('all');
  });

  it('abre el datepicker de Personalizado como submenú lateral al hacer hover', async () => {
    const onValueChange = vi.fn();
    render(<TableFilters label="Filtrar" filters={[{
      kind: 'date-range',
      id: 'report-period',
      label: 'Período',
      value: { from: '', to: '' },
      presets: [
        { id: 'today', label: 'Hoy', value: { from: '2026-11-04', to: '2026-11-04' } },
        { id: 'last-7-days', label: 'Últimos 7 días', value: { from: '2026-10-29', to: '2026-11-04' } },
      ],
      customLabel: 'Personalizado',
      onValueChange,
    }]} />);
    const user = userEvent.setup();

    await user.click(screen.getByRole('button', { name: 'Filtrar' }));
    await user.hover(await screen.findByRole('menuitem', { name: 'Período' }));
    fireEvent.keyDown(await screen.findByRole('menuitem', { name: 'Hoy' }), { key: 'Enter' });
    expect(onValueChange).toHaveBeenCalledWith({ from: '2026-11-04', to: '2026-11-04' });

    await user.click(screen.getByRole('button', { name: 'Filtrar' }));
    await user.hover(await screen.findByRole('menuitem', { name: /Período/ }));
    fireEvent.pointerMove(await screen.findByRole('menuitem', { name: 'Personalizado' }), {
      pointerType: 'mouse',
    });
    expect(await screen.findByRole('button', { name: 'Aplicar' })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Cancelar' })).toBeTruthy();
    expect(onValueChange).toHaveBeenCalledTimes(1);
  });

  it('explica el efecto de las opciones de presentación del reporte', async () => {
    render(<TableFilters label="Filtrar" filters={[
      {
        kind: 'single-select',
        id: 'report-view',
        label: 'Vista del reporte',
        group: 'configuration',
        value: '',
        emptyValue: '',
        options: [
          {
            value: 'decisions',
            label: 'Decisiones por política y nivel',
            description: 'Una fila por cada nivel de aprobación.',
          },
          {
            value: 'requests',
            label: 'Solicitudes consolidadas',
            description: 'Una fila por cada ciclo de aprobación.',
          },
        ],
        onValueChange: vi.fn(),
      },
      {
        kind: 'single-select',
        id: 'status',
        label: 'Estado',
        value: '',
        emptyValue: '',
        options: [{ value: 'approved', label: 'Aprobada' }],
        onValueChange: vi.fn(),
      },
    ]} />);
    const user = userEvent.setup();

    await user.click(screen.getByRole('button', { name: 'Filtrar' }));
    expect(screen.queryByText('Filtros de datos')).toBeNull();
    await user.hover(screen.getByText('Vista del reporte'));

    expect(await screen.findByText('Una fila por cada nivel de aprobación.')).toBeTruthy();
    expect(screen.getByText('Una fila por cada ciclo de aprobación.')).toBeTruthy();
  });

  it('agrupa una selección múltiple con subtítulos alineados y conserva varias opciones', async () => {
    const onValuesChange = vi.fn();
    function Harness() {
      const [values, setValues] = useState(['Create']);
      return <TableFilters filters={[{
        kind: 'multi-select',
        id: 'action',
        label: 'Acción',
        values,
        buscador: true,
        options: [
          { value: 'Create', label: 'Alta de registro', group: 'Gestión de registros' },
          { value: 'Update', label: 'Modificación de registro', group: 'Gestión de registros' },
          { value: 'Link', label: 'Vinculación aplicada', group: 'Relaciones y asignaciones' },
        ],
        onValuesChange: nextValues => {
          onValuesChange(nextValues);
          setValues([...nextValues]);
        },
      }]} />;
    }

    const user = userEvent.setup();
    render(<Harness />);
    await user.click(screen.getByRole('button', { name: /Editar filtro Acción/ }));

    const group = await screen.findByText('Gestión de registros');
    expect(group.className).toContain('px-2.5');
    expect(group.className).not.toContain('uppercase');
    expect(screen.getByText('Relaciones y asignaciones')).toBeTruthy();

    await user.click(screen.getByRole('menuitemcheckbox', { name: 'Modificación de registro' }));
    expect(onValuesChange).toHaveBeenLastCalledWith(['Create', 'Update']);
  });

  it('organiza los filtros adicionales en secciones sin perder su búsqueda', async () => {
    const user = userEvent.setup();
    render(<TableFilters filters={[
      {
        kind: 'single-select',
        id: 'entity',
        label: 'Entidad',
        group: 'additional',
        section: 'Contexto del evento',
        value: '',
        emptyValue: '',
        options: [{ value: 'Person', label: 'Identidad' }],
        onValueChange: vi.fn(),
      },
      {
        kind: 'text',
        id: 'actor',
        label: 'Ejecutado por',
        group: 'additional',
        section: 'Actores',
        value: '',
        onValueChange: vi.fn(),
      },
    ]} />);

    await user.click(screen.getByRole('button', { name: 'Filtros avanzados' }));
    await user.hover(screen.getByRole('menuitem', { name: 'Filtros adicionales' }));

    expect(await screen.findByRole('group', { name: 'Contexto del evento' })).toBeTruthy();
    expect(screen.getByRole('group', { name: 'Actores' })).toBeTruthy();
    expect(screen.getByText('Entidad')).toBeTruthy();
    expect(screen.getByText('Ejecutado por')).toBeTruthy();
  });

  it('cierra el selector anidado cuando se desplaza la lista de filtros adicionales', async () => {
    const onOpenChange = vi.fn();
    const user = userEvent.setup();
    render(<TableFilters filters={[
      {
        kind: 'single-select',
        id: 'entity',
        label: 'Entidad',
        group: 'additional',
        section: 'Contexto del evento',
        value: '',
        emptyValue: '',
        options: [{ value: 'Person', label: 'Identidad' }],
        onValueChange: vi.fn(),
        onOpenChange,
      },
    ]} />);

    await user.click(screen.getByRole('button', { name: 'Filtros avanzados' }));
    await user.hover(screen.getByRole('menuitem', { name: 'Filtros adicionales' }));
    const group = await screen.findByRole('group', { name: 'Contexto del evento' });
    fireEvent.pointerMove(screen.getByRole('menuitem', { name: 'Entidad' }), { pointerType: 'mouse' });
    expect(await screen.findByRole('menuitemradio', { name: 'Identidad' })).toBeTruthy();

    fireEvent.scroll(group.parentElement as HTMLElement);

    await waitFor(() => expect(screen.queryByRole('menuitemradio', { name: 'Identidad' })).toBeNull());
    expect(onOpenChange).toHaveBeenLastCalledWith(false);
    expect(screen.getByRole('menuitem', { name: 'Filtros adicionales' })).toBeTruthy();
  });
});
