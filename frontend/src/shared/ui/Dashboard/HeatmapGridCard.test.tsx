// @vitest-environment jsdom

import { render } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { HeatmapGridCard } from './HeatmapGridCard';

describe('HeatmapGridCard', () => {
  it('mantiene celdas compactas para colecciones pequeñas cuando se limita su tamaño', () => {
    const { container } = render(<HeatmapGridCard
      title="Identidades con desvíos"
      matrix={[[0, 25, 50, 100]]}
      yLabels={['']}
      showAxes={false}
      columnCount={7}
      cellCount={4}
      collectionCellSize={16}
      fillCollectionWidth
    />);

    const grid = container.querySelector<HTMLElement>('[data-heatmap-grid]');
    expect(grid?.style.gridTemplateColumns).toBe('repeat(7, 16px)');
    expect(grid?.className.split(/\s+/)).toContain('w-full');
  });
});
