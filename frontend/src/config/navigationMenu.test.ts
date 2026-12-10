import { expect, it } from 'vitest';
import { visibleNavigationGroups } from './navigationMenu';

it('conserva Inicio y omite las secciones sin destinos permitidos', () => {
  expect(visibleNavigationGroups({}).map(group => group.title)).toEqual(['Inicio']);
});

it('mantiene fuera de navegación los catálogos sin publicar aunque haya permisos', () => {
  const groups = visibleNavigationGroups({ 'sod-rules': true });
  expect(groups.map(group => group.title)).toEqual(['Inicio']);
});

it('oculta un subgrupo vacío aunque su sección tenga otro destino', () => {
  const groups = visibleNavigationGroups({ 'access-change-tasks': true });
  expect(groups[1]?.links?.map(item => item.key)).toEqual(['access-change-tasks']);
});

it('conserva un subgrupo con sólo los destinos permitidos', () => {
  const groups = visibleNavigationGroups({
    'access-approval-policy': true,
    'access-governance-policies': false,
  });
  expect(groups[1]?.links).toEqual([
    expect.objectContaining({
      key: 'governance-policies',
      links: [expect.objectContaining({ key: 'access-approval-policy' })],
    }),
  ]);
});
