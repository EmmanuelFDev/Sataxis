import { describe, expect, it } from 'vitest';
import {
  classifyAdditionalLaborRoleBucket,
  classifyAgileAssignmentBucket,
  classifyAgileRoleConfigurationBucket,
  partitionTemporalRelations,
} from './temporalRelationBucket';

const NOW = Date.parse('2026-11-20T12:00:00Z');

describe('temporalRelationBucket', () => {
  it('classifies Agile assignments into current, scheduled and history', () => {
    const active = {
      status: 'Activo',
      validFrom: '2026-01-01T00:00:00Z',
      validTo: '2027-01-01T00:00:00Z',
      governedOperations: [],
    };
    const scheduled = {
      status: 'Activo',
      validFrom: '2026-12-01T00:00:00Z',
      validTo: '2027-01-01T00:00:00Z',
      governedOperations: [],
    };
    const expired = {
      status: 'Activo',
      validFrom: '2025-01-01T00:00:00Z',
      validTo: '2026-01-01T00:00:00Z',
      governedOperations: [],
    };
    const removed = {
      status: 'Removido',
      validFrom: '2026-01-01T00:00:00Z',
      validTo: null,
      governedOperations: [],
    };
    const noOverlap = {
      status: 'Activo',
      validFrom: '2026-01-01T00:00:00Z',
      validTo: null,
      effectiveValidity: { hasOverlap: false, validFrom: null, validTo: null },
      governedOperations: [],
    };

    expect(classifyAgileAssignmentBucket(active, NOW)).toBe('current');
    expect(classifyAgileAssignmentBucket(scheduled, NOW)).toBe('scheduled');
    expect(classifyAgileAssignmentBucket(expired, NOW)).toBe('history');
    expect(classifyAgileAssignmentBucket(removed, NOW)).toBe('history');
    expect(classifyAgileAssignmentBucket(noOverlap, NOW)).toBe('history');
  });

  it('classifies Agile role configurations into current, scheduled and history', () => {
    const partitioned = partitionTemporalRelations(
      [
        { id: '1', status: 'Activo', validFrom: null, validTo: null, governedOperations: [] },
        { id: '2', status: 'Activo', validFrom: '2026-12-10T00:00:00Z', validTo: null, governedOperations: [] },
        { id: '3', status: 'Activo', validFrom: '2025-01-01T00:00:00Z', validTo: '2026-06-01T00:00:00Z', governedOperations: [] },
        { id: '4', status: 'Inactivo', validFrom: null, validTo: null, governedOperations: [] },
      ],
      item => classifyAgileRoleConfigurationBucket(item, NOW),
    );

    expect(partitioned.current.map(x => x.id)).toEqual(['1']);
    expect(partitioned.scheduled.map(x => x.id)).toEqual(['2']);
    expect(partitioned.history.map(x => x.id)).toEqual(['3', '4']);
  });

  it('classifies additional labor roles into current, scheduled and history', () => {
    expect(classifyAdditionalLaborRoleBucket({ normalizedStatus: 'Current', validFrom: '2026-01-01T00:00:00Z', validTo: null }, NOW)).toBe('current');
    expect(classifyAdditionalLaborRoleBucket({ normalizedStatus: 'Current', validFrom: '2026-12-01T00:00:00Z', validTo: null }, NOW)).toBe('scheduled');
    expect(classifyAdditionalLaborRoleBucket({ normalizedStatus: 'Closed', validFrom: '2026-01-01T00:00:00Z', validTo: null }, NOW)).toBe('history');
  });
});
