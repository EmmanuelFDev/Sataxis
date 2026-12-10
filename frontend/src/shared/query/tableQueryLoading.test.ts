import { describe, expect, it } from 'vitest';
import { tableQueryLoading } from './tableQueryLoading';

describe('tableQueryLoading', () => {
  it('muestra el loader durante la carga inicial', () => {
    expect(tableQueryLoading({ isPending: true, isPlaceholderData: false })).toBe(true);
  });

  it('muestra el loader al cambiar la consulta mientras conserva un placeholder', () => {
    expect(tableQueryLoading({ isPending: false, isPlaceholderData: true })).toBe(true);
  });

  it('muestra el loader para un refresh solicitado por el usuario', () => {
    expect(tableQueryLoading({ isPending: false, isPlaceholderData: false }, true)).toBe(true);
  });

  it('conserva la tabla durante una revalidación silenciosa', () => {
    expect(tableQueryLoading({ isPending: false, isPlaceholderData: false })).toBe(false);
  });
});
