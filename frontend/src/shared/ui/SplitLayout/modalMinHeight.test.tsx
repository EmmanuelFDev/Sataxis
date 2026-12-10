// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { resolveModalMinHeight } from './types';
import { SplitInlineDetailView } from './SplitInlineDetailView';

afterEach(cleanup);

describe('resolveModalMinHeight', () => {
  it('resuelve presets proporcionales acotados a 90vh', () => {
    expect(resolveModalMinHeight('small')).toEqual({
      style: { minHeight: 'min(max(400px, 55vh), 90vh)' },
    });
    expect(resolveModalMinHeight('standard')).toEqual({
      style: { minHeight: 'min(max(540px, 82vh), 90vh)' },
    });
    expect(resolveModalMinHeight('full')).toEqual({
      style: { minHeight: '90vh' },
    });
  });

  it('resuelve números en píxeles, longitudes CSS y clases Tailwind', () => {
    expect(resolveModalMinHeight(560)).toEqual({
      style: { minHeight: 'min(560px, 90vh)' },
    });
    expect(resolveModalMinHeight('60vh')).toEqual({
      style: { minHeight: 'min(60vh, 90vh)' },
    });
    expect(resolveModalMinHeight('min-h-[500px]')).toEqual({
      className: 'min-h-[500px]',
    });
    expect(resolveModalMinHeight('clamp(420px, 60vh, 88vh)')).toEqual({
      style: { minHeight: 'clamp(420px, 60vh, 88vh)' },
    });
  });

  it('ignora valores vacíos o no positivos', () => {
    expect(resolveModalMinHeight(undefined)).toEqual({});
    expect(resolveModalMinHeight('')).toEqual({});
    expect(resolveModalMinHeight(0)).toEqual({});
    expect(resolveModalMinHeight(-100)).toEqual({});
  });
});

describe('SplitInlineDetailView con modalHeight="auto" y modalMinHeight', () => {
  it('aplica max-h-[90vh] y minHeight simultáneamente sin fijar height', () => {
    render(
      <SplitInlineDetailView
        isNavigatedView={false}
        isMaximized={false}
        isModalStyle
        layoutMode="modal"
        modalHeight="auto"
        modalMinHeight="small"
        title="Ana Acosta"
        detailActions={null}
        selected={{ id: '1' }}
        setIsNavigatedView={vi.fn()}
        setIsMaximized={vi.fn()}
        onClose={vi.fn()}
        detailSlot={<div>Contenido del modal</div>}
      />
    );

    const dialog = screen.getByRole('dialog');
    const card = dialog.firstElementChild as HTMLElement;
    expect(card.className).toContain('max-h-[90vh]');
    expect(card.className).not.toContain('min-h-0');
    expect(card.style.minHeight).toBe('min(max(400px, 55vh), 90vh)');
    expect(card.style.height).toBe('');
  });
});
