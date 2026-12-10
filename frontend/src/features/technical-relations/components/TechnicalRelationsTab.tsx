import { useMemo, useState } from 'react';
import { Boxes, Eye } from 'lucide-react';
import type { TemporalRelationBucket } from '@/shared/domain/temporalRelationBucket';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { ListSelector } from '@/shared/ui/ItemListSelector';
import { SelectorSearchInput } from '@/shared/ui/ItemListSelector/SelectorSearchInput';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { EntityId } from '@/shared/entityId';
import type { TechnicalRelationKind } from '../api/technicalRelationsRepository';
import { useTechnicalRelationsInfiniteQuery } from '../hooks/useTechnicalRelationsInfiniteQuery';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { AccountDetailDrawer } from '@/features/accounts/components/AccountDetailDrawer';

const presentation: Record<TechnicalRelationKind, { title: string; subtitle: string; placeholder: string }> = {
  'platform-connections': { title: 'Conexiones técnicas', subtitle: 'Muestra las Conexiones registradas sobre esta Plataforma técnica.', placeholder: 'Buscar por nombre, código o tipo' },
  'platform-connectors': { title: 'Conectores', subtitle: 'Muestra los Conectores que utilizan las Conexiones de esta Plataforma técnica.', placeholder: 'Buscar por nombre, código o conexión' },
  'platform-applications': { title: 'Aplicaciones', subtitle: 'Muestra las Aplicaciones vinculadas mediante los Conectores de esta Plataforma técnica.', placeholder: 'Buscar por nombre o código' },
  'platform-accounts': { title: 'Cuentas', subtitle: 'Muestra las Cuentas registradas en esta Plataforma técnica y su Identidad titular.', placeholder: 'Buscar Cuenta o Identidad' },
  'application-accounts': { title: 'Cuentas', subtitle: 'Muestra las Cuentas vinculadas a la Aplicación, con su Conector e Identidad titular.', placeholder: 'Buscar Cuenta, Identidad o Conector' },
  'application-identities': { title: 'Identidades', subtitle: 'Muestra las Identidades relacionadas con la Aplicación y el origen de su acceso esperado u observado.', placeholder: 'Buscar por nombre, email, legajo o Cuenta' },
  'connection-connectors': { title: 'Conectores', subtitle: 'Muestra los Conectores que utilizan esta Conexión técnica.', placeholder: 'Buscar por nombre o código' },
  'connection-applications': { title: 'Aplicaciones', subtitle: 'Muestra las Aplicaciones alcanzadas por los Conectores de esta Conexión técnica.', placeholder: 'Buscar por nombre o código' },
  'connection-accounts': { title: 'Cuentas vinculadas', subtitle: 'Muestra las identidades de Cuenta registradas en esta Conexión y su estado de resolución.', placeholder: 'Buscar Cuenta, Identidad o ID externo' },
  'connector-applications': { title: 'Aplicaciones', subtitle: 'Muestra las Aplicaciones que utilizan este Conector.', placeholder: 'Buscar por nombre o código' },
  'connector-roles': { title: 'Roles técnicos', subtitle: 'Muestra los Roles técnicos definidos sobre este Conector.', placeholder: 'Buscar por nombre o código' },
  'connector-permissions': { title: 'Permisos técnicos', subtitle: 'Muestra los Permisos técnicos definidos sobre este Conector.', placeholder: 'Buscar por nombre o código' },
  'connector-accounts': { title: 'Cuentas vinculadas', subtitle: 'Muestra las Cuentas relacionadas con este Conector, su Aplicación e Identidad titular.', placeholder: 'Buscar Cuenta, Identidad o ID externo' },
  'role-included-in': { title: 'Incluido en', subtitle: 'Muestra los Roles técnicos que incorporan este Rol.', placeholder: 'Buscar por nombre o código' },
  'role-labor-roles': { title: 'Roles laborales', subtitle: 'Muestra los Roles laborales que requieren este Rol técnico.', placeholder: 'Buscar por nombre o código' },
  'role-agile-configurations': { title: 'Configuraciones Agile', subtitle: 'Muestra las combinaciones de Rol Agile y estructura que requieren este Rol técnico.', placeholder: 'Buscar Rol Agile o estructura' },
  'role-identities-accounts': { title: 'Identidades y Cuentas', subtitle: 'Muestra a quién corresponde este Rol técnico y en qué Cuentas se observa.', placeholder: 'Buscar Identidad, Cuenta u origen' },
  'permission-labor-roles': { title: 'Roles laborales', subtitle: 'Muestra los Roles laborales que requieren este Permiso técnico.', placeholder: 'Buscar por nombre o código' },
  'permission-agile-configurations': { title: 'Configuraciones Agile', subtitle: 'Muestra las combinaciones de Rol Agile y estructura que requieren este Permiso técnico.', placeholder: 'Buscar Rol Agile o estructura' },
  'permission-identities-accounts': { title: 'Identidades y Cuentas', subtitle: 'Muestra a quién corresponde este Permiso técnico y en qué Cuentas se observa.', placeholder: 'Buscar Identidad, Cuenta u origen' },
};

const ignoreSelectionChange = () => undefined;

const FULL_TEMPORAL_KINDS = new Set<TechnicalRelationKind>([
  'role-agile-configurations',
  'permission-agile-configurations',
]);

const CURRENT_HISTORY_KINDS = new Set<TechnicalRelationKind>([
  'role-identities-accounts',
  'permission-identities-accounts',
]);

