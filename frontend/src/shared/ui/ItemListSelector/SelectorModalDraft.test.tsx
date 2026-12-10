// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach,beforeEach,expect,it,vi } from 'vitest';
import { ListSelectorModal } from './ListSelectorModal';
import { ListDualSelectorModal } from './ListDualSelectorModal';
import { ListSelector } from './ListSelector';
import { ListDualSelector } from './ListDualSelector';
import { useState } from 'react';

const items=[{id:'uno',name:'Elemento uno'},{id:'dos',name:'Elemento dos'},{id:'tres',name:'Elemento tres'}];
beforeEach(() => {
  vi.stubGlobal('ResizeObserver',class {observe() {} unobserve() {} disconnect() {}});
  vi.stubGlobal('matchMedia',vi.fn(() => ({matches:false,addEventListener() {},removeEventListener() {}})));
});
afterEach(() => {cleanup();vi.unstubAllGlobals();});

it('conserva la selección provisional del modal simple al cargar otra página o refrescar', async () => {
  const save=vi.fn();
  const {rerender}=render(<ListSelectorModal title="Elegir" isOpen items={items.slice(0,2)} initialSelectedIds={['uno']} onSave={save} />);
  fireEvent.click(await screen.findByText('Elemento dos'));
  rerender(<ListSelectorModal title="Elegir" isOpen items={items} initialSelectedIds={['uno']} onSave={save} />);
  expect(save).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button',{name:'Guardar Cambios'}));
  expect(save).toHaveBeenCalledWith(['uno','dos']);
});

it('descarta la selección provisional al cancelar y toma el estado confirmado al reabrir', async () => {
  const save=vi.fn();
  const {rerender}=render(<ListSelectorModal title="Elegir" isOpen items={items} initialSelectedIds={['uno']} onSave={save} />);
  fireEvent.click(await screen.findByText('Elemento dos'));
  rerender(<ListSelectorModal title="Elegir" isOpen={false} items={items} initialSelectedIds={['uno']} onSave={save} />);
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  rerender(<ListSelectorModal title="Elegir" isOpen items={items} initialSelectedIds={['uno']} onSave={save} />);
  fireEvent.click(await screen.findByRole('button',{name:'Guardar Cambios'}));
  expect(save).toHaveBeenCalledWith(['uno']);
});

it('conserva las transferencias provisionales del modal dual al cambiar las opciones', async () => {
  const save=vi.fn();
  const {rerender}=render(<ListDualSelectorModal title="Elegir" isOpen transferMode="immediate" items={items.slice(0,2)} initialSelectedIds={['uno']} onSave={save} />);
  fireEvent.click(await screen.findByText('Elemento dos'));
  rerender(<ListDualSelectorModal title="Elegir" isOpen transferMode="immediate" items={items} initialSelectedIds={['uno']} onSave={save} />);
  fireEvent.click(screen.getByRole('button',{name:'Guardar Cambios'}));
  expect(save).toHaveBeenCalledWith(expect.arrayContaining(['uno','dos']));
});

it.each(['simple', 'dual'] as const)('mantiene la selección provisional al pulsar dentro y soltar fuera (%s)', async kind => {
  const save = vi.fn();
  const close = vi.fn();
  const props = { title: 'Elegir', isOpen: true, items, initialSelectedIds: ['uno'], onSave: save, onOpenChange: close };
  render(kind === 'simple' ? <ListSelectorModal {...props} /> : <ListDualSelectorModal {...props} transferMode="immediate" />);
  const user = userEvent.setup();
  const item = await screen.findByText('Elemento dos');
  await user.click(item);
  const backdrop = screen.getByRole('dialog', { name: 'Elegir' }).parentElement;
  if (!backdrop) throw new Error('No se encontró el fondo del selector.');
  await user.pointer([{ target: item, keys: '[MouseLeft>]' }, { target: backdrop, keys: '[/MouseLeft]' }]);
  expect(close).not.toHaveBeenCalled();
  await user.click(screen.getByRole('button', { name: 'Guardar Cambios' }));
  expect(save).toHaveBeenCalledWith(['uno', 'dos']);
});

it('permite continuar un listado simple vacío que todavía tiene páginas', () => {
  const next=vi.fn();
  const {container}=render(<ListSelector items={[]} selectedIds={[]} onSelectionChange={() => {}} hasNextPage fetchNextPage={next} />);
  const viewport=container.querySelector('.overflow-y-auto');
  if(!viewport)throw new Error('No se encontró el panel desplazable del selector.');
  fireEvent.wheel(viewport,{deltaY:100});
  expect(next).toHaveBeenCalledTimes(1);
});

it('permite continuar un listado dual cuando toda la página ya está agregada', () => {
  const next=vi.fn();
  render(<ListDualSelector items={items} selectedIds={items.map(item=>item.id)} onSelectionChange={() => {}} hasNextPage fetchNextPage={next} />);
  const empty=screen.getByText('Sin elementos disponibles').parentElement;
  if(!empty)throw new Error('No se encontró el panel de disponibles.');
  fireEvent.wheel(empty,{deltaY:100});
  expect(next).toHaveBeenCalledTimes(1);
});

it('oculta la baja de un vínculo existente y permite deshacer un alta del borrador', async () => {
  function AddOnlySelector() {
    const [selectedIds, setSelectedIds] = useState(['uno']);
    return <ListDualSelector items={items} selectedIds={selectedIds} onSelectionChange={setSelectedIds}
      transferPermissions={{ add: () => true, remove: id => id !== 'uno' }} />;
  }
  render(<AddOnlySelector />);

  expect(screen.queryByRole('button', { name: /Quitar seleccionados/ })).toBeNull();
  fireEvent.click(await screen.findByText('Elemento dos'));
  fireEvent.click(screen.getByRole('button', { name: /Agregar seleccionados/ }));
  fireEvent.click(await screen.findByText('Elemento uno'));
  expect(screen.getByRole('button', { name: /Quitar seleccionados/ }).hasAttribute('disabled')).toBe(true);
  fireEvent.click(screen.getByText('Elemento dos'));
  fireEvent.click(screen.getByRole('button', { name: /Quitar seleccionados/ }));
  expect(screen.queryByRole('button', { name: /Quitar seleccionados/ })).toBeNull();
});
