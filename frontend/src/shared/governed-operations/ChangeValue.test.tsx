// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, it } from 'vitest';
import { ChangeValue, changeValueItems } from './ChangeValue';
import type { ChangeValuePresentation } from './changeReview';

afterEach(cleanup);
const item = (key: string | null, name: string, value: string) => ({ key, text: name,
  properties: [{ label: 'Conector', value, valueType: 'Text' as const }], hasProtectedContent: false });

it('compara registros por clave, conserva homónimos y coloca el cambio antes de lo que no cambió', () => {
  const before: ChangeValuePresentation = { kind: 'Records', items: [item('a','Igual','AD'),item('b','Igual','SQL')] };
  const after: ChangeValuePresentation = { kind: 'Records', items: [item('b','Igual','SQL'),item('a','Igual','LDAP')] };
  expect(changeValueItems(after,before).map(row => [row.item.key,row.state])).toEqual([['a','Modified'],['b','Unchanged']]);
  render(<ChangeValue value="Texto conservado" presentation={after} opposite={before} label="Destinos" />);
  expect(screen.getByText('Modificado')).toBeTruthy();
  expect(screen.getByText('LDAP')).toBeTruthy(); expect(screen.getByText('SQL')).toBeTruthy();
});

it('no inventa diferencias por nombre ni por posición cuando faltan claves o se repiten', () => {
  const value: ChangeValuePresentation = { kind: 'Records', items: [item(null,'A;B · C','AD')] };
  expect(changeValueItems(value,value).every(row => row.state === '')).toBe(true);
  const repeated = { ...value, items: [item('a','Uno','AD'),item('a','Dos','SQL')] };
  expect(changeValueItems(repeated,repeated).every(row => row.state === '')).toBe(true);
});

it('mantiene el texto histórico opaco sin fragmentarlo cuando no hay presentación estructurada', () => {
  render(<ChangeValue value={'Nombre: A; B · C\nSegunda línea'} />);
  expect(document.body.textContent).toContain('Nombre: A; B · C\nSegunda línea');
  expect(screen.queryByRole('list')).toBeNull();
});
