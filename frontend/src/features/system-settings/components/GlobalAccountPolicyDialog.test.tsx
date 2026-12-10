// @vitest-environment jsdom

import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { GlobalAccountPolicyDialog } from './GlobalAccountPolicyDialog';

const originalScrollIntoView = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'scrollIntoView');

beforeEach(() => {
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: vi.fn() });
  vi.stubGlobal('ResizeObserver', class {
    observe() { }
    unobserve() { }
    disconnect() { }
  });
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  if (originalScrollIntoView) Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', originalScrollIntoView);
  else Reflect.deleteProperty(HTMLElement.prototype, 'scrollIntoView');
});

describe('GlobalAccountPolicyDialog', () => {
  it('espera al intento de aceptar antes de validar la expresión requerida', () => {
    render(
      <GlobalAccountPolicyDialog
        policy={{ expression: '', caseSensitive: false }}
        onAccept={vi.fn()}
        onClose={vi.fn()}
      />,
    );

    fireEvent.click(screen.getByRole('combobox', { name: 'Modo de inferencia' }));
    fireEvent.click(screen.getByRole('option', { name: 'Utilizar una expresión global' }));

    expect(screen.queryByText('Ingresá una expresión para activar la inferencia.')).toBeNull();
    expect(screen.getByPlaceholderText('Ej.: {{Lower(Left(FirstName,1))}}{{Lower(LastName)}}')).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'Aceptar' }));
    expect(screen.getByText('Ingresá una expresión para activar la inferencia.')).toBeTruthy();
  });
});
