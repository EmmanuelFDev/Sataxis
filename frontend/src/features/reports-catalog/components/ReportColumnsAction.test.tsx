// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ReportColumnsAction } from './ReportColumnsAction';
import type { ReportColumn } from '../reportsCatalogTypes';

const mockColumns: ReportColumn[] = [
  { key: 'col1', label: 'Columna 1', required: true },
  { key: 'col2', label: 'Columna 2' },
  { key: 'col3', label: 'Columna 3' },
  { key: 'col4', label: 'Columna 4' },
];

const defaultCols = ['col1', 'col2', 'col3'];

describe('ReportColumnsAction', () => {
  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
  });

  it('renders trigger button and opens popover', () => {
    render(
      <ReportColumnsAction
        columns={mockColumns}
        selectedColumns={['col1', 'col2', 'col3']}
        defaultColumns={defaultCols}
        onToggleColumn={vi.fn()}
        onApply={vi.fn()}
      />
    );

    const trigger = screen.getByRole('button', { name: /columnas/i });
    expect(trigger).toBeDefined();

    fireEvent.click(trigger);
    expect(screen.getByText('Columnas del reporte')).toBeDefined();
    expect(screen.getByText('3 de 4 columnas')).toBeDefined();
  });

  it('shows Restablecer button disabled when selection matches defaults', () => {
    render(
      <ReportColumnsAction
        columns={mockColumns}
        selectedColumns={['col1', 'col2', 'col3']}
        defaultColumns={defaultCols}
        onToggleColumn={vi.fn()}
        onApply={vi.fn()}
      />
    );

    fireEvent.click(screen.getByRole('button', { name: /columnas/i }));

    const resetButton = screen.getByRole('button', { name: /restablecer/i });
    expect(resetButton).toBeDefined();
    expect(resetButton.hasAttribute('disabled')).toBe(true);
  });

  it('enables Restablecer button when selection deviates from defaults and restores checkboxes without applying immediately', () => {
    const onApply = vi.fn();
    render(
      <ReportColumnsAction
        columns={mockColumns}
        selectedColumns={['col1', 'col2']} // col3 was unchecked
        defaultColumns={defaultCols}
        onToggleColumn={vi.fn()}
        onApply={onApply}
      />
    );

    fireEvent.click(screen.getByRole('button', { name: /columnas/i }));

    const resetButton = screen.getByRole('button', { name: /restablecer/i });
    expect(resetButton.hasAttribute('disabled')).toBe(false);

    fireEvent.click(resetButton);
    // Debe restaurar la seleccion borrador sin haber llamado a onApply
    expect(onApply).not.toHaveBeenCalled();
    // Ahora el boton de restablecer vuelve a quedar deshabilitado porque el borrador ya coincide con defaults
    expect(resetButton.hasAttribute('disabled')).toBe(true);
  });

  it('applies selection and calls onApply', async () => {
    const onApply = vi.fn();
    render(
      <ReportColumnsAction
        columns={mockColumns}
        selectedColumns={['col1', 'col2', 'col3']}
        defaultColumns={defaultCols}
        onToggleColumn={vi.fn()}
        onApply={onApply}
      />
    );

    fireEvent.click(screen.getByRole('button', { name: /columnas/i }));

    const applyButton = screen.getByRole('button', { name: /aplicar/i });
    fireEvent.click(applyButton);
    expect(onApply).toHaveBeenCalledTimes(1);
  });

  it('renders required columns with obligatoria badge without extra description line', () => {
    render(
      <ReportColumnsAction
        columns={mockColumns}
        selectedColumns={['col1', 'col2']}
        defaultColumns={defaultCols}
        onToggleColumn={vi.fn()}
        onApply={vi.fn()}
      />
    );

    fireEvent.click(screen.getByRole('button', { name: /columnas/i }));

    expect(screen.getByText('(obligatoria)')).toBeDefined();
    expect(screen.queryByText('Campo obligatorio')).toBeNull();
  });

  it('no muestra buscador cuando hay pocas columnas (< 7)', () => {
    render(
      <ReportColumnsAction
        columns={mockColumns}
        selectedColumns={['col1', 'col2']}
        defaultColumns={defaultCols}
        onApply={vi.fn()}
      />
    );

    fireEvent.click(screen.getByRole('button', { name: /columnas/i }));
    expect(screen.queryByPlaceholderText('Buscar columna...')).toBeNull();
  });

  it('muestra buscador minimalista cuando hay muchas columnas (>= 7) y filtra los elementos', () => {
    const manyColumns: ReportColumn[] = [
      { key: 'col1', label: 'Fecha de solicitud' },
      { key: 'col2', label: 'Acción solicitada' },
      { key: 'col3', label: 'Solicitante' },
      { key: 'col4', label: 'Recurso afectado' },
      { key: 'col5', label: 'Decisión del nivel' },
      { key: 'col6', label: 'Resultado de la solicitud' },
      { key: 'col7', label: 'Código del Recurso' },
      { key: 'col8', label: 'Política' },
    ];

    render(
      <ReportColumnsAction
        columns={manyColumns}
        selectedColumns={['col1', 'col2']}
        defaultColumns={['col1', 'col2']}
        onApply={vi.fn()}
      />
    );

    fireEvent.click(screen.getByRole('button', { name: /columnas/i }));

    const searchInput = screen.getByPlaceholderText('Buscar columna...');
    expect(searchInput).toBeDefined();

    // Filtra por "política"
    fireEvent.change(searchInput, { target: { value: 'política' } });
    expect(screen.getByText('Política')).toBeDefined();
    expect(screen.queryByText('Fecha de solicitud')).toBeNull();

    // Limpia la búsqueda
    const clearButton = screen.getByRole('button', { name: 'Limpiar búsqueda' });
    fireEvent.click(clearButton);
    expect(screen.getByText('Fecha de solicitud')).toBeDefined();
    expect(screen.getByText('Política')).toBeDefined();
  });
});
