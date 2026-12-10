import { describe, expect, it } from 'vitest';
import type { ApprovalPreview, LogicalAccountRequirementPreview } from './approvalPreview';
import { logicalAccountResolutionSummary, type LogicalAccountRequirementDecision } from './logicalAccountRequirement';
import { formalAssignmentConfirmation } from '@/features/persons/organization/domain/formalAssignmentConfirmation';

const candidate = { accountId: 'account', username: 'ana', domain: 'BANCO', canLinkAutomatically: true };
const base: LogicalAccountRequirementPreview = {
  applicationId: 'app', applicationName: 'Aplicación existente', connectorId: 'connector', connectorName: 'Conector exacto',
  technicalConnectionId: 'connection', technicalConnectionName: 'Conexión exacta',
  effectiveAt: '2030-01-01T12:00:00Z', isReturn: false, status: 'ReusableAccount',
  proposedName: 'ana', nameIssue: null, previewVersion: 'version', reusableAccountId: 'account',
  candidates: [candidate], automaticExistingLink: true,
};
const reuse: LogicalAccountRequirementDecision = {
  applicationId: base.applicationId, connectorId: base.connectorId, isReturn: base.isReturn,
  previewVersion: base.previewVersion, mode: 'Reuse', existingAccountId: candidate.accountId,
};

it('omite las reutilizaciones automáticas y deja exactamente la confirmación normal', () => {
  const rows = Array.from({ length: 8 }, (_, index) => ({ ...base, applicationId: `app-${index}`, previewVersion: `version-${index}` }));
  const choices = rows.map(row => ({ ...reuse, applicationId: row.applicationId, previewVersion: row.previewVersion }));
  expect(logicalAccountResolutionSummary(rows, choices)).toBe('');
  expect(formalAssignmentConfirmation({ flows: [], logicalAccountRequirements: rows }, 'Confirmación normal.', choices))
    .toBe('Confirmación normal.');
});

it('conserva la confirmación normal y sus aprobadores al omitir la Cuenta automática', () => {
  const preview: ApprovalPreview = { logicalAccountRequirements: [base], flows: [{
    operation: 'Mover Posición', policy: 'Aprobar el traslado', configuredLevelCount: 1, requiredDecisionCount: 1,
    allowMultipleFunctions: false, issue: null,
    assignees: [{ level: 1, label: 'Responsable de destino', username: 'supervisor', personName: 'Persona Responsable', group: null }],
  }] };
  const message = formalAssignmentConfirmation(preview, 'Confirmación normal.', [reuse]);
  expect(message).toContain('Confirmación normal.');
  expect(message).toContain('Requiere aprobación: supervisor (Persona Responsable)');
  expect(message).not.toContain('Resolución de Cuentas receptoras');
});

it('omite también la reutilización automática del retorno', () => {
  expect(logicalAccountResolutionSummary([{ ...base, isReturn: true }], [{ ...reuse, isReturn: true }])).toBe('');
});

it('en un caso mixto conserva sólo el destino que exige una decisión', () => {
  const missing: LogicalAccountRequirementPreview = { ...base, applicationId: 'missing', applicationName: 'Aplicación pendiente',
    previewVersion: 'missing-version', status: 'MissingAccount', reusableAccountId: null, candidates: [], automaticExistingLink: false };
  const deferred: LogicalAccountRequirementDecision = { applicationId: missing.applicationId, connectorId: missing.connectorId,
    isReturn: false, previewVersion: missing.previewVersion, mode: 'Deferred', assignedUserId: 'operator' };
  const message = logicalAccountResolutionSummary([base, missing], [reuse, deferred]);
  expect(message).toContain('Aplicación pendiente');
  expect(message).toContain('Diferir la resolución');
  expect(message).not.toContain('Aplicación existente');
});

describe('conserva la información cuando no hay una reutilización automática segura', () => {
  it.each([
    { label: 'política explícita', row: { ...base, automaticExistingLink: false }, choice: reuse },
    { label: 'candidata no automatizable', row: { ...base, candidates: [{ ...candidate, canLinkAutomatically: false }] }, choice: reuse },
    { label: 'varias candidatas', row: { ...base, candidates: [candidate, { ...candidate, accountId: 'second' }] }, choice: reuse },
    { label: 'otra Cuenta seleccionada', row: base, choice: { ...reuse, existingAccountId: 'second' } },
    { label: 'otra Aplicación', row: base, choice: { ...reuse, applicationId: 'other' } },
    { label: 'otro Conector', row: base, choice: { ...reuse, connectorId: 'other' } },
    { label: 'otra transición', row: base, choice: { ...reuse, isReturn: true } },
    { label: 'versión desactualizada', row: base, choice: { ...reuse, previewVersion: 'stale' } },
  ])('$label', ({ row, choice }) => {
    expect(logicalAccountResolutionSummary([row], [choice])).toContain('Resolución de Cuentas receptoras');
  });

  it('no oculta una previsualización sin decisión aceptada', () => {
    expect(logicalAccountResolutionSummary([base])).toContain('Resolución de Cuentas receptoras');
  });

  it.each(['UnavailableDestination', 'UnavailableRecipient', 'MissingAccount', 'AmbiguousAccount'] as const)('no oculta %s', status => {
    expect(logicalAccountResolutionSummary([{ ...base, status }], [reuse])).toContain('Resolución de Cuentas receptoras');
  });

  it.each([
    { applicationId: base.applicationId, connectorId: base.connectorId, isReturn: false,
      previewVersion: base.previewVersion, mode: 'Deferred', assignedUserId: 'operator' },
    { applicationId: base.applicationId, connectorId: base.connectorId, isReturn: false,
      previewVersion: base.previewVersion, mode: 'Automatic' },
    { applicationId: base.applicationId, connectorId: base.connectorId, isReturn: false,
      previewVersion: base.previewVersion, mode: 'Manual', manualAccount: {
        username: 'cuenta-manual', domain: null, notes: null, isPrivileged: false, isMainAccount: false, reason: 'Alta manual',
      } },
  ] satisfies LogicalAccountRequirementDecision[])('no oculta una elección $mode', choice => {
    expect(logicalAccountResolutionSummary([base], [choice])).toContain('Resolución de Cuentas receptoras');
  });
});
