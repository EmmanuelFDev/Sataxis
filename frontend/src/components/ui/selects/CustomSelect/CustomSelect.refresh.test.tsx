// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import CustomSelect from './CustomSelect';

const originalScrollIntoView = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'scrollIntoView');

beforeEach(() => {
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: vi.fn() });
  vi.stubGlobal('ResizeObserver', class {
    observe() { }
    unobserve() { }
    disconnect() { }
  });
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  if (originalScrollIntoView) Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', originalScrollIntoView);
  else Reflect.deleteProperty(HTMLElement.prototype, 'scrollIntoView');
});

it('conserva la etiqueta seleccionada cuando el refresco deja de devolver esa opción', async () => {
  const onChange = vi.fn();
  const view = render(<CustomSelect name="recurso" value="elegido" onChange={onChange}
    options={[{ value: 'elegido', label: 'Recurso elegido' }]} />);
  expect(screen.getByText('Recurso elegido')).toBeTruthy();
  view.rerender(<CustomSelect name="recurso" value="elegido" onChange={onChange} options={[]} />);
  await waitFor(() => expect(screen.getByText('Recurso elegido')).toBeTruthy());
  expect(onChange).not.toHaveBeenCalled();
});

it('la actualización de opciones no vuelve a disparar la apertura del selector', async () => {
  const onOpenChange = vi.fn();
  const view = render(<CustomSelect name="recurso" value="elegido" onChange={vi.fn()} onOpenChange={onOpenChange}
    options={[{ value: 'elegido', label: 'Recurso elegido' }]} />);
  fireEvent.click(screen.getByRole('combobox'));
  await waitFor(() => expect(onOpenChange).toHaveBeenCalledWith(true));
  view.rerender(<CustomSelect name="recurso" value="elegido" onChange={vi.fn()} onOpenChange={onOpenChange}
    options={[{ value: 'elegido', label: 'Recurso elegido' }, { value: 'nuevo', label: 'Nuevo' }]} />);
  expect(onOpenChange.mock.calls.filter(call => call[0] === true)).toHaveLength(1);
});

it('conserva el orden de hooks al completar la carga inicial', () => {
  const view = render(<CustomSelect name="recurso" value="elegido" onChange={vi.fn()} options={[]} isLoading />);
  view.rerender(<CustomSelect name="recurso" value="elegido" onChange={vi.fn()}
    options={[{ value: 'elegido', label: 'Recurso elegido' }]} />);
  expect(screen.getByText('Recurso elegido')).toBeTruthy();
});
