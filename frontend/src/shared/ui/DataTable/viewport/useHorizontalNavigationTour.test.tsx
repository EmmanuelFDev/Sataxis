// @vitest-environment jsdom

import { act, cleanup, renderHook } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { useHorizontalNavigationTour } from './useHorizontalNavigationTour';

const driverMocks = vi.hoisted(() => ({
  create: vi.fn(() => ({
    drive: vi.fn(),
    destroy: vi.fn(),
  })),
}));

vi.mock('./horizontalNavigationTourDriver', () => ({
  driver: driverMocks.create,
}));

afterEach(() => {
  cleanup();
  window.localStorage.clear();
  vi.clearAllMocks();
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

describe('useHorizontalNavigationTour', () => {
  it('no carga ni monta Driver.js cuando el tour ya fue visto', async () => {
    vi.useFakeTimers();
    const storageKey = 'sataxis:test:horizontal-tour:seen';
    window.localStorage.setItem(storageKey, 'true');
    const root = document.createElement('div');
    root.innerHTML = '<button data-horizontal-navigation-tour-arrow="next"></button>';
    const setScrollbarVisible = vi.fn();
    const setTourActive = vi.fn();

    renderHook(() => useHorizontalNavigationTour({
      enabled: true,
      storageKey,
      ready: true,
      rootElementRef: { current: root },
      setScrollbarVisible,
      setTourActive,
    }));

    await act(async () => {
      await vi.advanceTimersByTimeAsync(500);
    });

    expect(driverMocks.create).not.toHaveBeenCalled();
    expect(setScrollbarVisible).not.toHaveBeenCalled();
    expect(setTourActive).not.toHaveBeenCalled();
  });

  it('espera overflow real antes de intentar mostrar el tour', async () => {
    vi.useFakeTimers();
    const root = document.createElement('div');
    root.innerHTML = '<button data-horizontal-navigation-tour-arrow="next"></button>';

    renderHook(() => useHorizontalNavigationTour({
      enabled: true,
      storageKey: 'sataxis:test:horizontal-tour:no-overflow',
      ready: false,
      rootElementRef: { current: root },
      setScrollbarVisible: vi.fn(),
      setTourActive: vi.fn(),
    }));

    await act(async () => {
      await vi.advanceTimersByTimeAsync(500);
    });

    expect(driverMocks.create).not.toHaveBeenCalled();
  });

  it('no desmonta ni vuelve a crear el tour si cambia una medición después de iniciarlo', async () => {
    vi.useFakeTimers();
    vi.stubGlobal('requestAnimationFrame', (callback: FrameRequestCallback) => (
      window.setTimeout(() => callback(0), 0)
    ));
    const root = document.createElement('div');
    root.innerHTML = [
      '<button data-horizontal-navigation-tour-arrow="next"></button>',
      '<div data-horizontal-navigation-tour-scrollbar></div>',
    ].join('');
    const rootElementRef = { current: root };
    const setScrollbarVisible = vi.fn();
    const setTourActive = vi.fn();

    const view = renderHook(({ ready }: { ready: boolean }) => useHorizontalNavigationTour({
      enabled: true,
      storageKey: 'sataxis:test:horizontal-tour:stable',
      ready,
      rootElementRef,
      setScrollbarVisible,
      setTourActive,
    }), { initialProps: { ready: true } });

    await act(async () => {
      await vi.advanceTimersByTimeAsync(500);
    });
    expect(driverMocks.create).toHaveBeenCalledTimes(1);

    view.rerender({ ready: false });
    await act(async () => {
      await vi.advanceTimersByTimeAsync(500);
    });

    expect(driverMocks.create).toHaveBeenCalledTimes(1);
  });
});
