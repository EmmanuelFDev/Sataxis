// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import { ActionContextMenu } from './ActionContextMenu';

afterEach(cleanup);

it('oculta la ayuda del disparador al abrir el menú y la recupera al volver a pasar por el botón', async () => {
  const user = userEvent.setup();
  const waitForTooltipDelay = () => act(async () => { await new Promise(resolve => setTimeout(resolve, 400)); });
  const title = 'Acciones de permisos técnicos';
  render(<ActionContextMenu title={title} selectedCount={1} actions={[
    { id: 'view', label: 'Ver permiso técnico', onClick: vi.fn() },
  ]} />);
  const trigger = screen.getByRole('button', { name: title });

  await user.hover(trigger);
  expect((await screen.findByRole('tooltip')).textContent).toBe(title);

  await user.click(trigger);
  expect(screen.getByRole('menuitem', { name: 'Ver permiso técnico' })).toBeDefined();
  fireEvent.focus(trigger);
  await waitForTooltipDelay();
  expect(screen.queryByRole('tooltip')).toBeNull();
  fireEvent.pointerLeave(trigger);

  await user.keyboard('{Escape}');
  await waitForTooltipDelay();
  expect(screen.queryByRole('menu')).toBeNull();
  expect(screen.queryByRole('tooltip')).toBeNull();

  fireEvent.pointerEnter(trigger);
  expect((await screen.findByRole('tooltip')).textContent).toBe(title);
  fireEvent.pointerLeave(trigger);
  await waitFor(() => expect(screen.queryByRole('tooltip')).toBeNull());
}, 10_000);

it('abre el menú de una fila hermana con un solo clic', async () => {
  const user = userEvent.setup();
  render(
    <>
      <ActionContextMenu
        title="Acciones del primer elemento"
        selectedCount={1}
        actions={[{ id: 'first', label: 'Primera acción', onClick: vi.fn() }]}
      />
      <ActionContextMenu
        title="Acciones del segundo elemento"
        selectedCount={1}
        actions={[{ id: 'second', label: 'Segunda acción', onClick: vi.fn() }]}
      />
    </>,
  );

  await user.click(screen.getByRole('button', { name: 'Acciones del primer elemento' }));
  expect(screen.getByRole('menuitem', { name: 'Primera acción' })).toBeDefined();

  await user.click(screen.getByRole('button', { name: 'Acciones del segundo elemento' }));

  expect(screen.queryByRole('menuitem', { name: 'Primera acción' })).toBeNull();
  expect(screen.getByRole('menuitem', { name: 'Segunda acción' })).toBeDefined();
});
