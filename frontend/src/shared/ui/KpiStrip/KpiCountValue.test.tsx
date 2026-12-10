// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { KpiCountValue, presentKpiCount } from './KpiCountValue';

const copy = {
  zero: 'ejecuciones activas',
  singular: 'ejecución activa',
  plural: 'ejecuciones activas',
};

afterEach(cleanup);

describe('KpiCountValue', () => {
  it('presenta el cero con lenguaje natural y sin énfasis', () => {
    render(<KpiCountValue count={0} copy={copy} />);

    const main = screen.getByText('Sin');
    expect(main.className).toContain('font-normal');
    expect(screen.getByText('ejecuciones activas')).toBeTruthy();
    expect(presentKpiCount(0, copy).phrase).toBe('Sin ejecuciones activas');
  });

  it('pluraliza los conteos positivos y distingue la ausencia de datos', () => {
    expect(presentKpiCount(1, copy)).toMatchObject({ main: '1', context: 'ejecución activa' });
    expect(presentKpiCount(2, copy)).toMatchObject({ main: '2', context: 'ejecuciones activas' });
    expect(presentKpiCount(undefined, copy)).toMatchObject({ main: '—', context: 'sin información' });
  });
});
