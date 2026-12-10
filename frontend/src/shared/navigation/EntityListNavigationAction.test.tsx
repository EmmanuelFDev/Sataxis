// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { SelectorItemRow } from '@/shared/ui/ItemListSelector/SelectorItemRow';
import { EntityListNavigationAction } from './EntityListNavigationAction';
import { entityNavigationTarget } from './entityListNavigation';

vi.mock('@/features/auth/AuthContext', () => ({
  useGrantedResourcePermissions: () => ['OrganizationUnit.Read', 'SoDRule.Read'],
}));

afterEach(cleanup);

it('permite abrir un destino con teclado aunque la selección de la fila esté bloqueada', async () => {
  const select = vi.fn();
  const user = userEvent.setup();
  render(<MemoryRouter><Routes>
    <Route path="/" element={<SelectorItemRow disabled onClick={select} item={{
      id: 'unidad', name: 'Unidad', disabledReason: 'Selección bloqueada',
      navigationTargets: [entityNavigationTarget('organizationUnit', 'unidad')],
    }} />} />
    <Route path="/organizationunits" element={<h1>Ficha de la unidad</h1>} />
  </Routes></MemoryRouter>);

  const row = screen.getByRole('option', { name: /Unidad/ });
  const trigger = screen.getByRole('button', { name: 'Acciones' });
  expect(row.getAttribute('aria-disabled')).toBe('true');
  expect(trigger.closest('[aria-disabled="true"]')).toBeNull();
  await user.tab();
  expect(document.activeElement).toBe(trigger);
  await user.keyboard('{Enter}');
  const destination = await screen.findByRole('menuitem', { name: 'Ver Unidad organizativa' });
  await waitFor(() => expect(document.activeElement).toBe(destination));
  await user.keyboard('{Enter}');
  expect(await screen.findByRole('heading', { name: 'Ficha de la unidad' })).toBeTruthy();
  expect(select).not.toHaveBeenCalled();
});

it('muestra sólo los atajos publicados con permiso para consultar el destino', async () => {
  render(<MemoryRouter><EntityListNavigationAction targets={[
    entityNavigationTarget('organizationUnit', 'unidad'),
    entityNavigationTarget('position', 'puesto'),
    entityNavigationTarget('sodRule', 'regla'),
  ]} /></MemoryRouter>);

  fireEvent.pointerDown(screen.getByRole('button'), { button: 0, ctrlKey: false });
  expect(await screen.findByRole('menuitem', { name: 'Ver Unidad organizativa' })).toBeTruthy();
  expect(screen.queryByRole('menuitem', { name: 'Ver Posición' })).toBeNull();
  expect(screen.queryByRole('menuitem', { name: 'Ver Regla SoD' })).toBeNull();
});

it('oculta el menú vacío y conserva las otras acciones autorizadas por el contenedor', async () => {
  const targets = [entityNavigationTarget('position', 'puesto')];
  const view = render(<MemoryRouter><EntityListNavigationAction targets={targets} /></MemoryRouter>);
  expect(screen.queryByRole('button')).toBeNull();

  view.rerender(<MemoryRouter><EntityListNavigationAction targets={targets} additionalActions={[
    <DropdownListItem key="historial" label="Ver historial" />,
  ]} /></MemoryRouter>);
  fireEvent.pointerDown(screen.getByRole('button'), { button: 0, ctrlKey: false });
  expect(await screen.findByRole('menuitem', { name: 'Ver historial' })).toBeTruthy();
});
