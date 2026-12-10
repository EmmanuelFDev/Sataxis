import { describe, expect, it } from 'vitest';
import { personFormSchema } from './personFormSchema';

describe('Límites del perfil de Persona', () => {
  it.each(['firstName', 'lastName'] as const)('conserva y valida los 256 caracteres de %s', field => {
    const value = 'á'.repeat(256);
    expect(personFormSchema.shape[field].parse(value)).toBe(value);
    const draft = `${value}x`;
    expect(personFormSchema.shape[field].safeParse(draft).success).toBe(false);
    expect(draft).toHaveLength(257);
  });

  it('admite un correo de 320 caracteres y rechaza un carácter adicional', () => {
    const email = `${'u'.repeat(64)}@${['a'.repeat(63), 'b'.repeat(63), 'c'.repeat(63), 'd'.repeat(59), 'com'].join('.')}`;
    expect(email).toHaveLength(320);
    expect(personFormSchema.shape.email.parse(email)).toBe(email);
    expect(personFormSchema.shape.email.safeParse(`u${email}`).success).toBe(false);
  });
});
