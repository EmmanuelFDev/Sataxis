import { describe, expect, it } from 'vitest';
import { reportDateDisplayParts } from './reportDateDisplay';

describe('reportDateDisplayParts', () => {
  it('mantiene Sin fecha completo y sin subtítulo', () => {
    expect(reportDateDisplayParts('Sin fecha')).toEqual({ datePart: 'Sin fecha' });
  });

  it('separa la fecha y la hora canónicas en dos líneas', () => {
    expect(reportDateDisplayParts('2026-11-03 12:45:30 -03:00')).toEqual({
      datePart: '2026-11-03',
      timePart: '12:45:30 -03:00',
    });
  });

  it('mantiene una fecha sin hora en una sola línea', () => {
    expect(reportDateDisplayParts('2026-11-03')).toEqual({ datePart: '2026-11-03' });
  });
});
