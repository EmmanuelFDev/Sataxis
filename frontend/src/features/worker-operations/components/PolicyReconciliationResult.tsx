import { Link } from 'react-router-dom';
import { WorkerPill } from '@/shared/ui/WorkerPill/WorkerPill';
import { accessDeviationNavigation } from '@/features/access-deviations/domain/accessDeviationsNavigation';
import { accessRemediationTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import { readPolicyReconciliationResult } from '../domain/policyReconciliationResult';
import { translateStatus } from '../workerOperationsUtils';
import { logicalAccountRequirementLabel } from '@/shared/governed-operations/logicalAccountRequirement';

export function PolicyReconciliationResult({ value }: { value: string }) {
  const result = readPolicyReconciliationResult(value);
  if (!result) return null;
  return (
    <div className="flex flex-col gap-3">
      <p>{result.message}</p>
      <p className="text-secondary-color">
        Receptores evaluados: {result.evaluatedRecipients}. Tareas de acceso nuevas: {result.generatedTasks}.
        {' '}Tareas de identidad nuevas: {result.generatedIdentityTasks}.
        {' '}Tareas reutilizadas: {result.reusedTasks}. Receptores no disponibles: {result.missingRecipients}.
      </p>
      <div className='border border-soft p-2 px-3 mt-1  mb-1 rounded-xl bg-muted'>
        {result.physicalCoverage === 'NotApplicable'
          ? 'Sin destinos técnicos en el alcance'
          : 'Acceso físico sin verificar en esta evaluación'}
      </div>
      <div className="flex flex-wrap gap-2">
        {result.deviations.map((deviation) => {
          const requirement = deviation.logicalAccountRequirement;
          const targetCount = requirement ? requirement.grantRoleIds.length + requirement.grantPermissionIds.length : 0;
          return <WorkerPill key={deviation.deviationId} title={requirement
            ? `${targetCount} ${targetCount === 1 ? 'candidato de alta' : 'candidatos de alta'} · ${translateStatus(deviation.status)}`
            : `Incidencia: ${translateStatus(deviation.status)}`}>
            <Link
              {...accessDeviationNavigation(
                deviation.deviationId,
                deviation.deviationNumber,
              )}
            >
              {requirement ? `${logicalAccountRequirementLabel[requirement.status]} · ` : ''}
              Ir a incidencia {deviation.deviationNumber}
            </Link>
          </WorkerPill>;
        })}
        {result.tasks.map((task) => (
          <WorkerPill key={task.taskId} title={`${task.created ? 'Tarea nueva' : 'Tarea reutilizada'}: ${translateStatus(task.status)}`}>
            <Link
              {...accessRemediationTaskNavigation(task.taskId)}
            >
              {task.operation === 'Grant' ? 'Asignar' : task.operation === 'Revoke' ? 'Retirar' : 'Resolver identidad'}
              {' '}{task.targetName} · {task.created ? 'Nueva' : 'Reutilizada'}
            </Link>
          </WorkerPill>
        ))}
      </div>
    </div>
  );
}
