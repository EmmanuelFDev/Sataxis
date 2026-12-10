// @vitest-environment jsdom

import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { SettingsOverflowButton, SettingsPanel, SettingsPropertyList, SettingsPropertyRow, SettingsSwitch } from './SystemSettingsControls';

describe('SystemSettingsControls', () => {
  it('presenta encabezados y paneles con la jerarquía canónica de configuración', () => {
    const { container } = render(
      <SettingsPanel title="Métodos" description="Seleccione las opciones disponibles.">
        <span>Contenido</span>
      </SettingsPanel>,
    );

    expect(screen.getByRole('heading', { name: 'Métodos' })).toBeTruthy();
    expect(container.querySelector('.settingsPanelBody')?.textContent).toContain('Contenido');
  });

  it('permite que un listado con superficie propia no reciba una tarjeta exterior', () => {
    const { container } = render(
      <SettingsPanel title="Configuración por cola" surface={false}>
        <div data-testid="listado">Contenido</div>
      </SettingsPanel>,
    );

    expect(screen.getByTestId('listado')).toBeTruthy();
    expect(container.querySelector('.settingsPanel')).toBeNull();
  });

  it('asocia título y descripción con el switch y conserva su acción', async () => {
    const onChange = vi.fn();
    const user = userEvent.setup();

    render(
      <SettingsSwitch
        checked={false}
        onChange={onChange}
        label="Validación externa"
        description="Valida usuarios mediante Active Directory."
      />,
    );

    const toggle = screen.getByRole('switch', { name: 'Validación externa' });
    expect(toggle.getAttribute('aria-describedby')).toBeTruthy();
    await user.click(toggle);
    expect(onChange).toHaveBeenCalledWith(true);
  });

  it('expone la acción de configuración con el botón de desborde canónico', async () => {
    const onClick = vi.fn();
    const user = userEvent.setup();

    render(<SettingsOverflowButton label="Configurar identificación por nombre de cuenta" onClick={onClick} />);

    await user.click(screen.getByRole('button', { name: 'Configurar identificación por nombre de cuenta' }));
    expect(onClick).toHaveBeenCalledOnce();
  });

  it('presenta propiedades de solo lectura con el patrón de filas y separadores', () => {
    const { container } = render(
      <SettingsPropertyList>
        <SettingsPropertyRow label="Principal" value="SATAxisWorker" />
        <SettingsPropertyRow label="Credencial" value="Administrada fuera de la aplicación" />
      </SettingsPropertyList>,
    );

    expect(screen.getByText('Principal')).toBeTruthy();
    expect(screen.getByText('SATAxisWorker')).toBeTruthy();
    expect(container.querySelectorAll('.settingsPropertyRow')).toHaveLength(2);
  });
});
