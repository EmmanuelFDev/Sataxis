import { useResourcePermission } from '@/features/auth/AuthContext';
import { useMemo } from 'react';
import type { ResponsibleScope } from '../domain/types/responsibleTypes';

export function useCanReadResponsibles() {
  const people = useResourcePermission('Person.Read');
  const positions = useResourcePermission('Position.Read');
  const platforms = useResourcePermission('TechnicalPlatform.Read');
  const applications = useResourcePermission('BusinessApplication.Read');
  return people && positions && platforms && applications;
}

export function useResponsibleEditPermissions(): Readonly<Record<ResponsibleScope, boolean>> {
  const positions = useResourcePermission('Position.UpdateAttributes');
  const platforms = useResourcePermission('TechnicalPlatform.UpdateAttributes');
  const applications = useResourcePermission('BusinessApplication.UpdateAttributes');
  return useMemo(() => ({
    'Posición laboral': positions,
    'Plataforma Técnica': platforms,
    'Aplicación': applications,
  }), [positions, platforms, applications]);
}
