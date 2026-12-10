// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Toaster, toast } from 'sonner';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { ReportCatalogError } from './ReportCatalogError';

beforeEach(() => {
  vi.stubGlobal('matchMedia', vi.fn(() => ({ matches: false, addEventListener() {}, removeEventListener() {} })));
});

afterEach(() => {
  cleanup();
  toast.dismiss();
  vi.unstubAllGlobals();
});

it('presenta el error recuperable como toast y permite reintentar', async () => {
  const retry = vi.fn();
  render(<>
    <Toaster position="bottom-right" />
    <ReportCatalogError error="No se pudieron cargar los reportes." onRetry={retry} />
  </>);

  expect(await screen.findByText('No se pudo completar la consulta')).toBeTruthy();
  expect(screen.getByText('No se pudieron cargar los reportes.')).toBeTruthy();
  await userEvent.setup().click(screen.getByRole('button', { name: 'Reintentar' }));
  expect(retry).toHaveBeenCalledOnce();
});
