// @vitest-environment jsdom
import { renderToStaticMarkup } from 'react-dom/server';
import { expect, it } from 'vitest';
import type { TechnicalAccessItem } from './technicalAccessTypes';
import { toPermissionSelectorItem } from './TechnicalPermissionListSelector';
import { toRoleSelectorItem } from './TechnicalRoleListSelector';

const item: TechnicalAccessItem = {
  id: '00000000-0000-4000-8000-000000000001',
  code: 'SATCS_USUARIO_NORMAL',
  name: 'SATCS - Usuario Normal',
  description: '',
  status: 'Inactive',
  criticality: 'Medium',
  connectorName: 'SQL SATCS',
  applicationName: 'SATCS',
  kind: 'Permission',
};

it.each([
  ['Permiso', toPermissionSelectorItem],
  ['Rol', toRoleSelectorItem],
])('el selector de %s permite buscar por código y marca vínculos inactivos', (_, mapItem) => {
  const row = mapItem(item, new Set(), '');
  expect(row.secondaryText).toContain(item.code);
  expect(renderToStaticMarkup(<>{row.statusIndicator}</>)).toContain('Inactivo');
  expect(row.disabled).toBe(false);
});
