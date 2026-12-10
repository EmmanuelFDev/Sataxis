import { describe, expect, it } from 'vitest';
import { savePositionRequestSchema } from '../api/positionSchemas';
import { positionFormSchema } from './positionFormSchema';

const validPosition = {
  code: 'POS-01',
  name: 'Analista de seguridad',
  description: '',
  criticality: 'Medium',
  status: 'Active',
  laborRoleIds: [],
  reason: '',
};

describe.each([
  ['formulario', positionFormSchema],
  ['solicitud', savePositionRequestSchema],
] as const)('Límites de Posición: %s', (_label, schema) => {
  it.each([
    ['code', 64],
    ['name', 180],
  ] as const)('acepta el límite de %s y rechaza un carácter adicional', (field, limit) => {
    const atLimit = { ...validPosition, [field]: 'á'.repeat(limit) };
    expect(schema.safeParse(atLimit).success).toBe(true);

    const tooLong = { ...atLimit, [field]: `${atLimit[field]}x` };
    const result = schema.safeParse(tooLong);
    expect(result.success).toBe(false);
    if (!result.success) {
      expect(result.error.issues).toEqual(expect.arrayContaining([
        expect.objectContaining({ path: [field], message: expect.stringContaining(String(limit)) }),
      ]));
    }
    expect(tooLong[field]).toHaveLength(limit + 1);
  });
});
