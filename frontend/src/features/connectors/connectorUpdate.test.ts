import { expect, it } from 'vitest';
import { buildConnectorPatch } from './connectorUpdate';
import { emptyForm } from './connectorModel';
import { defaultMechanismOperation, newMechanism } from './connectorMechanisms';

it('el cambio descriptivo del Conector transporta Motivo sin cambiar configuración ni operaciones', () => {
  const before = { ...emptyForm, id: 'conector', code: 'CONN', name: 'Conector' };
  expect(buildConnectorPatch(before, { ...before, description: 'Descripción nueva', operationReason: 'Cambio solicitado' }, 'version'))
    .toEqual({ rowVersion: 'version', operationReason: 'Cambio solicitado', changes: { description: 'Descripción nueva' } });
});

it('el cambio de estado del Conector conserva una única intención', () => {
  const before = { ...emptyForm, id: 'conector', code: 'CONN', name: 'Conector', status: 'Active' };
  expect(buildConnectorPatch(before, { ...before, status: 'Inactive', operationReason: 'Finalizó su uso' }, 'version'))
    .toEqual({ rowVersion: 'version', operationReason: 'Finalizó su uso', changes: { status: 'Inactive' } });
});

it('compara mecanismos por ID y operaciones por tipo sin ocultar cambios ni duplicados', () => {
  const operations = [defaultMechanismOperation('Grant'), defaultMechanismOperation('Verify')];
  const first = { ...newMechanism('SqlCustomCommand'), operations };
  const second = newMechanism('SqlDatabaseRole');
  const before = { ...emptyForm, mechanisms: [first, second] };
  const reordered = { ...before, mechanisms: [second, { ...first, operations: [...operations].reverse() }] };
  expect(buildConnectorPatch(before, reordered, 'version')).toBeNull();
  expect(buildConnectorPatch(before, { ...reordered, description: 'Nuevo' }, 'version')?.changes).toEqual({ description: 'Nuevo' });
  expect(buildConnectorPatch(before, { ...before, mechanisms: [first, first] }, 'version')?.changes.configuration)
    .toHaveProperty('mechanisms', expect.arrayContaining([expect.objectContaining({ id: first.id }), expect.objectContaining({ id: first.id })]));
  expect(buildConnectorPatch(before, { ...before, mechanisms: [{ ...first, name: 'Otro nombre' }, second] }, 'version')?.changes)
    .toHaveProperty('configuration.mechanisms');
  expect(first.operations).toEqual(operations);
});
