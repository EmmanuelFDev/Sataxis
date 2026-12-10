import { z } from 'zod';
import type { LogicalAccountRequirementPreview } from './approvalPreview';

export const logicalAccountRequirementStatus = z.enum([
  'MissingAccount', 'UnlinkedAccount', 'AmbiguousAccount', 'UnavailableRecipient', 'UnavailableDestination', 'ReusableAccount',
]);

export type LogicalAccountRequirementStatus = z.infer<typeof logicalAccountRequirementStatus>;


export type LogicalAccountRequirementDecision = {
  applicationId: string;
  connectorId: string;
  isReturn: boolean;
  previewVersion: string;
} & (
  | { mode: 'Automatic'; assignedUserId?: never; manualAccount?: never }
  | { mode: 'Deferred'; assignedUserId?: string; manualAccount?: never }
  | { mode: 'Manual'; manualAccount: ManualLogicalAccountDraft; assignedUserId?: never }
  | { mode: 'Reuse'; existingAccountId: string; assignedUserId?: never; manualAccount?: never }
);

export interface ManualLogicalAccountDraft {
  username: string;
  domain: string | null;
  notes: string | null;
  isPrivileged: boolean;
  isMainAccount: boolean;
  reason: string;
}

export const logicalAccountRequirementLabel: Record<LogicalAccountRequirementStatus, string> = {
  MissingAccount: 'Falta una Cuenta lógica',
  UnlinkedAccount: 'Falta definir la Cuenta receptora',
  AmbiguousAccount: 'Hay más de una Cuenta candidata',
  UnavailableRecipient: 'La Cuenta receptora requiere revisión',
  UnavailableDestination: 'El destino técnico requiere revisión',
  ReusableAccount: 'Hay una Cuenta compatible para reutilizar',
};

export function logicalAccountResolutionSummary(rows: LogicalAccountRequirementPreview[], decisions?: LogicalAccountRequirementDecision[]): string {
  if (!rows.length) return '';
  const lines = rows.flatMap(row => {
    const decision = decisions?.find(choice => choice.applicationId === row.applicationId
      && choice.connectorId === row.connectorId && choice.isReturn === row.isReturn
      && choice.previewVersion === row.previewVersion);
    const candidate = decision?.mode === 'Reuse' ? row.candidates?.find(candidate => candidate.accountId === decision.existingAccountId) : undefined;
    if ((row.status === 'ReusableAccount' || row.status === 'UnlinkedAccount')
      && row.automaticExistingLink && row.candidates?.length === 1 && candidate?.canLinkAutomatically) return [];
    const name = candidate ? candidate.domain ? `${candidate.domain}\\${candidate.username}` : candidate.username : row.proposedName;
    const resolution = row.status === 'UnavailableDestination' ? logicalAccountRequirementLabel[row.status]
      : decision?.mode === 'Reuse' ? `Reutilizar Cuenta existente: ${name}`
      : decision?.mode === 'Manual' ? `Crear Cuenta manualmente: ${decision.manualAccount.username}`
      : decision?.mode === 'Deferred' ? 'Diferir la resolución'
      : row.reusableAccountId ? `Reutilizar Cuenta existente: ${name}`
      : name ? `Crear Cuenta según la regla del Conector: ${name}` : row.nameIssue;
    return [[row.isReturn ? 'Retorno' : null, row.applicationName, row.connectorName,
      row.technicalConnectionName ? `Conexión Técnica: ${row.technicalConnectionName}` : null, resolution].filter(Boolean).join(' · ')];
  });
  if (!lines.length) return '';
  return ['Resolución de Cuentas receptoras', ...lines,
    'La creación o vinculación de la Cuenta conserva sus aprobaciones. Los accesos continúan después de resolverla.'].join('\n');
}
