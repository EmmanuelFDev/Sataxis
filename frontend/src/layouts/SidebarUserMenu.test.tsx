// @vitest-environment jsdom
import { cleanup, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import { clearRuntimeConfigCache } from '@/services/api';
import { SidebarUserMenu } from './SidebarUserMenu';

afterEach(() => {
  cleanup();
  clearRuntimeConfigCache();
  vi.unstubAllGlobals();
});

function configureRuntime(data: object) {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(data))));
}

async function openAbout(user: ReturnType<typeof userEvent.setup>, logout = vi.fn()) {
  render(<SidebarUserMenu name="Persona de prueba" email="qa@example.test" logout={logout} />);
  await user.click(screen.getByRole('button', { name: 'Menú de usuario' }));
  await user.click(await screen.findByRole('menuitem', { name: 'Acerca de SATAxis' }));
  return screen.findByRole('dialog', { name: 'Acerca de SATAxis' });
}

it('abre el diálogo desde el menú, copia la versión y devuelve el foco al cerrar', async () => {
  const buildId = 'a'.repeat(32);
  configureRuntime({ version: '1.1.0', channel: 'qa', qaSequence: 2, rcTag: 'v1.1.0-rc.2', buildId, uiVersion: '1.0.2.0' });
  const user = userEvent.setup();
  const dialog = await openAbout(user);
  expect(await within(dialog).findByText('v1.1.0-rc.2')).toBeTruthy();
  expect(within(dialog).getByText('QA')).toBeTruthy();
  expect(within(dialog).getByText(buildId)).toBeTruthy();
  await user.click(within(dialog).getByText('Detalles técnicos'));
  expect(within(dialog).getByText('1.0.2.0')).toBeTruthy();
  await user.click(within(dialog).getByRole('button', { name: 'Copiar datos de versión' }));
  expect(await navigator.clipboard.readText()).toBe(`SATAxis v1.1.0-rc.2\nCanal: QA\nCompilación: ${buildId}\nSitio web: 1.0.2.0`);
  await user.keyboard('{Escape}');
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Acerca de SATAxis' })).toBeNull());
  expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Menú de usuario' }));
});

it('explica cuando faltan los datos y mantiene disponible el cierre de sesión', async () => {
  configureRuntime({});
  const user = userEvent.setup();
  const logout = vi.fn();
  const dialog = await openAbout(user, logout);
  expect(await within(dialog).findByText('La versión de esta instalación no está disponible.')).toBeTruthy();
  expect(within(dialog).getByRole('button', { name: 'Copiar datos de versión' }).hasAttribute('disabled')).toBe(true);
  await user.click(within(dialog).getByText('Cerrar'));
  await user.click(screen.getByRole('button', { name: 'Menú de usuario' }));
  await user.click(await screen.findByRole('menuitem', { name: 'Cerrar sesión' }));
  expect(logout).toHaveBeenCalledOnce();
});
