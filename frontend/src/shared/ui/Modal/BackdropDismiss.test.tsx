// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { createPortal } from 'react-dom';
import { createMemoryRouter, Link, RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { PopoverModal } from '@/shared/ui/ItemListSelector/PopoverModal';
import { SplitInlineDetailView } from '@/shared/ui/SplitLayout/SplitInlineDetailView';
import { AdaptiveFormLayout } from './AdaptiveFormLayout';
import { ModalDialog } from './ModalDialog';

type Surface = 'modal' | 'selector' | 'split-modal' | 'split-drawer';
const surfaces: Surface[] = ['modal', 'selector', 'split-modal', 'split-drawer'];
const originalHitTest = Object.getOwnPropertyDescriptor(document,'elementFromPoint');

function Editor({ surface, create = false, saving = false }: { surface: Surface; create?: boolean; saving?: boolean }) {
  const original = create ? '' : 'Nombre original';
  const [name, setName] = useState(original);
  const [assigned, setAssigned] = useState(false);
  const [open, setOpen] = useState(true);
  const [auxiliaryOpen, setAuxiliaryOpen] = useState(false);
  const [nestedOpen, setNestedOpen] = useState(false);
  const guard = useUnsavedChangesGuard(name !== original || assigned, saving, { registerBeforeClose: false });
  const close = () => { void guard.discardThen(() => setOpen(false)); };
  if (!open) return <p>Ficha cerrada</p>;
  const fields = <>
    <label>Nombre<input value={name} onChange={event => setName(event.target.value)} /></label>
    <label>Asignado<input type="checkbox" checked={assigned} onChange={event => setAssigned(event.target.checked)} /></label>
    <button type="button" onClick={close}>Cancelar formulario</button>
    <button type="button" onClick={() => setAuxiliaryOpen(true)}>Abrir auxiliar</button>
    <button type="button" onClick={() => setNestedOpen(true)}>Abrir anidado</button>
    <Link to="/other">Ir a otra pantalla</Link>
    {auxiliaryOpen && createPortal(<button type="button" onClick={() => setName('Valor del auxiliar')}>Elegir desde portal</button>,document.body)}
    {nestedOpen && <ModalDialog open onClose={() => setNestedOpen(false)} ariaLabel="Anidado">
      <div><label>Campo anidado<input /></label></div>
    </ModalDialog>}
  </>;
  if (surface === 'modal') return <ModalDialog open onClose={close} ariaLabel="Ficha">
    <AdaptiveFormLayout title="Entidad" onClose={close}>{fields}</AdaptiveFormLayout>
  </ModalDialog>;
  if (surface === 'selector') return <PopoverModal isOpen title="Ficha" onOpenChange={value => { if (!value) close(); }}>
    {fields}
  </PopoverModal>;
  return <SplitInlineDetailView selected={{id:'1'}} isNavigatedView={false} isMaximized={false}
    detailActions={null} isModalStyle={surface === 'split-modal'} isDrawerStyle={surface === 'split-drawer'}
    layoutMode={surface === 'split-modal' ? 'modal' : 'drawer'} title="Ficha" detailSlot={fields}
    onClose={close} setIsNavigatedView={() => {}} setIsMaximized={() => {}} />;
}

function setup(surface: Surface, options: {create?: boolean; saving?: boolean} = {}) {
  const router = createMemoryRouter([{path:'*',element:<UnsavedChangesNavigationProvider>
    <Editor surface={surface} {...options} /><SataxisDialogHost />
  </UnsavedChangesNavigationProvider>}]);
  render(<RouterProvider router={router} />);
  const dialog = screen.getByRole('dialog');
  const backdrop = surface === 'modal' ? dialog : surface === 'selector' ? dialog.parentElement
    : dialog.previousElementSibling;
  if (!(backdrop instanceof HTMLElement)) throw new Error('No se encontró el fondo del formulario.');
  return {backdrop, input:screen.getByRole('textbox',{name:'Nombre'}), router};
}

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', vi.fn((query: string) => ({matches:false,media:query,onchange:null,
    addEventListener() {},removeEventListener() {},addListener() {},removeListener() {},dispatchEvent:()=>false})));
});
afterEach(() => {
  cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals();
  if (originalHitTest) Object.defineProperty(document,'elementFromPoint',originalHitTest);
  else Reflect.deleteProperty(document,'elementFromPoint');
});

it.each(surfaces)('mantiene el borrador sin pedir descarte al pulsar dentro y soltar fuera (%s)', async surface => {
  const {backdrop,input} = setup(surface);
  const user = userEvent.setup();
  await user.type(input,' modificado');
  await user.pointer([{target:input,keys:'[MouseLeft>]'}, {target:backdrop,keys:'[/MouseLeft]'}]);
  expect(screen.queryByRole('dialog',{name:'Cambios sin guardar'})).toBeNull();
  expect((screen.getByRole('textbox',{name:'Nombre'}) as HTMLInputElement).value).toBe('Nombre original modificado');
  expect(screen.queryByText('Ficha cerrada')).toBeNull();
});

