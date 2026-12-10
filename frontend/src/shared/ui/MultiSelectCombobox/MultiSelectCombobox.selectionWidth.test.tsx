// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { MultiSelectCombobox } from './MultiSelectCombobox';

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const options = [
  'Modificar el identificador externo del Conector', 'Activar', 'Desactivar', 'Eliminar', 'Crear', 'Asignar acceso',
].map((label, value) => ({ label, value }));
const selection = options.map(option => option.value);

it('reserva lugar para el contador y vuelve a calcular cuántos nombres completos entran', () => {
  let available = 550;
  let resize: () => void = () => {};
  vi.stubGlobal('ResizeObserver', class {
    constructor(callback: ResizeObserverCallback) { resize = () => callback([], this); }
    observe() {}
    unobserve() {}
    disconnect() {}
  });
  const widths = [200, 90, 100, 85, 110, 100];
  vi.spyOn(Element.prototype, 'getBoundingClientRect').mockImplementation(function (this: Element) {
    if (this.querySelector(':scope > .invisible[aria-hidden="true"]')) return new DOMRect(0, 0, available, 20);
    if (this.parentElement?.matches('.invisible[aria-hidden="true"]')) {
      const index = Array.from(this.parentElement.children).indexOf(this);
      return new DOMRect(0, 0, widths[index] ?? 47, 20);
    }
    return new DOMRect();
  });
  const change = vi.fn();
  const { rerender } = render(<MultiSelectCombobox title="Operaciones" options={options} value={selection} onChange={change} maxVisibleTags="auto" />);
  const trigger = within(screen.getByRole('combobox', { name: 'Operaciones' }));
  const removable = () => trigger.getAllByRole('button', { name: /^Eliminar / }).map(button => button.getAttribute('aria-label'));
  const displayedCounter = (text: string) => trigger.queryAllByText(text).filter(element => !element.closest('[aria-hidden]'));

  expect(removable()).toEqual(options.slice(0, 4).map(({ label }) => `Eliminar ${label}`));
  expect(displayedCounter('+2 más')).toHaveLength(1);
  fireEvent.click(trigger.getByRole('button', { name: `Eliminar ${options[0].label}` }));
  expect(change).toHaveBeenCalledWith(selection.slice(1));

  rerender(<MultiSelectCombobox title="Operaciones" options={options} value={selection.slice(1)} onChange={change} maxVisibleTags="auto" />);
  available = 130;
  act(() => resize());
  expect(removable()).toEqual([`Eliminar ${options[1].label}`]);
  expect(displayedCounter('+4 más')).toHaveLength(1);

  available = 350;
  act(() => resize());
  expect(removable()).toHaveLength(2);
  expect(displayedCounter('+3 más')).toHaveLength(1);

  available = 760;
  act(() => resize());
  expect(removable()).toHaveLength(5);
  expect(displayedCounter('+3 más')).toHaveLength(0);
});

it('conserva el límite fijo en los selectores que no piden ajuste al ancho', () => {
  render(<MultiSelectCombobox title="Opciones" options={options} value={selection} />);
  const trigger = within(screen.getByRole('combobox', { name: 'Opciones' }));
  expect(trigger.getAllByRole('button', { name: /^Eliminar / })).toHaveLength(2);
  expect(trigger.getByText('+4 más')).toBeTruthy();
});

it('reserva el ancho de las acciones mientras el selector está deshabilitado', () => {
  const { rerender } = render(<MultiSelectCombobox
    title="Operaciones"
    options={options}
    value={selection}
    maxVisibleTags="auto"
  />);
  const trigger = screen.getByRole('combobox', { name: 'Operaciones' });

  expect(within(trigger).getAllByRole('button', { name: /^Eliminar / })).toHaveLength(4);
  expect(trigger.querySelectorAll('[data-selection-remove-spacer]')).toHaveLength(0);
  expect(trigger.querySelector('[data-clear-selection-spacer]')).toBeNull();

  rerender(<MultiSelectCombobox
    title="Operaciones"
    options={options}
    value={selection}
    maxVisibleTags="auto"
    disabled
  />);

  expect(within(trigger).queryAllByRole('button', { name: /^Eliminar / })).toHaveLength(0);
  const visibleSpacers = Array.from(trigger.querySelectorAll('[data-selection-remove-spacer]'))
    .filter(element => !element.closest('div[aria-hidden="true"]'));
  expect(visibleSpacers).toHaveLength(4);
  expect(trigger.querySelector('[data-clear-selection-spacer]')).toBeTruthy();
});

it('permite mostrar sólo las opciones seleccionadas y volver al catálogo completo', () => {
  render(<MultiSelectCombobox
    title="Operaciones"
    options={options}
    value={[options[1].value, options[4].value]}
    showSelectedOnly
  />);
  fireEvent.click(screen.getByRole('combobox', { name: 'Operaciones' }));
  fireEvent.click(screen.getByRole('button', { name: 'Ver seleccionadas' }));

  const listbox = within(screen.getByRole('listbox'));
  expect(screen.getByRole('checkbox', { name: 'Deseleccionar todo' })).toBeTruthy();
  expect(listbox.getAllByRole('option')).toHaveLength(2);
  expect(listbox.getByRole('option', { name: /Activar/ })).toBeTruthy();
  expect(listbox.getByRole('option', { name: /Crear/ })).toBeTruthy();

  fireEvent.click(screen.getByRole('button', { name: 'Ver todo' }));
  expect(listbox.getAllByRole('option')).toHaveLength(options.length);
});
