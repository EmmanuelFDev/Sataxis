// @vitest-environment jsdom
import { cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it } from 'vitest';
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from './dropdown-menu';
import { Popover, PopoverContent, PopoverTrigger } from './popover';

afterEach(cleanup);

it('keeps only one root floating surface open across menus and popovers', async () => {
  render(<>
    <DropdownMenu modal={false}>
      <DropdownMenuTrigger>Acciones</DropdownMenuTrigger>
      <DropdownMenuContent>
        <DropdownMenuItem>Editar</DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
    <Popover>
      <PopoverTrigger>Período</PopoverTrigger>
      <PopoverContent>Calendario</PopoverContent>
    </Popover>
  </>);

  const user = userEvent.setup();
  await user.click(screen.getByRole('button', { name: 'Acciones' }));
  expect(screen.getByRole('menuitem', { name: 'Editar' })).toBeDefined();

  await user.click(screen.getByRole('button', { name: 'Período' }));

  await waitFor(() => expect(screen.queryByRole('menuitem', { name: 'Editar' })).toBeNull());
  expect(screen.getByText('Calendario')).toBeDefined();

  await user.click(screen.getByRole('button', { name: 'Acciones' }));

  await waitFor(() => expect(screen.queryByText('Calendario')).toBeNull());
  expect(screen.getByRole('menuitem', { name: 'Editar' })).toBeDefined();
});