it.each(surfaces)('mantiene el borrador al pulsar fuera y soltar dentro (%s)', async surface => {
  const {backdrop,input} = setup(surface);
  const user = userEvent.setup();
  await user.type(input,' modificado');
  await user.pointer([{target:backdrop,keys:'[MouseLeft>]'}, {target:input,keys:'[/MouseLeft]'}]);
  expect(screen.queryByRole('dialog',{name:'Cambios sin guardar'})).toBeNull();
  expect((input as HTMLInputElement).value).toBe('Nombre original modificado');
});

it.each(surfaces)('el clic exterior completo sigue ofreciendo una sola confirmación y conserva o descarta (%s)', async surface => {
  const {backdrop} = setup(surface);
  const user = userEvent.setup();
  await user.click(screen.getByRole('checkbox',{name:'Asignado'}));
  await user.click(backdrop);
  await screen.findByRole('dialog',{name:'Cambios sin guardar'});
  expect(screen.getAllByRole('dialog',{name:'Cambios sin guardar'})).toHaveLength(1);
  await user.click(screen.getByRole('button',{name:'Seguir editando'}));
  await waitFor(() => expect(screen.queryByRole('dialog',{name:'Cambios sin guardar'})).toBeNull());
  expect((screen.getByRole('checkbox',{name:'Asignado'}) as HTMLInputElement).checked).toBe(true);
  await user.click(backdrop);
  await user.click(await screen.findByRole('button',{name:'Descartar'}));
  await screen.findByText('Ficha cerrada');
});

it.each(surfaces)('un formulario limpio cierra con un clic exterior real (%s)', async surface => {
  const {backdrop} = setup(surface);
  await userEvent.setup().click(backdrop);
  await screen.findByText('Ficha cerrada');
  expect(screen.queryByRole('dialog',{name:'Cambios sin guardar'})).toBeNull();
});

it.each(surfaces)('protege también el alta al terminar fuera y conserva el borrador al rechazar el descarte (%s)', async surface => {
  const {backdrop,input} = setup(surface,{create:true});
  const user = userEvent.setup();
  await user.type(input,'Entidad nueva');
  await user.pointer([{target:input,keys:'[MouseLeft>]'}, {target:backdrop,keys:'[/MouseLeft]'}]);
  expect(screen.queryByRole('dialog',{name:'Cambios sin guardar'})).toBeNull();
  await user.click(backdrop);
  await user.click(await screen.findByRole('button',{name:'Seguir editando'}));
  expect((screen.getByRole('textbox',{name:'Nombre'}) as HTMLInputElement).value).toBe('Entidad nueva');
});

it.each(surfaces.flatMap(surface => ['Cancelar formulario','Escape'].map(action => ({surface,action}))))(
  'conserva el cierre explícito protegido con $action en $surface', async ({surface,action}) => {
    setup(surface);
    const user = userEvent.setup();
    await user.type(screen.getByRole('textbox',{name:'Nombre'}),' modificado');
    if (action === 'Escape') {
      // SplitLayout conserva su regla de no ejecutar atajos mientras se escribe en un input.
      await user.tab(); await user.tab();
      await user.keyboard('{Escape}');
    } else await user.click(screen.getByRole('button',{name:action}));
    await screen.findByRole('dialog',{name:'Cambios sin guardar'});
    expect(screen.getAllByRole('dialog',{name:'Cambios sin guardar'})).toHaveLength(1);
    await user.click(screen.getByRole('button',{name:'Seguir editando'}));
    expect((screen.getByRole('textbox',{name:'Nombre'}) as HTMLInputElement).value).toBe('Nombre original modificado');
  });

it.each(surfaces)('conserva el cierre de la X con protección de cambios (%s)', async surface => {
  setup(surface);
  const user = userEvent.setup();
  await user.type(screen.getByRole('textbox',{name:'Nombre'}),' modificado');
  const closeName = surface === 'modal' ? 'Cerrar' : surface === 'selector' ? 'Cerrar selección' : 'Cerrar detalle';
  await user.click(screen.getByRole('button',{name:closeName}));
  await screen.findByRole('dialog',{name:'Cambios sin guardar'});
  await user.click(screen.getByRole('button',{name:'Descartar'}));
  await screen.findByText('Ficha cerrada');
});

it.each(surfaces)('un control auxiliar en portal no cierra la ficha (%s)', async surface => {
  setup(surface);
  const user = userEvent.setup();
  await user.click(screen.getByRole('button',{name:'Abrir auxiliar'}));
  await user.click(screen.getByRole('button',{name:'Elegir desde portal'}));
  expect((screen.getByRole('textbox',{name:'Nombre'}) as HTMLInputElement).value).toBe('Valor del auxiliar');
  expect(screen.queryByRole('dialog',{name:'Cambios sin guardar'})).toBeNull();
});

it.each(surfaces)('no permite salir mientras el guardado está pendiente (%s)', async surface => {
  const {backdrop} = setup(surface,{saving:true});
  const user = userEvent.setup();
  await user.click(backdrop);
  expect(screen.queryByText('Ficha cerrada')).toBeNull();
  expect(screen.queryByRole('dialog',{name:'Cambios sin guardar'})).toBeNull();
});

