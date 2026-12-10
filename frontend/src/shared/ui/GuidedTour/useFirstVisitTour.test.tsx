// @vitest-environment jsdom

import { act, cleanup, renderHook } from '@testing-library/react';
import type { Config, DriveStep } from 'driver.js';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { useFirstVisitTour } from './useFirstVisitTour';

const driverMocks = vi.hoisted(() => ({
  config: null as Config | null,
  drive: vi.fn(),
  destroy: vi.fn(),
  create: vi.fn((config: Config) => {
    driverMocks.config = config;
    return {
      drive: driverMocks.drive,
      destroy: driverMocks.destroy,
    };
  }),
}));

vi.mock('./guidedTourDriver', () => ({
  driver: driverMocks.create,
}));

afterEach(() => {
  cleanup();
  window.localStorage.clear();
  driverMocks.config = null;
  vi.clearAllMocks();
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

function tourConfig(): Config {
  return {
    steps: [{
      element: document.createElement('div'),
      popover: { title: 'Tutorial' },
    }],
  };
}

describe('useFirstVisitTour', () => {
  it('no importa ni monta Driver.js cuando el usuario ya vio el tutorial', async () => {
    vi.useFakeTimers();
    const storageKey = 'sataxis:test:first-visit:seen';
    window.localStorage.setItem(storageKey, 'true');

    renderHook(() => useFirstVisitTour({
      enabled: true,
      storageKey,
      ready: true,
      rootElementRef: { current: document.createElement('main') },
      buildConfig: tourConfig,
    }));

    await act(async () => vi.advanceTimersByTimeAsync(500));

    expect(driverMocks.create).not.toHaveBeenCalled();
  });

  it('no inicia si está deshabilitado o la vista todavía no está lista', async () => {
    vi.useFakeTimers();
    const rootElementRef = { current: document.createElement('main') };
    const buildConfig = vi.fn(tourConfig);

    renderHook(() => useFirstVisitTour({
      enabled: false,
      storageKey: 'sataxis:test:first-visit:disabled',
      ready: true,
      rootElementRef,
      buildConfig,
    }));
    renderHook(() => useFirstVisitTour({
      enabled: true,
      storageKey: 'sataxis:test:first-visit:not-ready',
      ready: false,
      rootElementRef,
      buildConfig,
    }));

    await act(async () => vi.advanceTimersByTimeAsync(500));

    expect(buildConfig).not.toHaveBeenCalled();
    expect(driverMocks.create).not.toHaveBeenCalled();
  });

  it('guarda la clave solamente cuando el usuario termina o cierra el tutorial', async () => {
    vi.useFakeTimers();
    vi.stubGlobal('requestAnimationFrame', (callback: FrameRequestCallback) => (
      window.setTimeout(() => callback(0), 0)
    ));
    const storageKey = 'sataxis:test:first-visit:completed';
    const onStop = vi.fn();

    renderHook(() => useFirstVisitTour({
      enabled: true,
      storageKey,
      ready: true,
      rootElementRef: { current: document.createElement('main') },
      buildConfig: tourConfig,
      onStop,
    }));

    await act(async () => vi.advanceTimersByTimeAsync(500));
    expect(driverMocks.drive).toHaveBeenCalledTimes(1);
    expect(window.localStorage.getItem(storageKey)).toBeNull();

    act(() => {
      driverMocks.config?.onDestroyed?.(
        undefined,
        {} as DriveStep,
        { driver: {} as never, state: {} as never, config: driverMocks.config!, reason: 'done', index: 0 },
      );
    });

    expect(window.localStorage.getItem(storageKey)).toBe('true');
    expect(onStop).toHaveBeenCalledWith('user');
  });
});
