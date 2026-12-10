import type { Person } from '../domain/types/personTypes';

export function personTableTestData(id: string, firstName = 'Ana'): Person {
  return {
    id, firstName, lastName: 'López', visibleName: `${firstName} López`, fullName: `${firstName} López`,
    employeeNumber: `LEG-${id}`, email: 'ana@example.test', documentNumber: null,
    employmentType: 'Employee', employmentStatus: 'Active', hireDate: null, terminationDate: null,
    companyId: null, costCenterId: null, notes: '',
    primaryPosition: { id: 'position-1', name: 'Posición principal global' },
    createdAt: '2026-10-10T00:00:00Z', createdBy: null, updatedAt: null, updatedBy: null,
    deletedAt: null, deletedBy: null, isDeleted: false, deletionPending: false, deletionTaskId: null,
    governedOperations: [], pendingOperations: [], rowVersion: 'AAAAAAAAB9E=',
  };
}
