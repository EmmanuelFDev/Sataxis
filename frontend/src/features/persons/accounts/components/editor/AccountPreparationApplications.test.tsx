// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import { AccountPreparationApplications } from './AccountPreparationApplications';

afterEach(cleanup);

const targets = Array.from({ length: 20 }, (_, index) => ({
  businessApplicationId: String(index + 1),
  applicationName: `Aplicación ${index + 1}`,
}));

it('mantiene las Aplicaciones en una lista acotada, desplazable y con selección por fila', async () => {
  const onChange = vi.fn();
  const user = userEvent.setup();
  render(<AccountPreparationApplications
    targets={targets}
    selected={[]}
    disabled={false}
    onChange={onChange}
  />);

  const mask = document.querySelector('.scroll-mask-container');
  expect(mask).toBeTruthy();
  expect((mask as HTMLElement).style.maxHeight).toBe('15rem');
  expect(screen.getAllByRole('option')).toHaveLength(20);
  expect(screen.getAllByRole('checkbox')).toHaveLength(20);

  await user.click(screen.getByText('Aplicación 20'));
  expect(onChange).toHaveBeenCalledWith(['20']);

  onChange.mockClear();
  await user.click(screen.getByRole('checkbox', { name: 'Aplicación 19' }));
  expect(onChange).toHaveBeenCalledExactlyOnceWith(['19']);
});
