// @vitest-environment jsdom
import { render, screen } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import { DetailHeaderToolbar } from './DetailHeaderToolbar';

it('permite ocultar la expansión sin retirar la acción de cierre', () => {
  render(
    <DetailHeaderToolbar
      layoutMode="modal"
      showExpandButton={false}
      onToggleExpand={vi.fn()}
      onClose={vi.fn()}
    />,
  );

  expect(screen.queryByLabelText('Ver a pantalla completa')).toBeNull();
  expect(screen.getByLabelText('Cerrar detalle')).toBeTruthy();
});
