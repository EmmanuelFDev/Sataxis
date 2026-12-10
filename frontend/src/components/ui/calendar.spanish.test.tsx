// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { es } from 'date-fns/locale';
import { afterEach, expect, it } from 'vitest';
import { Calendar } from './calendar';

afterEach(cleanup);

it('traduce navegación y día actual aunque el consumidor use la locale de date-fns', () => {
  const today = new Date(2026, 10, 10);
  render(<Calendar mode="single" month={today} today={today} locale={es} />);

  expect(screen.getByRole('button', { name: 'Ir al mes anterior' })).toBeTruthy();
  expect(screen.getByRole('button', { name: 'Ir al mes siguiente' })).toBeTruthy();
  expect(screen.getByRole('button', { name: 'Hoy, martes, 10 de noviembre de 2026' })).toBeTruthy();
});
