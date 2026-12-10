import { describe, expect, it } from 'vitest';
import { reportTemplates } from './reportCatalogDefinitions';
import { filtersForTemplate } from './reportCatalogModel';

describe('Personal por rol laboral y ámbito funcional', () => {
  it('expone todos los campos funcionales producidos por el contrato del reporte', () => {
    const template = reportTemplates.find(item => item.code === 'ORG_PERSONNEL_BY_POSITION');

    expect(template).toBeDefined();
    expect(template!.columns.map(column => column.key)).toEqual([
      'legajo', 'persona', 'email', 'empresa', 'sucursal', 'unidad_organizativa',
      'tipo_unidad_organizativa', 'centro_costo', 'posicion_principal', 'responsable_posicion_principal',
      'responsables_posiciones_laborales', 'posiciones_laborales',
      'roles_laborales', 'cuentas', 'estado_laboral',
      'alta', 'baja', 'relaciones_completas',
    ]);
    expect(template!.quickSearchFilter).toBe('persona');
    expect(template!.filters.filter(filter => filter.type === 'person').map(filter => filter.name))
      .toEqual(['person_public_id']);
    expect(template!.filters.filter(filter => filter.type === 'organization-unit').map(filter => filter.name))
      .toEqual(['organization_unit_public_id']);
    expect(filtersForTemplate(template!, { persona: 'García' }, '').persona).toBe('García');
  });
});
