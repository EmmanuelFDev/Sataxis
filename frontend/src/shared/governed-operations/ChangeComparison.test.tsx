// @vitest-environment jsdom

import { cleanup, render, screen, within } from '@testing-library/react';
import { afterEach, expect, it } from 'vitest';
import { ChangeComparison } from './ChangeComparison';

afterEach(cleanup);

it('muestra el alcance solicitado como valores sin afirmar que antes no había Cuentas', () => {
  render(<ChangeComparison context={{ isRequestedScope: true, changes: [
    { field:'Cuentas',before:'Ninguno',after:'ana_ad\nana_sql' },
  ] }} />);
  expect(screen.getByRole('region',{name:'Alcance solicitado'})).toBeTruthy();
  expect(screen.queryByText('Ninguno')).toBeNull();
  expect(screen.getAllByRole('columnheader').map(header=>header.textContent?.trim())).toEqual(['Campo','Valor']);
});

it('muestra sólo Campo y Valor en un alta y conserva cero y falso', () => {
  render(<ChangeComparison sortByField context={{
    changePresentation: 'Values',
    changes: [
      { field: 'Principal', before: 'Valor anterior', after: 'No', afterHasValue: true },
      { field: 'Asignación (%)', before: 'Sin valor', after: '0', afterHasValue: true },
      { field: 'Vigencia hasta', before: 'Sin valor', after: 'Sin valor', afterHasValue: false },
    ],
  }} />);

  expect(screen.getAllByRole('columnheader').map(header => header.textContent?.trim())).toEqual(['Campo', 'Valor']);
  expect(screen.getByText('No')).toBeTruthy();
  expect(screen.getByText('0')).toBeTruthy();
  expect(screen.queryByText('Valor anterior')).toBeNull();
  expect(screen.queryByText('Vigencia hasta')).toBeNull();
});

it('presenta el alta anidada en Campo y Valor junto a la comparación de la edición', () => {
  render(<ChangeComparison context={{
    changePresentation: 'Comparison',
    changes: [
      { field: 'Permiso Consultar · Descripción', before: 'Actual', after: 'Propuesta' },
      { field: 'Permiso Exportar · Nombre', before: '', after: 'Exportar', isNewValue: true },
    ],
  }} />);
  const comparison = screen.getByRole('columnheader', { name: 'Antes' }).closest('.governed-change-grid')!;
  const values = screen.getByRole('columnheader', { name: 'Valor' }).closest('.governed-change-grid')!;
  expect(within(comparison as HTMLElement).getByText('Actual')).toBeTruthy();
  expect(within(values as HTMLElement).getByText('Exportar', { exact: true })).toBeTruthy();
  expect(within(values as HTMLElement).getAllByRole('columnheader')).toHaveLength(2);
});

it('muestra todos los campos en una única tabla desplazable sin paginación', () => {
  render(<ChangeComparison context={{
    changePresentation: 'Values',
    changes: Array.from({ length: 40 }, (_, index) => ({
      field: `Campo ${index + 1}`,
      before: '',
      after: `Valor ${index + 1}`,
      isNewValue: true,
      afterHasValue: true,
    })),
  }} />);

  expect(screen.getByText('Campo 40')).toBeTruthy();
  expect(screen.getByText('Valor 40')).toBeTruthy();
  expect(screen.queryByText('Filas por página:')).toBeNull();
  expect(document.querySelector('.governed-change-grid-scroll')).toBeTruthy();
});