it.each(surfaces)('el guard compartido bloquea navegación y recarga durante el guardado sin configuración adicional (%s)', async surface => {
  const { router } = setup(surface, { saving: true });
  await userEvent.setup().click(screen.getByRole('link', { name: 'Ir a otra pantalla' }));
  expect(router.state.location.pathname).toBe('/');
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
  const event = new Event('beforeunload', { cancelable: true });
  window.dispatchEvent(event);
  expect(event.defaultPrevented).toBe(true);
});

it.each((['modal','selector'] as const).flatMap(surface => ['MouseLeft','TouchA'].map(pointer => ({surface,pointer}))))(
  'ignora la cancelación de $pointer y permite el siguiente clic real en $surface', async ({surface,pointer}) => {
    const {backdrop} = setup(surface);
    const user = userEvent.setup();
    await user.click(screen.getByRole('checkbox',{name:'Asignado'}));
    await user.pointer({target:backdrop,keys:`[${pointer}>]`});
    fireEvent.pointerCancel(backdrop);
    await user.pointer({target:backdrop,keys:`[/${pointer}]`});
    expect(screen.queryByRole('dialog',{name:'Cambios sin guardar'})).toBeNull();
    await user.click(backdrop);
    await screen.findByRole('dialog',{name:'Cambios sin guardar'});
  });

it.each(['modal','selector'] as const)('comprueba la posición real al soltar pese a captura táctil (%s)', async surface => {
  const {backdrop,input} = setup(surface);
  const user = userEvent.setup();
  await user.click(screen.getByRole('checkbox',{name:'Asignado'}));
  Object.defineProperty(document,'elementFromPoint',{configurable:true,value:vi.fn(() => input)});
  await user.pointer([{target:backdrop,keys:'[TouchA>]'}, {target:backdrop,keys:'[/TouchA]'}]);
  expect(screen.queryByRole('dialog',{name:'Cambios sin guardar'})).toBeNull();
  expect((screen.getByRole('checkbox',{name:'Asignado'}) as HTMLInputElement).checked).toBe(true);
});

it.each(['modal','selector'] as const)('conserva la activación sin puntero y descarta el botón secundario (%s)', async surface => {
  const {backdrop} = setup(surface);
  const user = userEvent.setup();
  await user.click(screen.getByRole('checkbox',{name:'Asignado'}));
  await user.pointer([{target:backdrop,keys:'[MouseRight>]'}, {target:backdrop,keys:'[/MouseRight]'}]);
  expect(screen.queryByRole('dialog',{name:'Cambios sin guardar'})).toBeNull();
  fireEvent.click(backdrop,{detail:0});
  await screen.findByRole('dialog',{name:'Cambios sin guardar'});
});

it.each(['modal','selector'] as const)('acepta un toque completo en el fondo y rechaza uno iniciado dentro (%s)', async surface => {
  const {backdrop,input} = setup(surface);
  const user = userEvent.setup();
  await user.type(input,' modificado');
  await user.pointer([{target:input,keys:'[TouchA>]'}, {target:backdrop,keys:'[/TouchA]'}]);
  expect(screen.queryByRole('dialog',{name:'Cambios sin guardar'})).toBeNull();
  await user.pointer([{target:backdrop,keys:'[TouchA>]'}, {target:backdrop,keys:'[/TouchA]'}]);
  await screen.findByRole('dialog',{name:'Cambios sin guardar'});
});

it.each(surfaces)('cerrar el modal anidado conserva el borrador del formulario contenedor (%s)', async surface => {
  setup(surface);
  const user = userEvent.setup();
  await user.type(screen.getByRole('textbox',{name:'Nombre'}),' modificado');
  await user.click(screen.getByRole('button',{name:'Abrir anidado'}));
  const nested = await screen.findByRole('dialog',{name:'Anidado'});
  await user.click(nested);
  await waitFor(() => expect(screen.queryByRole('dialog',{name:'Anidado'})).toBeNull());
  expect((screen.getByRole('textbox',{name:'Nombre'}) as HTMLInputElement).value).toBe('Nombre original modificado');
  expect(screen.queryByRole('dialog',{name:'Cambios sin guardar'})).toBeNull();
});

it('redimensionar un drawer y soltar sobre el fondo no solicita el descarte', async () => {
  const {backdrop,input} = setup('split-drawer');
  const user = userEvent.setup();
  await user.type(input,' modificado');
  await user.pointer([
    {target:screen.getByRole('separator',{name:'Redimensionar panel lateral'}),keys:'[MouseLeft>]',coords:{clientX:800,clientY:300}},
    {target:backdrop,coords:{clientX:500,clientY:300}},
    {target:backdrop,keys:'[/MouseLeft]',coords:{clientX:500,clientY:300}},
  ]);
  expect(screen.queryByRole('dialog',{name:'Cambios sin guardar'})).toBeNull();
  expect((input as HTMLInputElement).value).toBe('Nombre original modificado');
});
