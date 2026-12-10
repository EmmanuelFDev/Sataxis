import { Pill } from '@/shared/ui/Pill/Pill';
import { formatResult, severityLabels } from '../auditModel';

function resultGlow(result: string) {
  if (result === 'Success') return 'success';
  if (result === 'Failed') return 'danger';
  if (result === 'Warning') return 'warning';
  return 'neutral';
}

function severityGlow(severity?: string) {
  if (severity === 'C' || severity === 'E') return 'danger';
  if (severity === 'S' || severity === 'W') return 'warning';
  return 'info';
}

export function AuditSeverityPill({ severity }: { severity?: string }) {
  return (
    <Pill size="xs" variant="slate" showIcon glowColor={severityGlow(severity)}>
      {severityLabels[severity ?? 'I'] ?? severity ?? 'Informativo'}
    </Pill>
  );
}

export function AuditResultPill({ result }: { result: string }) {
  return (
    <Pill size="xs" variant="slate" showIcon glowColor={resultGlow(result)}>
      {formatResult(result)}
    </Pill>
  );
}
