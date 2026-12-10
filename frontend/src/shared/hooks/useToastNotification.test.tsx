// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { Toaster, toast } from 'sonner';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { notifySuccess } from './useToastNotification';

const message = 'Se solicitó la aprobación para realizar el cambio. '.repeat(5);

beforeEach(() => {
  vi.stubGlobal('matchMedia', vi.fn(() => ({ matches: false, addEventListener() {}, removeEventListener() {} })));
});
afterEach(() => { cleanup(); toast.dismiss(); vi.unstubAllGlobals(); });

it('un resultado largo mostrado con notifySuccess sigue siendo toast y permite continuar trabajando', async () => {
  const next = vi.fn();
  render(<>
    <button onClick={() => notifySuccess(message)}>Guardar</button>
    <button onClick={next}>Crear otro</button>
    <Toaster position="bottom-right" /><SataxisDialogHost />
  </>);
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  expect(await screen.findByText(message.trim())).toBeTruthy();
  expect(screen.queryByRole('dialog')).toBeNull();
  fireEvent.click(screen.getByRole('button', { name: 'Crear otro' }));
  expect(next).toHaveBeenCalledOnce();
});
