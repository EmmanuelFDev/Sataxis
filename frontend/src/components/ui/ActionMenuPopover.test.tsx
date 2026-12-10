// @vitest-environment jsdom
import { cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import ActionMenuPopover from './ActionMenuPopover';

describe('ActionMenuPopover', () => {
  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
  });

  it('renders trigger and opens menu with items and fires onClick on full item surface', async () => {
    const onCopy = vi.fn();
    const onView = vi.fn();

    render(
      <ActionMenuPopover
        items={[
          { label: 'Ver detalle', onClick: onView },
          { label: 'Copiar', onClick: onCopy },
        ]}
      />
    );

    const trigger = screen.getByTitle('Acciones');
    expect(trigger).toBeDefined();

    const user = userEvent.setup();
    await user.click(trigger);

    const copyItem = screen.getByText('Copiar');
    expect(copyItem).toBeDefined();

    const detailItem = screen.getByText('Ver detalle');
    expect(detailItem).toBeDefined();

    await user.click(copyItem);
    expect(onCopy).toHaveBeenCalledTimes(1);
  });

  it('closes the previous action menu when a sibling trigger opens', async () => {
    render(<>
      <ActionMenuPopover
        triggerTitle="Acciones de la primera fila"
        items={[{ label: 'Primera acción', onClick: vi.fn() }]}
      />
      <ActionMenuPopover
        triggerTitle="Acciones de la segunda fila"
        items={[{ label: 'Segunda acción', onClick: vi.fn() }]}
      />
    </>);

    const user = userEvent.setup();
    await user.click(screen.getByTitle('Acciones de la primera fila'));
    expect(screen.getByText('Primera acción')).toBeDefined();

    await user.click(screen.getByTitle('Acciones de la segunda fila'));

    await waitFor(() => expect(screen.queryByText('Primera acción')).toBeNull());
    expect(screen.getByText('Segunda acción')).toBeDefined();
  });
});
