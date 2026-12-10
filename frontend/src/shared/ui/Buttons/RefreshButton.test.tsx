// @vitest-environment jsdom

import { act, cleanup, render } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { RefreshButton } from './RefreshButton';

describe('RefreshButton', () => {
  afterEach(() => {
    cleanup();
    vi.useRealTimers();
  });

  it('retrasa la animación inicial y anima inmediatamente las cargas posteriores', () => {
    vi.useFakeTimers();
    const view = render(<RefreshButton loading />);
    const button = view.getByRole('button', { name: 'Actualizando...' }) as HTMLButtonElement;
    const icon = button.querySelector('svg');

    expect(button.disabled).toBe(true);
    expect(icon?.classList.contains('animate-spin')).toBe(false);

    act(() => vi.advanceTimersByTime(449));
    expect(icon?.classList.contains('animate-spin')).toBe(false);

    act(() => vi.advanceTimersByTime(1));
    expect(icon?.classList.contains('animate-spin')).toBe(true);

    view.rerender(<RefreshButton loading={false} />);
    view.rerender(<RefreshButton loading />);

    expect(button.disabled).toBe(true);
    expect(icon?.classList.contains('animate-spin')).toBe(true);
  });

  it('no muestra la animación si la carga inicial termina antes del umbral', () => {
    vi.useFakeTimers();
    const view = render(<RefreshButton loading />);
    const button = view.getByRole('button', { name: 'Actualizando...' });
    const icon = button.querySelector('svg');

    act(() => vi.advanceTimersByTime(300));
    view.rerender(<RefreshButton loading={false} />);
    act(() => vi.advanceTimersByTime(300));

    expect(icon?.classList.contains('animate-spin')).toBe(false);
  });
});
