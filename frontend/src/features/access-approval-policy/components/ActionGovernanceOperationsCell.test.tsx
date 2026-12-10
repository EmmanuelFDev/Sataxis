// @vitest-environment jsdom
import { fireEvent, render, screen, within } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import { ActionGovernanceOperationsCell } from './ActionGovernanceOperationsCell';

it('mantiene visible una única operación', () => {
  render(
    <ActionGovernanceOperationsCell
      entityType="Position"
      operationTypes={['Activate']}
      labels={new Map()}
    />,
  );

  expect(screen.getByText('Activar')).toBeTruthy();
  expect(screen.queryByRole('button', { name: /operaciones/ })).toBeNull();
});

it('resume múltiples operaciones y despliega el detalle sin abrir la fila', () => {
  const openDetail = vi.fn();
  render(
    <div onClick={openDetail}>
      <ActionGovernanceOperationsCell
        entityType="Position"
        operationTypes={['Activate', 'Create', 'Deactivate', 'Delete', 'UpdateAttributes']}
        labels={new Map([['Position/UpdateAttributes', 'Modificar atributos']])}
      />
    </div>,
  );

  expect(screen.queryByText('Modificar atributos')).toBeNull();
  fireEvent.pointerDown(screen.getByRole('button', { name: '5 operaciones' }), {
    button: 0,
    ctrlKey: false,
  });
  const menu = screen.getByRole('menu', { name: '5 operaciones' });
  expect(within(menu).getByText('Activar')).toBeTruthy();
  expect(within(menu).getByText('Crear')).toBeTruthy();
  expect(within(menu).getByText('Desactivar')).toBeTruthy();
  expect(within(menu).getByText('Eliminar')).toBeTruthy();
  expect(within(menu).getByText('Modificar atributos')).toBeTruthy();
  expect(openDetail).not.toHaveBeenCalled();
});