export function TechnicalRelationsTab({ parentId, kind }: { parentId: EntityId; kind: TechnicalRelationKind }) {
  const [search, setSearch] = useState('');
  const [activeBucket, setActiveBucket] = useState<TemporalRelationBucket>('current');
  const [selectedAccountId, setSelectedAccountId] = useState<string | null>(null);

  const hasFullTemporalTabs = FULL_TEMPORAL_KINDS.has(kind);
  const hasCurrentHistoryTabs = CURRENT_HISTORY_KINDS.has(kind);
  const hasTemporalTabs = hasFullTemporalTabs || hasCurrentHistoryTabs;

  const singleQuery = useTechnicalRelationsInfiniteQuery(parentId, kind, search, !hasTemporalTabs);
  const currentQuery = useTechnicalRelationsInfiniteQuery(parentId, kind, search, hasTemporalTabs && activeBucket === 'current', 'current');
  const scheduledQuery = useTechnicalRelationsInfiniteQuery(parentId, kind, search, hasFullTemporalTabs && activeBucket === 'scheduled', 'scheduled');
  const historyQuery = useTechnicalRelationsInfiniteQuery(parentId, kind, search, hasTemporalTabs && activeBucket === 'history', 'history');

  const copy = presentation[kind];
  const usesAccountDrawer = kind === 'application-accounts';
  const accountIdsByRow = useMemo(() => new Map(singleQuery.items.map(item => [
    item.id,
    item.navigationTargets?.find(target => target.kind === 'account')?.id,
  ])), [singleQuery.items]);
  const visibleItems = useMemo(() => usesAccountDrawer
    ? singleQuery.items.map(item => ({ ...item, navigationTargets: [] }))
    : singleQuery.items, [singleQuery.items, usesAccountDrawer]);

  const renderBucketList = (label: string, query: typeof singleQuery) => (
    <ListSelector
      className="h-full min-h-0 flex-1"
      panelLabel={label}
      panelCount={query.total}
      items={query.items}
      selectedIds={[]}
      onSelectionChange={ignoreSelectionChange}
      readOnly
      hideActions
      hideSelectionIndicator
      hideSearch
      remoteSearch
      searchPlaceholder={copy.placeholder}
      search={search}
      onSearchChange={setSearch}
      maxHeight="auto"
      emptyIcon={<Boxes className="h-6 w-6 text-placeholder-color opacity-50" />}
      hasNextPage={query.hasNextPage}
      isFetchingNextPage={query.isFetchingNextPage}
      fetchNextPage={query.fetchNextPage}
      isLoading={query.isLoading}
      error={query.error}
    />
  );

  if (hasTemporalTabs) {
    return (
      <AssignmentSectionLayout
        title={copy.title}
        subtitle={`Solo lectura. ${copy.subtitle}`}
        className="h-full min-h-0 flex-1 overflow-hidden"
        controls={(
          <SelectorSearchInput
            value={search}
            onChange={setSearch}
            onClear={() => setSearch('')}
            placeholder={copy.placeholder}
          />
        )}
      >
        <Tabs
          value={activeBucket}
          onValueChange={setActiveBucket}
          ariaLabel={`${copy.title} por vigencia`}
          className="flex min-h-0 flex-1 flex-col"
          headerClassName="mb-2 mx-[-0.8rem] px-0 shrink-0"
          contentClassName="flex min-h-0 flex-1 flex-col overflow-hidden"
          tabClassName="p-0 pt-1"
        >
          <Tab name="current" label="Vigentes">
            {renderBucketList('Vigentes', currentQuery)}
          </Tab>
          {hasFullTemporalTabs && (
            <Tab name="scheduled" label="Programados">
              {renderBucketList('Programados', scheduledQuery)}
            </Tab>
          )}
          <Tab name="history" label="Historial">
            {renderBucketList('Historial', historyQuery)}
          </Tab>
        </Tabs>
      </AssignmentSectionLayout>
    );
  }

  return (
    <>
      <AssignmentSectionLayout
        title={copy.title}
        subtitle={`Solo lectura. ${copy.subtitle}`}
        className="h-full min-h-0 flex-1 overflow-hidden"
      >
        <ListSelector
          className="h-full min-h-0 flex-1"
          panelLabel="Relacionados"
          panelCount={singleQuery.total}
          items={visibleItems}
          selectedIds={[]}
          onSelectionChange={ignoreSelectionChange}
          readOnly
          hideActions
          hideSelectionIndicator
          remoteSearch
          searchPlaceholder={copy.placeholder}
          search={search}
          onSearchChange={setSearch}
          maxHeight="auto"
          emptyIcon={<Boxes className="h-6 w-6 text-placeholder-color opacity-50" />}
          hasNextPage={singleQuery.hasNextPage}
          isFetchingNextPage={singleQuery.isFetchingNextPage}
          fetchNextPage={singleQuery.fetchNextPage}
          isLoading={singleQuery.isLoading}
          error={singleQuery.error}
          renderItemMenuActions={usesAccountDrawer ? item => {
            const accountId = accountIdsByRow.get(item.id);
            return accountId ? [
              <DropdownListItem
                key={`view-account-${accountId}`}
                icon={<Eye className="size-4" />}
                label="Ver detalle"
                onClick={() => setSelectedAccountId(accountId)}
              />,
            ] : [];
          } : undefined}
          allowItemMenuActionsWhenInactive={usesAccountDrawer}
        />
      </AssignmentSectionLayout>
      {usesAccountDrawer && (
        <AccountDetailDrawer
          accountId={selectedAccountId}
          onClose={() => setSelectedAccountId(null)}
          readOnly
        />
      )}
    </>
  );
}
