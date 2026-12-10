// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterAll, afterEach, beforeAll, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { api } from '@/services/api';
import { ExclusionEditor } from './ExclusionEditor';
import { endpoint, type Preview, type Selection } from './exclusions';

const data: Preview = {
  version: 'v1', grants: 0, revokes: 0, retained: 1, effectiveAt: '2026-12-05T12:00:00Z', scheduled: false,
  options: Array.from({ length: 10 }, (_, i) => ({
    kind: 'TechnicalRole', id: String(i), code: 'R' + i, name: 'Créditos ' + i, available: true,
    selected: false, application: i < 2 ? 'Banca' : 'Caja', sources: [i % 2 ? 'Squad Norte' : 'Squad Norte › Operador'], otherSources: ['Posición X'],
  })),
};

// JSDOM no implementa las APIs que usa el select canónico de Radix.
const browserMethods = {
  hasPointerCapture: () => false,
  setPointerCapture: () => {},
  releasePointerCapture: () => {},
  scrollIntoView: () => {},
};
const originalDescriptors = Object.fromEntries(Object.keys(browserMethods)
  .map(name => [name, Object.getOwnPropertyDescriptor(HTMLElement.prototype, name)]));
beforeAll(() => {
  for (const [name, value] of Object.entries(browserMethods)) {
    Object.defineProperty(HTMLElement.prototype, name, { configurable: true, value });
  }
});
afterAll(() => {
  for (const [name, descriptor] of Object.entries(originalDescriptors)) {
    if (descriptor) Object.defineProperty(HTMLElement.prototype, name, descriptor);
    else Reflect.deleteProperty(HTMLElement.prototype, name);
  }
});
function open(origin = 'Squad', readOnly = false, canManage = true) {
  const close = vi.fn();
  const post = vi.spyOn(api, 'post').mockImplementation(async (path, body) => {
    if (path === endpoint) return { saved: true };
    const { selection } = body as { selection?: Selection };
    return selection?.targets.some(t => t.id === '8') ? { ...data, warning: 'Se requiere excluir el rol completo de Caja.' } : data;
  });
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <SataxisDialogHost />
    <ExclusionEditor canManage={canManage} editor={{ readOnly, context: { origin, personId: 'person', assignmentId: 'assignment' }, title: 'Norte / Analista' }}
      onClose={close} />
  </QueryClientProvider>);
  return { post, close };
}
afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it('omite la vista previa y Guardar cuando falta la concesión de exclusiones', () => {
  const { post } = open('Squad', true, false);
  expect(screen.getByText('Ya no tenés permiso para administrar exclusiones de acceso.')).toBeTruthy();
  expect(screen.queryByRole('button', { name: 'Guardar' })).toBeNull();
  expect(post).not.toHaveBeenCalled();
});

it('filtra sin acentos y conserva la selección Agile al desplazarse y guardar con motivo', async () => {
  const user = userEvent.setup();
  const { post, close } = open();
  const input = await screen.findByRole('textbox');
  expect(screen.queryByText(/Roles laborales/)).toBeNull();
  fireEvent.change(input, { target: { value: 'CREDITOS 1' } });
  expect(screen.getAllByRole('option')).toHaveLength(1);
  await user.click(screen.getByRole('option'));
  await screen.findByText('Se conserva');
  expect((screen.getByRole('button', { name: 'Guardar' }) as HTMLButtonElement).disabled).toBe(false);
  fireEvent.change(input, { target: { value: '' } });
  await user.click(screen.getByRole('option', { name: /Créditos 9/ }));
  const reason = await screen.findByLabelText('Motivo de las exclusiones');
  fireEvent.change(reason, { target: { value: 'Separar tareas' } });
  await user.click(screen.getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(close).toHaveBeenCalledTimes(1));
  expect(post).toHaveBeenCalledWith(endpoint, expect.objectContaining({
    selection: { targets: [{ id: '1', kind: 'TechnicalRole' }, { id: '9', kind: 'TechnicalRole' }],
      reason: 'Separar tareas', version: 'v1' },
  }));
});

it('protege las marcas sin motivo en el diálogo real y conserva los cambios al rechazar el descarte', async () => {
  const user = userEvent.setup();
  const { close } = open();
  await user.click((await screen.findAllByRole('option'))[0]);
  await screen.findByLabelText('Motivo de las exclusiones');
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  expect(screen.getAllByRole('button', { name: 'Descartar' })).toHaveLength(1);
  await user.click(screen.getByRole('button', { name: 'Seguir editando' }));
  expect(close).not.toHaveBeenCalled();
  expect(screen.getAllByRole('option')[0].getAttribute('aria-selected')).toBe('true');
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(close).toHaveBeenCalledTimes(1));
});

