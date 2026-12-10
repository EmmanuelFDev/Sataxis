// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { ApplicationConnectorConfigurationDialog, type ApplicationConnectorConfigurationDialogProps } from './ApplicationConnectorConfigurationDialog';

afterEach(cleanup);

it('al perder el permiso conserva el identificador pendiente y retira Aplicar', () => {
  const props: ApplicationConnectorConfigurationDialogProps = {
    configuration: { column: 'Identificador', type: 'Text' }, connectorName: 'Conector QA', initialValue: 'original',
    hasTechnicalAccesses: false, readOnly: false, onApply: vi.fn(), onClose: vi.fn(),
    onDirtyChange: vi.fn(), registerBeforeClose: vi.fn(),
  };
  const view = render(<ApplicationConnectorConfigurationDialog {...props} />);
  const input = screen.getByRole('textbox', { name: 'Identificador externo de la Aplicación' });
  fireEvent.change(input, { target: { value: 'Borrador' } });
  expect(screen.getByRole('button', { name: 'Aplicar' })).toBeTruthy();
  view.rerender(<ApplicationConnectorConfigurationDialog {...props} readOnly />);

  expect(input).toHaveProperty('value', 'Borrador');
  expect(input).toHaveProperty('disabled', true);
  expect(screen.queryByRole('button', { name: 'Aplicar' })).toBeNull();
  expect(props.onApply).not.toHaveBeenCalled();
  expect(props.onDirtyChange).toHaveBeenLastCalledWith(true);
});
