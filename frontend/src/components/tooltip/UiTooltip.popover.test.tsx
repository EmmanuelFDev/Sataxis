// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, act } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { UiTooltip, type UiTooltipPage } from './tooltip';

const PAGES: readonly UiTooltipPage[] = [
  {
    eyebrow: 'Auth0',
    title: 'Página uno',
    subtitle: 'Detalle de la primera página.',
    meta: 'auth0.com/docs/page-1',
  },
  {
    eyebrow: 'Auth0 · Rotación',
    title: 'Página dos',
    subtitle: 'Detalle de la segunda página.',
    meta: 'auth0.com/docs/page-2',
  },
];

afterEach(() => {
  vi.useRealTimers();
  cleanup();
});

describe('UiTooltip variant="popover"', () => {
  it('mantiene el popover abierto al paginar hacia adelante y hacia atrás', () => {
    vi.useFakeTimers();

    render(
      <UiTooltip variant="popover" delay={100} pages={PAGES}>
        <span>Auth0 +1</span>
      </UiTooltip>,
    );

    const trigger = screen.getByText('Auth0 +1');
    fireEvent.pointerEnter(trigger);

    act(() => {
      vi.advanceTimersByTime(120);
    });

    expect(screen.getByText('Página uno')).toBeTruthy();

    const nextButton = screen.getByRole('button', { name: 'Página siguiente' });
    fireEvent.pointerEnter(nextButton.closest('[data-state="open"]')!);
    fireEvent.pointerLeave(trigger);
    fireEvent.mouseDown(nextButton);
    fireEvent.pointerDown(nextButton);
    fireEvent.click(nextButton);

    act(() => {
      vi.advanceTimersByTime(350);
    });

    expect(screen.getByText('Página dos')).toBeTruthy();
    expect(screen.getByText('/2')).toBeTruthy();

    const prevButton = screen.getByRole('button', { name: 'Página anterior' });
    fireEvent.click(prevButton);

    act(() => {
      vi.advanceTimersByTime(350);
    });

    expect(screen.getByText('Página uno')).toBeTruthy();

    // Click afuera debe cerrar inmediatamente y no volver a abrir
    fireEvent.pointerDown(document.body);
    act(() => {
      vi.advanceTimersByTime(350);
    });

    expect(screen.queryByText('Página uno')).toBeNull();
  });
});
