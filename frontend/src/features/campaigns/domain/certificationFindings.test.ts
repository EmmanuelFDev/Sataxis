import { describe, expect, it } from 'vitest';
import type { CertificationAccessDeviationDto } from '@/features/certification-process/domain/certificationExecution.types';
import {
  buildCertificationFindings,
  EMPTY_FINDING_FILTERS,
  filterCertificationFindings,
} from './certificationFindings';

function finding(applicationPublicId: string): CertificationAccessDeviationDto {
  return {
    id: '10000000-0000-0000-0000-000000000001',
    itemId: '20000000-0000-0000-0000-000000000001',
    deviationNumber: 'DES-1',
    type: 'Excess',
    status: 'Open',
    severity: 'High',
    description: 'Acceso excedente',
    recommendation: 'Revocar',
    personId: 1,
    accountId: 2,
    technicalPlatformId: 3,
    businessApplicationId: 42,
    businessApplicationPublicId: applicationPublicId,
    technicalPermissionId: 4,
    personPublicId: '40000000-0000-0000-0000-000000000001',
    personDisplayName: 'Persona',
    employeeNumber: '1',
    accountName: 'cuenta',
    technicalPlatformName: 'Plataforma',
    applicationName: 'Aplicación',
    permissionName: 'Permiso',
    findingType: 'Excess',
    justification: 'Acceso excedente',
    technicalRoleId: null,
    roleName: '',
    createdAt: null,
    updatedAt: null,
    dueDate: null,
    accessDisplayName: 'Permiso',
    accessCode: 'PERMISO',
  };
}

describe('filterCertificationFindings', () => {
  it('conserva las etiquetas y los códigos del contrato paginado de Desvíos', () => {
    const input = { ...finding('app'), type: 'MissingRequiredAccess', findingType: 'MissingRequiredAccess',
      recommendation: 'Investigate',
      description: 'Esperado por FormalPositionRole: Unidad; DirectAssignment: permiso; Código DirectAssignment: externo.' };
    const row = buildCertificationFindings([input], [{ certificationItemId: input.itemId, accessKind: 'TechnicalPermission' }])[0];
    expect(row).toMatchObject({ category: 'access', criticalityLabel: 'Alta', statusLabel: 'Abierto',
      resultTitle: 'Acceso faltante: Permiso (PERMISO)', recommendationLabel: 'Investigar',
      explanation: 'Esperado por posición y rol laboral: Unidad; asignación directa: permiso; Código DirectAssignment: externo.' });
    expect(row.searchText).toContain('desvios de accesos');
  });

  it.each(['ForbiddenAccess', 'OrphanAccount'])('conserva la presentación actual de Cuenta y el riesgo aceptado: %s', type => {
    const input = { ...finding('app'), type, findingType: type, status: 'AcceptedRisk', severity: 'None', accessDisplayName: '', recommendation: '' };
    const row = buildCertificationFindings([input], [{ certificationItemId: input.itemId, accessKind: 'PlatformAccount' }])[0];
    expect(row).toMatchObject({ category: 'account', criticalityLabel: 'Sin criticidad', statusLabel: 'Riesgo aceptado',
      resultTitle: 'Desvío de Cuenta: cuenta', recommendationLabel: 'Revisar el desvío y su evidencia.' });
  });

  it('conserva el tipo sin identificar y los estados desconocidos', () => {
    const input = { ...finding('app'), type: 'MissingRequiredAccess', findingType: 'MissingRequiredAccess', status: 'EstadoNuevo' };
    const row = buildCertificationFindings([input], [{ certificationItemId: input.itemId, accessKind: 'Tipo histórico' }])[0];
    expect(row).toMatchObject({ category: 'unresolved', statusLabel: 'EstadoNuevo', resultTitle: 'Elemento faltante: Permiso' });
  });

  it('compara la aplicación por publicId y no por la clave numérica interna', () => {
    const publicId = '30000000-0000-0000-0000-000000000001';
    const rows = buildCertificationFindings([finding(publicId)], []);

    expect(filterCertificationFindings(rows, { ...EMPTY_FINDING_FILTERS, application: publicId }, '')).toHaveLength(1);
    expect(filterCertificationFindings(rows, { ...EMPTY_FINDING_FILTERS, application: '42' }, '')).toHaveLength(0);
  });

  it('filtra una Identidad por su publicId', () => {
    const row = finding('30000000-0000-0000-0000-000000000001');
    const rows = buildCertificationFindings([row], []);

    expect(filterCertificationFindings(rows, { ...EMPTY_FINDING_FILTERS, person: row.personPublicId! }, ''))
      .toHaveLength(1);
    expect(filterCertificationFindings(rows, { ...EMPTY_FINDING_FILTERS, person: '50000000-0000-0000-0000-000000000001' }, ''))
      .toHaveLength(0);
  });
});
