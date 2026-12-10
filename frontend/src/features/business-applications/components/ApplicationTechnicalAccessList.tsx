import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { useMemo, useState, type ReactNode } from 'react';
import { SelectorSearchInput } from '@/shared/ui/ItemListSelector/SelectorSearchInput';
import { SelectorItemRow } from '@/shared/ui/ItemListSelector';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { ItemListOrEmpty } from '@/shared/ui/ItemListOrEmpty';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import type { SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill';
import { entityOperationMetadataSchema, visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { Button } from '@/components/ui/button';
import { ExternalLink, MoreHorizontal, Pencil, Plus, Trash2 } from 'lucide-react';
import { useNavigate } from 'react-router-dom';
import { governedWorkActiveOf, valueOf } from '../domain/businessApplicationModel';
import { t, type AnyRecord } from '@/utils/display';
import { useApplicationTechnicalAccessInfiniteQuery, type ApplicationTechnicalAccessKind } from '../hooks/useApplicationTechnicalAccessInfiniteQuery';
import { entityListNavigation, entityNavigationTarget } from '@/shared/navigation/entityListNavigation';

export function ApplicationTechnicalAccessList({ applicationId, kind, items, label, subtitle, addLabel, readOnly, onAdd, onEdit, onDelete, secondaryText, renderDetails }: {
  applicationId?: string;
  kind: ApplicationTechnicalAccessKind;
  items: AnyRecord[]; label: string; readOnly: boolean;
  subtitle: string; addLabel: string; onAdd: () => void;
  onEdit: (item: AnyRecord) => void; onDelete: (item: AnyRecord) => void;
  secondaryText: (item: AnyRecord) => string; renderDetails: (item: AnyRecord) => ReactNode;
}) {
  const navigate = useNavigate();
  const [search, setSearch] = useState('');
  const permissions = useCatalogPermissions(kind === 'technicalroles' ? 'TechnicalRole' : 'TechnicalPermission');
  const canComposeRole = useResourcePermission('TechnicalRole.ChangeTechnicalComposition');
  const canEdit = permissions.update || kind === 'technicalroles' && canComposeRole;
  const query = useApplicationTechnicalAccessInfiniteQuery({ kind,
    businessApplicationId: permissions.read ? applicationId : undefined, search });
  const detailsById = useMemo(() => new Map(items.map(item => [String(item.id), item])), [items]);
  const rows = useMemo(() => {
    const source = applicationId ? query.data : items;
    return source.map(item => {
      const detail = detailsById.get(String(item.id));
      if (!detail) return item;
      return {
        ...item,
        ...detail,
        governedOperations: item.governedOperations,
        pendingOperations: item.pendingOperations,
        modelChangeTaskId: item.modelChangeTaskId,
      };
    });
  }, [applicationId, detailsById, items, query.data]);

  if (!permissions.read) return <p role="status" className="p-3 text-sm text-secondary-color">No tenés permiso para consultar este catálogo.</p>;
  return <AssignmentSectionLayout title={label} subtitle={subtitle} className="h-full min-h-0 flex-1 overflow-hidden"
    headerRight={permissions.create && <Button type="button" variant="ghost" size="xs" className="shrink-0 gap-1.5 px-3"
      disabled={readOnly} title={readOnly ? 'Active la edición de la Aplicación para agregar elementos' : addLabel}
      onClick={onAdd}><Plus size={15} /><span>{addLabel}</span></Button>}
    controls={<SelectorSearchInput value={search} onChange={setSearch} onClear={() => setSearch('')} placeholder={`Buscar ${label.toLowerCase()}...`} />}>
    {query.isError && applicationId ? <div role="alert" className="rounded-xl border border-rose-200 bg-rose-50 px-4 py-3 text-xs text-rose-700">
      No se pudo cargar el listado. Intente nuevamente.
    </div> : null}
    <ItemListOrEmpty items={rows} label={label} total={applicationId ? query.total : rows.length}
      minHeight="auto" maxHeight="auto" estimateSize={52}
      isLoading={Boolean(applicationId) && query.isLoading}
      hasNextPage={Boolean(applicationId) && query.hasNextPage}
      isFetchingNextPage={query.isFetchingNextPage}
      fetchNextPage={query.fetchNextPage}
      scrollResetKey={query.debouncedSearch}
      getItemKey={item => String(item.id)}
      emptyMessage={search.trim() ? 'No hay elementos que coincidan con la búsqueda.' : `No hay ${label.toLowerCase()} asignados.`}
      renderItem={item => {
          const id = String(item.id);
          const name = valueOf(item, 'name', 'code');
          const locked = readOnly || governedWorkActiveOf(item);
          const operations = visibleEntityOperations(entityOperationMetadataSchema.parse(item));
          const navigation = entityListNavigation(entityNavigationTarget(
            kind === 'technicalroles' ? 'technicalRole' : 'technicalPermission',
            id,
          ));
          const actions: SelectionActionOption[] = [
            { id: `navigate-${id}`, label: `Ver ${navigation.label}`, icon: <ExternalLink className="size-4" />, minSelections: 0,
              onClick: () => navigate(navigation.to, { state: navigation.state }) },
            ...(!readOnly && canEdit ? [
              { id: `edit-${id}`, label: 'Editar', icon: <Pencil className="size-4" />, minSelections: 0,
                disabled: locked, disabledTooltip: locked ? 'Active la edición o espere a que finalice la operación pendiente.' : undefined,
                onClick: () => onEdit(item) },
            ] : []),
            ...(!readOnly && permissions.delete ? [
              { id: `remove-${id}`, label: 'Eliminar', icon: <Trash2 className="size-4 text-rose-500" />, variant: 'danger' as const, minSelections: 0,
                disabled: locked, disabledTooltip: locked ? 'Active la edición o espere a que finalice la operación pendiente.' : undefined,
                onClick: () => onDelete(item) },
            ] : []),
          ];
          return <div className="min-w-0" data-access-id={id}>
            <SelectorItemRow readOnly item={{ id, name, secondaryText: secondaryText(item),
              statusIndicator: <div className="flex items-center gap-2"><StatusIndicatorPill minimal={false} hideWhenActive value={t(valueOf(item, 'status') || 'Active')} /><GovernedOperationStatusCell operations={operations} /></div> }}
              tooltipContent={<div className="w-[340px] max-w-[85vw] max-h-[420px] overflow-y-auto sataxis-custom-scrollbar p-3 flex flex-col gap-2.5 bg-white text-primary-color">
                <div className="flex items-start justify-between gap-2">
                  <div className="min-w-0"><div className="text-[10px] uppercase tracking-wide text-secondary-color">{label}</div><div className="text-xs font-semibold break-words">{name}</div></div>
                  <StatusIndicatorPill minimal={false} value={t(valueOf(item, 'status') || 'Active')} />
                </div>
                {renderDetails(item)}
              </div>}
              action={<ActionContextMenu actions={actions} selectedCount={1} align="end" side="bottom"
                title={`Acciones de ${label.toLowerCase()}`} icon={<MoreHorizontal className="size-4 shrink-0" />} />} />
          </div>;
        }} />
  </AssignmentSectionLayout>;
}
