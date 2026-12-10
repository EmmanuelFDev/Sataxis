import { useExclusions } from '../../access-exclusions/exclusions';
import { ExclusionsTab } from '../../access-exclusions/ExclusionsTab';
import { Button } from '@/components/ui/button';
import { useResourcePermission } from '@/features/auth/AuthContext';
import type { EntityId } from '@/shared/entityId';
import { entityListNavigation, entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { SelectorSearchInput } from '@/shared/ui/ItemListSelector/SelectorSearchInput';
import { Pill } from '@/shared/ui/Pill/Pill';
import type { SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { CheckCircle, Circle, ExternalLink, Eye, MoreHorizontal } from 'lucide-react';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { formatTechnicalAccessState, technicalAccessStateVariant } from '../../accounts/domain/personAccountRecipientTypes';
import { hasPersonAccessAttention } from '../../domain/personAccessAttention';
import { PersonAssignmentList } from '../../shared/PersonAssignmentList';
import { PersonAssignmentRow } from '../../shared/PersonAssignmentRow';
import { useApplyPersonAccessModel } from '../hooks/useApplyPersonAccessModel';
import { usePersonAccess } from '../hooks/usePersonAccess';
import {
  PersonAccessDetailDrawer,
  observedAccountsWithoutComparison,
  type AccessDetailType,
  type PersonAccessDetailItem,
} from './PersonAccessDetailDrawer';
import { PersonAccessSynchronizationModal } from './PersonAccessSynchronizationModal';
import { hasOwnPhysicalPermissionTarget, hasOwnPhysicalTarget } from './PersonExpectedRoleTargets';

export interface PersonAccessTabProps {
  personId?: EntityId | null;
  enabled?: boolean;
  personName?: string;
  canApplyModel?: boolean;
  canEditExclusions?: boolean;
}

interface AccessCategoryConfig {
  key: string;
  tabLabel: string;
  label: string;
  type: AccessDetailType;
  items: PersonAccessDetailItem[];
  hasAttention: boolean;
  loadingMessage: string;
  emptyMessage: string;
  searchEmptyMessage: string;
  maxHeight: number;
}

interface AccessCategoryBlockProps {
  config: AccessCategoryConfig;
  isLoading: boolean;
  isSearching: boolean;
  selectedItem: PersonAccessDetailItem | null;
  onOpenDetail: (item: PersonAccessDetailItem, type: AccessDetailType) => void;
}

function getAccessItemPresentation(item: PersonAccessDetailItem, type: AccessDetailType) {
  const name =
    item.name ||
    (type === 'role' || type === 'expected-role' ? 'Rol Técnico' : 'Permiso');
  const subtitle = [
    item.technicalPlatform,
    item.application,
    type === 'expected-role' && item.materializationMode === 'LogicalContainer' ? 'Contenedor lógico' : null,
    type === 'expected-role' && item.materializationMode === 'PlatformEntitlement' ? 'Acceso físico de plataforma' : null,
    type === 'expected-permission' && !hasOwnPhysicalPermissionTarget(item) ? 'Capacidad derivada' : null,
    item.account ? `Cuenta: ${item.account}` : null,
    item.isCritical ? 'Crítico' : null,
    type === 'effective-permission' ? item.source : null,
  ]
    .filter(Boolean)
    .join(' · ');

  const source =
    item.source ||
    (type === 'role' ? 'Rol Técnico' : type === 'direct-permission' ? 'Directo' : type.startsWith('expected-') ? 'Modelo de acceso' : 'Consolidado');

  return {
    name,
    subtitle,
    source,
  };
}

function filterAccessItems(items: PersonAccessDetailItem[], query: string) {
  const text = normalizeSearchText(query);
  if (!text) return items;
  return items.filter(item => [item.name, item.code, item.technicalPlatform, item.application, item.account, item.source]
    .some(value => normalizeSearchText(value).includes(text)));
}

function sameAccessItem(left: PersonAccessDetailItem, right: PersonAccessDetailItem) {
  const leftId = left.id ?? left.technicalRoleId ?? left.technicalPermissionId;
  const rightId = right.id ?? right.technicalRoleId ?? right.technicalPermissionId;
  return Boolean(leftId && rightId && leftId === rightId)
    && left.accountId === right.accountId;
}

function currentAccountStatus(item: PersonAccessDetailItem, type: AccessDetailType) {
  if (type === 'expected-permission' && !hasOwnPhysicalPermissionTarget(item))
    return <Pill variant="slate" size="xs">{item.currentAccountAccesses?.length
      ? `${item.currentAccountAccesses.length} ${item.currentAccountAccesses.length === 1 ? 'observación física adicional' : 'observaciones físicas adicionales'}`
      : 'Sin objetivo físico individual'}</Pill>;
  if (type === 'expected-role' && !hasOwnPhysicalTarget(item)) {
    const count = item.physicalTargets?.length ?? 0;
    return <Pill variant="slate" size="xs">{count === 0 ? 'Sin objetivos físicos' : `${count} objetivo${count === 1 ? '' : 's'} físico${count === 1 ? '' : 's'}`}</Pill>;
  }
  const accesses = item.currentAccountAccesses;
  const accountsWithoutComparison = observedAccountsWithoutComparison(item, type);
  if (!accesses && accountsWithoutComparison.length === 0) return type === 'effective-permission'
    ? <Pill variant="slate" size="xs">Sin estado físico individual</Pill>
    : null;
  if (accesses?.length === 0 && accountsWithoutComparison.length === 0) {
    return <Pill variant="slate" size="xs">Sin estado físico por Cuenta</Pill>;
  }
  return <span className="flex max-w-[20rem] flex-wrap justify-end gap-1">
    {accesses?.map(access => <Pill key={`${access.accountId}-${access.applicationName}-${access.connectorName}`}
      variant={technicalAccessStateVariant(access)} size="xs">
      {access.accountName || 'Cuenta'}: {formatTechnicalAccessState(access)}
    </Pill>)}
    {accountsWithoutComparison.map(account => <Pill key={account.accountId} variant="slate" size="xs">
      {account.accountName || 'Cuenta'}: Acceso observado
    </Pill>)}
  </span>;
}

function AccessCategoryBlock({
  config,
  isLoading,
  isSearching,
  selectedItem,
  onOpenDetail,
}: AccessCategoryBlockProps) {
  const navigate = useNavigate();
  const { key, label, type, items, loadingMessage, emptyMessage, searchEmptyMessage } = config;
  const isRole = type === 'role' || type === 'expected-role';
  const canReadCatalog = useResourcePermission(isRole ? 'TechnicalRole.Read' : 'TechnicalPermission.Read');

  return (
    <PersonAssignmentList
      label={label}
      items={items}
      isLoading={isLoading}
      loadingMessage={loadingMessage}
      estimateSize={52}
      maxHeight="auto"
      minHeight="auto"
      emptyMessage={isSearching ? searchEmptyMessage : emptyMessage}
      getItemKey={(item, idx) => String(item.id ?? item.technicalRoleId ?? item.technicalPermissionId ?? `${key}-${idx}`)}
      renderItem={(item, idx) => {
        const { name, subtitle, source } = getAccessItemPresentation(item, type);
        const navigationId = type === 'expected-role' || type === 'expected-permission'
          ? item.id
          : isRole
            ? item.technicalRoleId
            : item.technicalPermissionId;

        const rowActions: SelectionActionOption[] = [
          ...(navigationId && canReadCatalog ? [{
            id: `navigate-${key}-${navigationId}`,
            label: isRole ? 'Ver Rol técnico' : 'Ver Permiso técnico',
            icon: <ExternalLink className="size-4" />,
            minSelections: 0,
            onClick: () => {
              const destination = entityListNavigation(entityNavigationTarget(
                isRole ? 'technicalRole' : 'technicalPermission',
                navigationId,
              ));
              navigate(destination.to, { state: destination.state });
            },
          }] : []),
          {
            id: `view-${key}-${item.id ?? idx}`,
            label: 'Ver resumen',
            icon: <Eye className="size-4" />,
            minSelections: 0,
            onClick: () => onOpenDetail(item, type),
          },
        ];

        const action = (
          <ActionContextMenu
            actions={rowActions}
            selectedCount={1}
            align="end"
            side="bottom"
            icon={<MoreHorizontal className="size-4 shrink-0" />}
          />
        );

        return (
          <PersonAssignmentRow
            key={String(item.id ?? item.technicalRoleId ?? item.technicalPermissionId ?? `${key}-${idx}`)}
            id={String(item.id ?? item.technicalRoleId ?? item.technicalPermissionId ?? `${key}-${idx}`)}
            title={name}
            subtitle={subtitle}
            showConfiguredStatus={false}
            statusSupplement={<>
              {currentAccountStatus(item, type)}
            </>}
/*             tooltipContent={<PersonAccessTooltipCard item={item} type={type} />}
 */            source={source}
            allowActionWhenDisabled
            action={action}
            isSelected={selectedItem === item}
            onClick={() => onOpenDetail(item, type)}
            className="cursor-pointer hover:bg-muted/40 transition-colors"
          />
        );
      }}
    />
  );
}

export function PersonAccessTab({ personId, personName = 'Identidad', canApplyModel = true, canEditExclusions = false, enabled = true }: PersonAccessTabProps) {
  const exclusions = useExclusions(String(personId ?? ''), enabled);
  const count = exclusions.data?.count ?? 0;
  const accessModel = useApplyPersonAccessModel();
  const [isAccessModelOpen, setIsAccessModelOpen] = useState(false);
  const {
    roles,
    directPermissions,
    effectivePermissions,
    expectedRoles,
    expectedPermissions,
    isLoading,
    error,
  } = usePersonAccess(personId, { enabled });

  const [searchQuery, setSearchQuery] = useState('');

  // Drawer de detalle técnico (cerrado por defecto)
  const [selectedItem, setSelectedItem] = useState<PersonAccessDetailItem | null>(null);
  const [selectedType, setSelectedType] = useState<AccessDetailType>('role');

  const handleOpenDetail = useCallback((item: PersonAccessDetailItem, type: AccessDetailType) => {
    setSelectedItem(item);
    setSelectedType(type);
  }, []);

  const filteredRoles = useMemo(() => filterAccessItems(roles, searchQuery), [roles, searchQuery]);
  const filteredDirectPermissions = useMemo(() => filterAccessItems(directPermissions, searchQuery), [directPermissions, searchQuery]);
  const filteredEffectivePermissions = useMemo(() => filterAccessItems(effectivePermissions, searchQuery), [effectivePermissions, searchQuery]);
  const filteredExpectedRoles = useMemo(() => filterAccessItems(expectedRoles, searchQuery), [expectedRoles, searchQuery]);
  const filteredExpectedPermissions = useMemo(() => filterAccessItems(expectedPermissions, searchQuery), [expectedPermissions, searchQuery]);

  const categories = useMemo<AccessCategoryConfig[]>(
    () => [
      {
        key: 'expectedRoles',
        tabLabel: 'Roles técnicos esperados',
        label: 'Roles técnicos esperados',
        type: 'expected-role',
        items: filteredExpectedRoles,
        hasAttention: hasPersonAccessAttention(expectedRoles),
        loadingMessage: 'Cargando roles técnicos esperados...',
        emptyMessage: 'El modelo vigente no define roles técnicos esperados para esta Identidad.',
        searchEmptyMessage: 'Sin roles esperados coincidentes con la búsqueda.',
        maxHeight: 260,
      },
      {
        key: 'expectedPermissions',
        tabLabel: 'Permisos técnicos esperados',
        label: 'Permisos técnicos esperados',
        type: 'expected-permission',
        items: filteredExpectedPermissions,
        hasAttention: hasPersonAccessAttention(expectedPermissions),
        loadingMessage: 'Cargando permisos técnicos esperados...',
        emptyMessage: 'El modelo vigente no define permisos técnicos esperados para esta Identidad.',
        searchEmptyMessage: 'Sin permisos esperados coincidentes con la búsqueda.',
        maxHeight: 280,
      },
      {
        key: 'roles',
        tabLabel: 'Roles técnicos observados',
        label: 'Roles técnicos observados',
        type: 'role',
        items: filteredRoles,
        hasAttention: hasPersonAccessAttention(roles),
        loadingMessage: 'Cargando roles técnicos...',
        emptyMessage: 'Sin roles técnicos observados en las Cuentas. Esto no demuestra que estén ausentes en la plataforma.',
        searchEmptyMessage: 'Sin roles coincidentes con la búsqueda.',
        maxHeight: 260,
      },
      {
        key: 'directPermissions',
        tabLabel: 'Permisos directos observados',
        label: 'Permisos técnicos directos observados',
        type: 'direct-permission',
        items: filteredDirectPermissions,
        hasAttention: hasPersonAccessAttention(directPermissions),
        loadingMessage: 'Cargando permisos directos...',
        emptyMessage: 'Sin permisos técnicos directos observados en las Cuentas.',
        searchEmptyMessage: 'Sin permisos directos coincidentes con la búsqueda.',
        maxHeight: 260,
      },
      {
        key: 'effectivePermissions',
        tabLabel: 'Permisos efectivos observados',
        label: 'Permisos efectivos observados',
        type: 'effective-permission',
        items: filteredEffectivePermissions,
        hasAttention: hasPersonAccessAttention(effectivePermissions),
        loadingMessage: 'Cargando permisos efectivos...',
        emptyMessage: 'Todavía no se observaron permisos técnicos en las Cuentas. El puesto define accesos esperados, pero no acredita que ya estén aplicados.',
        searchEmptyMessage: 'Sin permisos efectivos coincidentes con la búsqueda.',
        maxHeight: 280,
      },
    ],
    [roles, directPermissions, effectivePermissions, expectedRoles, expectedPermissions,
      filteredRoles, filteredDirectPermissions, filteredEffectivePermissions, filteredExpectedRoles, filteredExpectedPermissions],
  );

  const selectedCurrentItem = selectedItem && ({
    role: roles,
    'direct-permission': directPermissions,
    'effective-permission': effectivePermissions,
    'expected-role': expectedRoles,
    'expected-permission': expectedPermissions,
  }[selectedType].find(item => sameAccessItem(item, selectedItem)) ?? null);

  useEffect(() => {
    if (selectedItem && !selectedCurrentItem && !isLoading && !error) setSelectedItem(null);
  }, [selectedItem, selectedCurrentItem, isLoading, error]);

  if (error) {
    return (
      <InlineCallout tone="danger" className="my-2">
        No se pudo obtener el resumen de accesos de la identidad.
      </InlineCallout>
    );
  }

  const isSearching = Boolean(searchQuery.trim());

  return (
    <>
      <AssignmentSectionLayout
        title="Revisión de roles y permisos"
        className="h-full min-h-0 flex-1 overflow-hidden"
        headerRight={<Button type="button" size="sm" variant="ghost"
          disabled={!personId || !canApplyModel || accessModel.isApplying}
          onClick={() => setIsAccessModelOpen(true)}>
          <CheckCircle className='text-secondary-color w-3.5 h-3.5 mr-0' />
          Sincronizar accesos
        </Button>}
        subtitle="Accesos esperados y observados en las Cuentas. Consultá las excepciones por origen en Exclusiones."
        controls={
          <SelectorSearchInput
            value={searchQuery}
            onChange={setSearchQuery}
            onClear={() => setSearchQuery('')}
            placeholder="Filtrar roles y permisos por nombre, código o cuenta..."
          />
        }
      >
        <Tabs
          defaultValue="expectedRoles"
          ariaLabel="Roles y permisos técnicos"
          className="flex min-h-0 flex-1 flex-col"
          headerClassName="mb-2 mx-[-0.8rem] px-0 shrink-0"
          contentClassName="flex min-h-0 flex-1 flex-col overflow-hidden mt-[-5px]"
          tabClassName="px-0"
        >
          {categories.map((category) => (
            <Tab
              key={category.key}
              name={category.key}
              icon={category.hasAttention && <Pill variant="rose" type="ghost" className="p-0">
                <Circle className="size-2 fill-current stroke-none" aria-hidden="true" />
              </Pill>}
              title={category.hasAttention ? 'Hay accesos faltantes o excesivos que requieren atención.' : undefined}
              label={
                <>
                  <span>{category.tabLabel}</span>
                </>
              }
            >
              <AccessCategoryBlock
                config={category}
                isLoading={isLoading}
                isSearching={isSearching}
                selectedItem={selectedItem}
                onOpenDetail={handleOpenDetail}
              />
            </Tab>
          ))}
          <Tab name="exclusions" label={<span>Exclusiones {count > 0 &&
            <Pill variant="slate" size="xs">{count}</Pill>}</span>}
            icon={Boolean(exclusions.data?.incidents) && <Circle className="size-2 fill-rose-500 stroke-none" aria-label="Hay incidencias" />}>
            <ExclusionsTab person={String(personId ?? '')} search={searchQuery} editable={canEditExclusions} enabled={enabled} />
          </Tab>
        </Tabs >
      </AssignmentSectionLayout >

      {/* Drawer lateral de inspección técnica */}
      < PersonAccessDetailDrawer
        open={Boolean(selectedCurrentItem)}
        onClose={() => setSelectedItem(null)
        }
        item={selectedCurrentItem}
        type={selectedType}
      />
      <PersonAccessSynchronizationModal
        personId={personId ?? null}
        isOpen={isAccessModelOpen}
        onClose={() => setIsAccessModelOpen(false)}
        personName={personName}
        isSubmitting={accessModel.isApplying}
        onConfirm={async (request) => personId ? accessModel.applyAccessModel(personId, request) : false}
      />
    </>
  );
}

export default PersonAccessTab;
