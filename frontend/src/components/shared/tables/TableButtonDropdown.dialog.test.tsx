// @vitest-environment jsdom
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { SataxisDialogHost, sataxisPrompt } from '@/features/dialogs/SataxisDialogs';
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import { TableButtonDropdown } from './TableButtonDropdown';

afterEach(cleanup);

it('permite abrir y confirmar un dialogo desde una accion de tabla', async () => {
  const execute = vi.fn();

  render(<>
    <TableButtonDropdown buttons={[
      <DropdownListItem
        key="execute"
        label="Ejecutar ahora"
        onClick={async () => {
          const reason = await sataxisPrompt('¿Ejecutar la campaña?', '', {
            title: 'Ejecutar campaña de certificación',
            confirmLabel: 'Ejecutar',
          });
          if (reason !== null) execute(reason);
        }}
      />,
    ]} />
    <SataxisDialogHost />
  </>);

  const user = userEvent.setup();
  await user.click(screen.getByTitle('Acciones'));
  await user.click(screen.getByRole('menuitem', { name: 'Ejecutar ahora' }));

  expect(screen.getByRole('dialog', { name: 'Ejecutar campaña de certificación' })).toBeDefined();
  await user.click(screen.getByRole('button', { name: 'Ejecutar' }));
  expect(execute).toHaveBeenCalledWith('');
});
