import { Link } from 'react-router-dom';
import { ExternalLink } from 'lucide-react';
import { accessModelChangeTaskNavigation, accessRemediationTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import type { ExecutionQueueTaskReferenceDto } from '../api/workerOperations.dto';

export function resolveWorkerOperationalTaskLink(
  reference?: ExecutionQueueTaskReferenceDto | null,
  purpose: 'task' | 'blocker' = 'task',
) {
  if (!reference || (purpose === 'blocker' && reference.isOrigin)) return null;
  const target = reference.kind === 'ModelChange' ? accessModelChangeTaskNavigation(reference.id)
    : reference.kind === 'AccessRemediation' ? accessRemediationTaskNavigation(reference.id) : null;
  if (!target) return null;
  const label = purpose === 'blocker' ? 'Abrir tarea bloqueante'
    : `Abrir tarea de ${reference.kind === 'ModelChange' ? 'cambio' : 'acceso'}${reference.isOrigin ? ' de origen' : ''}`;
  return { ...target, label };
}

export function WorkerOperationalTaskLink({ reference, purpose = 'task' }: {
  reference?: ExecutionQueueTaskReferenceDto | null;
  purpose?: 'task' | 'blocker';
}) {
  const resolved = resolveWorkerOperationalTaskLink(reference, purpose);
  if (!resolved) return null;
  const { label, ...target } = resolved;
  return <Link {...target} className="inline-flex items-center gap-1 text-sm text-primary-color hover:underline">
    <ExternalLink className="size-3.5 shrink-0" aria-hidden="true" />{label}
  </Link>;
}
