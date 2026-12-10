import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { OrganizationUnit } from '../api/organizationUnitContracts';
import type { OrganizationUnitCompanyOption, OrganizationUnitPersonOption } from '../api/organizationUnitSchemas';

export function orderOrganizationUnits(rows: OrganizationUnit[], sort: ColumnSort | null,
  companies: ReadonlyMap<string, OrganizationUnitCompanyOption>,
  people: ReadonlyMap<string, OrganizationUnitPersonOption> = new Map()): OrganizationUnit[] {
  if (!sort) return rows;
  const values = (row: OrganizationUnit): string[] => {
    switch (sort.field) {
      case 'name': return [row.name, row.code];
      case 'typeName': return [row.typeName];
      case 'companyId': return [companies.get(row.companyId ?? '')?.name ?? ''];
      case 'responsiblePersonId': {
        const person = people.get(row.responsiblePersonId ?? '');
        return [person?.name ?? '', person?.code ?? ''];
      }
      case 'status': return [row.deletionPending ? 'Eliminación pendiente' : row.status === 'Active' ? 'Activo' : 'Inactivo'];
      default: return [];
    }
  };
  return [...rows].sort((left, right) => {
    if (sort.field === 'createdAt' || sort.field === 'updatedAt') {
      const first = Date.parse(left[sort.field] ?? '');
      const second = Date.parse(right[sort.field] ?? '');
      const missing = Number(!Number.isFinite(first)) - Number(!Number.isFinite(second));
      const compared = missing || (Number.isFinite(first) && Number.isFinite(second)
        ? (first - second) * (sort.direction === 'desc' ? -1 : 1) : 0);
      return compared || left.id.localeCompare(right.id);
    }
    const a = values(left);
    const b = values(right);
    for (let index = 0; index < a.length; index++) {
      const first = a[index].trim();
      const second = b[index].trim();
      const compared = Number(!first) - Number(!second)
        || first.localeCompare(second, 'es', { sensitivity: 'base', numeric: false }) * (sort.direction === 'desc' ? -1 : 1);
      if (compared) return compared;
    }
    return left.id.localeCompare(right.id);
  });
}
