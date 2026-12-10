import { describe, expect, it } from 'vitest';
import { buildPartialUpdate } from './partialUpdate';

describe('PATCH parcial', () => {
  it('envía sólo los subcampos cambiados y conserva listas como reemplazos completos', () => {
    const before = { configuration: { host: 'ldap.invalid', enabled: true, count: 7, optional: 'valor' as string | null }, items: ['uno', 'dos'] };
    const after = { configuration: { ...before.configuration, enabled: false, count: 0, optional: null }, items: ['dos'] };
    expect(buildPartialUpdate(before, after, 'version')).toEqual({ rowVersion: 'version', changes: {
      configuration: { enabled: false, count: 0, optional: null }, items: ['dos'],
    } });
    expect(before.configuration.optional).toBe('valor');
  });

  it('no convierte una propiedad ausente en borrado', () => {
    const before: { configuration: { host: string; domain?: string } } = { configuration: { host: 'ldap.invalid', domain: 'example.invalid' } };
    expect(buildPartialUpdate(before, { configuration: { host: 'nuevo.invalid' } }, 'version'))
      .toEqual({ rowVersion: 'version', changes: { configuration: { host: 'nuevo.invalid' } } });
    expect(buildPartialUpdate(before, before, 'version')).toBeNull();
    expect(buildPartialUpdate(before, { configuration: { host: 'ldap.invalid' } }, 'version')).toBeNull();
  });

  it('rechaza un valor undefined anidado y una versión ausente', () => {
    expect(() => buildPartialUpdate({ configuration: { name: 'valor' as string | undefined } },
      { configuration: { name: undefined } }, 'version')).toThrow('indefinido');
    expect(() => buildPartialUpdate({ name: 'a' }, { name: 'b' }, undefined)).toThrow('versión original');
  });

  it('rechaza undefined dentro de objetos nuevos y listas antes de serializar', () => {
    expect(() => buildPartialUpdate(
      { configuration: null as { host?: string; port: number } | null },
      { configuration: { host: undefined, port: 389 } }, 'version',
    )).toThrow('indefinido');
    expect(() => buildPartialUpdate({ ids: [] as (string | undefined)[] }, { ids: [undefined] }, 'version'))
      .toThrow('indefinido');
    expect(() => buildPartialUpdate({ items: [] as { id?: string }[] }, { items: [{ id: undefined }] }, 'version'))
      .toThrow('indefinido');
  });

  it('transporta Motivo como metadata sin crear cambios ficticios', () => {
    const before = { name: 'Anterior', rowVersion: 'original', operationReason: '' };
    const after = { name: 'Nuevo', rowVersion: 'distinta', operationReason: 'Motivo' };
    expect(buildPartialUpdate(before, after, 'original', 'Motivo')).toEqual({
      rowVersion: 'original', operationReason: 'Motivo', changes: { name: 'Nuevo' },
    });
    expect(buildPartialUpdate(before, { ...before, operationReason: 'Motivo' }, 'original', 'Motivo')).toBeNull();
    expect(buildPartialUpdate({ name: 'A' }, { name: 'B' }, 'original', null)).toEqual({
      rowVersion: 'original', operationReason: null, changes: { name: 'B' },
    });
  });
});
