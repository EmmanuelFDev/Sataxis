// @vitest-environment jsdom
import { cleanup, render } from '@testing-library/react';
import { afterEach, expect, it } from 'vitest';
import { PersonEmploymentStatusIcon } from './PersonEmploymentStatusIcon';

afterEach(cleanup);

it.each([
  'Active',
  'Inactive',
  'Leave',
  'Suspended',
  'Terminated',
] as const)('presenta un icono específico para el estado %s', status => {
  const { container } = render(<PersonEmploymentStatusIcon status={status} />);

  expect(container.querySelector(`[data-person-status-icon="${status}"]`)).toBeTruthy();
});

it('no inventa un icono para estados desconocidos', () => {
  const { container } = render(<PersonEmploymentStatusIcon status="Unknown" />);

  expect(container.firstChild).toBeNull();
});
