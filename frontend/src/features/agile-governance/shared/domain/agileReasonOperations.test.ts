import { describe, expect, it } from 'vitest';
import { agileModelSaveOperations } from './agileReasonOperations';

describe('operaciones del guardado Agile', () => {
  it('usa sólo activación cuando únicamente cambia el estado', () => {
    expect(agileModelSaveOperations('Inactivo', 'Activo', ['status'])).toEqual(['Activate']);
  });

  it('consulta dos políticas cuando cambian estado y atributos', () => {
    expect(agileModelSaveOperations('Activo', 'Inactivo', ['status', 'name']))
      .toEqual(['UpdateAttributes', 'Deactivate']);
  });

  it('no marca atributos por un estado enviado sin cambio efectivo', () => {
    expect(agileModelSaveOperations('Activo', 'Activo', ['status'])).toEqual([]);
  });
});
