import { useCompanyOptionsQuery } from '../hooks/useCompanyOptionsQuery';
import type { EntityId } from '@/shared/entityId';

export interface CompanyCellProps {
  companyId?: EntityId | null;
  className?: string;
  fallbackText?: string;
}

export function CompanyCell({
  companyId,
  className = '',
  fallbackText = 'Sin empresa específica',
}: CompanyCellProps) {
  const { companyMap, isLoading } = useCompanyOptionsQuery();

  if (!companyId) {
    return <span className={`text-primary-color text-normal font-normal text-sm ${className}`}>{fallbackText}</span>;
  }

  const company = companyMap.get(companyId);
  if (!company) {
    if (isLoading) {
      return <span className={`text-slate-400 text-sm animate-pulse ${className}`}>Cargando...</span>;
    }
    return <span className={`text-secondary-color text-normal font-normal ${className}`}>Empresa no disponible</span>;
  }

  return <span className={`text-primary-color text-normal font-normal text-sm ${className}`}>{company.name}</span>;
}

export default CompanyCell;
