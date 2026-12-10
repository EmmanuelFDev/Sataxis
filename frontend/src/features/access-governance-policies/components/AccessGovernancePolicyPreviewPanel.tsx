import type {
  AccessGovernancePolicyPreview,
  EffectiveAccessGovernanceRequirements,
} from '../domain/accessGovernancePolicyModel';

function requirementsText(requirements: EffectiveAccessGovernanceRequirements) {
  return `${requirements.requiredApprovalCount} aprobación(es) · Evidencia: ${requirements.requiresEvidence ? 'sí' : 'no'}`;
}

interface AccessGovernancePolicyPreviewPanelProps {
  preview: AccessGovernancePolicyPreview;
  stale: boolean;
}

/**
 * Presentación aislada del contrato de vista previa actual.
 * Su utilidad y diseño se revisarán en una etapa posterior sin volver a acoplarla al formulario.
 */
export function AccessGovernancePolicyPreviewPanel({
  preview,
  stale,
}: AccessGovernancePolicyPreviewPanelProps) {
  return (
    <section className="enterpriseInnerPanel">
      <h3>Impacto de la política</h3>
      <span className="stateChip">
        {preview.matchingTechnicalRoleCount + preview.matchingTechnicalPermissionCount} destinos
      </span>
      {stale && <p>La configuración cambió después de la vista previa. Volvé a previsualizar para ver datos actuales.</p>}
      {preview.warnings.map(warning => (
        <p key={warning.code}><strong>Advertencia:</strong> {warning.message}</p>
      ))}
      <p><strong>Destinos:</strong> {preview.matchingTechnicalRoleCount} Rol(es) Técnico(s) y {preview.matchingTechnicalPermissionCount} Permiso(s) Técnico(s).</p>
      <p><strong>Superposiciones:</strong> {preview.overlappingPolicies.length
        ? preview.overlappingPolicies.map(policy => `${policy.code} · ${policy.name}`).join(', ')
        : 'Ninguna política activa.'}</p>
      <div className="compactEnterpriseTable">
        <table>
          <thead><tr><th>Operación</th><th>Requisitos actuales</th><th>Requisitos propuestos</th></tr></thead>
          <tbody>
            <tr><td>Asignación</td><td>{requirementsText(preview.currentGrantRequirements)}</td><td>{requirementsText(preview.proposedGrantRequirements)}</td></tr>
            <tr><td>Revocación</td><td>{requirementsText(preview.currentRevokeRequirements)}</td><td>{requirementsText(preview.proposedRevokeRequirements)}</td></tr>
          </tbody>
        </table>
      </div>
      {preview.sampleTargets.length > 0 && (
        <p><strong>Muestra:</strong> {preview.sampleTargets.map(target => `${target.targetType}: ${target.code} · ${target.name}`).join(', ')}</p>
      )}
    </section>
  );
}
