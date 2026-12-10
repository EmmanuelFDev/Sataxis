import type {
  WorkbenchDashboard,
  WorkerQueueMetrics,
} from '../types/dashboardApiTypes';
import type { DashboardExecutiveKpis } from '../types/dashboardViewModels';

/** Construye exclusivamente los seis indicadores ejecutivos del tablero. */
export function mapToExecutiveKpis(
  workbench: WorkbenchDashboard,
  workerQueue: WorkerQueueMetrics | null,
): DashboardExecutiveKpis {
  const totalPersons = workbench.people.totalPersons;
  const activePersons = workbench.people.activePersons;
  const inactivePersons = workbench.people.inactivePersons;

  const totalAccounts = workbench.access.accounts;
  const orphanAccounts = workbench.access.orphanAccounts;
  const assignedAccounts = Math.max(0, totalAccounts - orphanAccounts);

  const criticalDeviations = workbench.kpis.deviationsCritical;
  const openDeviations = workbench.kpis.deviationsOpen;

  const pendingVerifications = workbench.kpis.runsPendingVerification;
  const pendingRemediations = workbench.kpis.remediationsPending;
  const totalPendingActions = pendingVerifications + pendingRemediations;

  const workerQueueValue = workerQueue?.pending.toLocaleString('es-AR') ?? '—';
  const workerQueueDescription = workerQueue
    ? 'Tareas pendientes de procesamiento'
    : 'Sin información de la cola';

  const systemsWithoutOwner = workbench.dataQuality.systemsWithoutOwner;
  const totalGaps = systemsWithoutOwner;

  return {
    persons: {
      title: 'Identidades',
      value: totalPersons.toLocaleString('es-AR'),
      description: `${activePersons} activas · ${inactivePersons} inactivas`,
      to: '/persons',
    },
    accounts: {
      title: 'Cuentas',
      value: totalAccounts.toLocaleString('es-AR'),
      description: `${assignedAccounts.toLocaleString('es-AR')} asignadas · ${orphanAccounts.toLocaleString('es-AR')} sin asignar`,
      to: '/accounts',
    },
    criticalDeviations: {
      title: 'Desvíos pendientes',
      value: openDeviations.toLocaleString('es-AR'),
      description:
        openDeviations === 0
          ? 'Sin desvíos pendientes'
          : criticalDeviations === 0
            ? 'Todos de criticidad media o baja'
            : `${criticalDeviations.toLocaleString('es-AR')} requieren atención prioritaria`,
      badge:
        criticalDeviations > 0
          ? {
            label: `${criticalDeviations} ${criticalDeviations === 1 ? 'crítico' : 'críticos'}`,
            variant: 'danger',
          }
          : undefined,
      to: '/accessdeviations',
    },
    verificationAndRemediation: {
      title: 'Verificación y remediación',
      value: totalPendingActions.toLocaleString('es-AR'),
      description:
        totalPendingActions === 0
          ? 'Sin tareas pendientes'
          : `${pendingVerifications.toLocaleString('es-AR')} por verificar · ${pendingRemediations.toLocaleString('es-AR')} por remediar`,
    },
    workerQueue: {
      title: 'Cola del Worker',
      value: workerQueueValue,
      description: workerQueueDescription,
      to: '/worker-operations',
    },
    ownershipExceptions: {
      title: 'Sin responsables',
      value: totalGaps.toLocaleString('es-AR'),
      description: `${systemsWithoutOwner} sistemas`,
    },
  };
}