it('filtra por origen y aplicación y muestra primero lo que se excluye', async () => {
  const user = userEvent.setup();
  open();
  const filter = async (name: string, value: string) => {
    await user.click(screen.getByRole('combobox', { name }));
    await user.click(screen.getByRole('option', { name: value || (name === 'Aplicación' ? 'Todas las aplicaciones' : 'Todos los orígenes') }));
  };
  await screen.findByRole('combobox', { name: 'Aplicación' });
  expect(screen.queryByRole('combobox', { name: 'Estado del acceso' })).toBeNull();
  expect(screen.queryByText(/Los cambios se aplican al guardar|Se conservan si el acceso vuelve/)).toBeNull();
  await filter('Aplicación', 'Caja');
  await filter('Origen del acceso', 'Squad Norte');
  expect(screen.getAllByRole('option')).toHaveLength(4);
  await user.click(screen.getByRole('option', { name: /Créditos 9/ }));
  await screen.findByLabelText('Motivo de las exclusiones');
  expect(screen.getAllByRole('option')[0]).toBe(screen.getByRole('option', { name: /Créditos 9/ }));
  await filter('Aplicación', 'Banca');
  expect(screen.getByRole('option').getAttribute('aria-selected')).toBe('false');
  await filter('Aplicación', '');
  expect(screen.getByRole('option', { name: /Créditos 9/ }).getAttribute('aria-selected')).toBe('true');
});

it('mantiene Guardar habilitado y valida el motivo al intentar guardar', async () => {
  const user = userEvent.setup();
  const { post, close } = open();
  await user.click((await screen.findAllByRole('option'))[0]);
  const reason = await screen.findByLabelText('Motivo de las exclusiones');
  const save = screen.getByRole<HTMLButtonElement>('button', { name: 'Guardar' });
  expect(save.disabled).toBe(false);
  await user.click(save);
  expect(await screen.findByText('Ingresá el motivo para guardar las exclusiones.')).toBeTruthy();
  await waitFor(() => expect(document.activeElement).toBe(reason));
  await user.type(reason, 'S');
  expect(save.disabled).toBe(false);
  await user.type(reason, 'e');
  expect(save.disabled).toBe(false);
  await user.type(reason, 'paración de funciones');
  expect(save.disabled).toBe(false);
  await user.clear(reason);
  await user.type(reason, '   ');
  expect(save.disabled).toBe(false);
  await user.type(reason, 'Otro motivo');
  expect(save.disabled).toBe(false);
  await user.click(save);
  await waitFor(() => expect(close).toHaveBeenCalledOnce());
  expect(post).toHaveBeenCalledWith(endpoint, expect.objectContaining({
    selection: expect.objectContaining({ reason: '   Otro motivo' }),
  }));
});

it('la consulta permite recorrer las categorías sin modificar ni guardar', async () => {
  const { post } = open('Position', true);
  await userEvent.click(await screen.findByRole('tab', { name: /Roles técnicos/ }));
  const rows = await screen.findAllByRole('option');
  expect(rows.every(row => row.getAttribute('aria-disabled') === 'true')).toBe(true);
  expect(screen.queryByRole('button', { name: 'Guardar' })).toBeNull();
  expect(post.mock.calls.every(([path]) => path.endsWith('/preview'))).toBe(true);
});

it('volver a la selección original deja el editor limpio', async () => {
  const user = userEvent.setup();
  const { close } = open();
  await user.click((await screen.findAllByRole('option'))[0]);
  await screen.findByLabelText('Motivo de las exclusiones');
  await user.click(screen.getAllByRole('option')[0]);
  await waitFor(() => expect(screen.queryByLabelText('Motivo de las exclusiones')).toBeNull());
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  expect(close).toHaveBeenCalledTimes(1);
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
});

it('muestra la categoría laboral sólo en Puesto y bloquea el guardado de una selección indivisible', async () => {
  const user = userEvent.setup();
  open('Position');
  await screen.findByText(/Roles laborales/);
  await user.click(screen.getByRole('tab', { name: /Roles técnicos/ }));
  await user.click(screen.getByRole('option', { name: /Créditos 8/ }));
  await screen.findByText(/rol completo de Caja/);
  fireEvent.change(screen.getByLabelText('Motivo de las exclusiones'), { target: { value: 'Prueba' } });
  expect((screen.getByRole('button', { name: 'Guardar' }) as HTMLButtonElement).disabled).toBe(true);
});
