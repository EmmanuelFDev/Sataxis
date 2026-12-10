import { describe, expect, it } from 'vitest';
import {
  accessGovernancePolicyDraftSchema,
  emptyAccessGovernancePolicyDraft,
} from './accessGovernancePolicyModel';

describe('accessGovernancePolicyDraftSchema', () => {
  it('devuelve una causa de dominio y nunca Required para un nivel incompleto', () => {
    const result = accessGovernancePolicyDraftSchema.safeParse({
      ...emptyAccessGovernancePolicyDraft,
      code: 'POLITICA-PRUEBA',
      name: 'Política de prueba',
      requiredApprovalCount: 1,
      approvalLevels: [{ label: 'Nivel incompleto' }],
    });

    expect(result.success).toBe(false);
    if (result.success) return;
    expect(result.error.issues.map(issue => issue.message)).toContain(
      'El nivel no identifica correctamente al usuario o grupo seleccionado.',
    );
    expect(result.error.issues.map(issue => issue.message)).not.toContain('Required');
  });

  it('asocia la falta de niveles con el editor de aprobadores', () => {
    const result = accessGovernancePolicyDraftSchema.safeParse({
      ...emptyAccessGovernancePolicyDraft,
      code: 'POLITICA-PRUEBA',
      name: 'Política de prueba',
      requiredApprovalCount: 1,
      approvalLevels: [],
    });

    expect(result.success).toBe(false);
    if (!result.success) {
      expect(result.error.issues).toContainEqual(expect.objectContaining({
        path: ['approvalLevels'],
        message: 'Seleccioná un aprobador en cada nivel.',
      }));
    }
  });

  it('rechaza el mismo usuario en más de un nivel aunque cambie la capitalización', () => {
    const approverId = 'B8E64FD7-988D-45F6-9405-96FC81BCB6BB';
    const result = accessGovernancePolicyDraftSchema.safeParse({
      ...emptyAccessGovernancePolicyDraft,
      code: 'POLITICA-PRUEBA',
      name: 'Política de prueba',
      requiredApprovalCount: 2,
      approvalLevels: [
        { userId: approverId.toLowerCase(), groupId: null, label: 'Aprobador' },
        { userId: approverId, groupId: null, label: 'Aprobador' },
      ],
    });

    expect(result.success).toBe(false);
    if (!result.success) {
      expect(result.error.issues).toContainEqual(expect.objectContaining({
        path: ['approvalLevels'],
        message: 'El mismo usuario no puede asignarse a más de un nivel.',
      }));
    }
  });

  it('permite repetir un grupo y combinarlo con un usuario individual', () => {
    const groupId = 'B8E64FD7-988D-45F6-9405-96FC81BCB6BB';
    const approvalLevels = [
      { userId: null, groupId, label: 'Aprobadores' },
      { userId: '11111111-1111-4111-8111-111111111111', groupId: null, label: 'Ana' },
      { userId: null, groupId: groupId.toLowerCase(), label: 'Aprobadores' },
    ];
    const result = accessGovernancePolicyDraftSchema.safeParse({
      ...emptyAccessGovernancePolicyDraft,
      code: 'GRUPO-REUTILIZADO', name: 'Grupo reutilizado',
      requiredApprovalCount: 3, approvalLevels,
    });

    expect(result.success).toBe(true);
    if (result.success) expect(result.data.approvalLevels).toEqual(approvalLevels);
  });

  it('rechaza más de diez niveles de aprobación', () => {
    const result = accessGovernancePolicyDraftSchema.safeParse({
      ...emptyAccessGovernancePolicyDraft,
      code: 'POLITICA-PRUEBA',
      name: 'Política de prueba',
      requiredApprovalCount: 11,
      approvalLevels: Array.from({ length: 11 }, (_, index) => ({
        userId: `11111111-1111-4111-8111-${String(index + 1).padStart(12, '0')}`,
        groupId: null,
        label: `Aprobador ${index + 1}`,
      })),
    });

    expect(result.success).toBe(false);
    if (!result.success) {
      expect(result.error.issues).toContainEqual(expect.objectContaining({
        path: ['approvalLevels'],
        message: 'Podés configurar hasta 10 niveles de aprobación.',
      }));
    }
  });
});
