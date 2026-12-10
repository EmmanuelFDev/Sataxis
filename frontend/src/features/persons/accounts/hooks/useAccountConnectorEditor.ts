import type { MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { useEffect, useMemo, useState } from 'react';
import type { AccountEditMode, DerivedAccessGroup } from '../domain/accountEditorTypes';

export function useAccountConnectorEditor(open: boolean, mode: AccountEditMode) {
  const [search, setSearch] = useState('');

  useEffect(() => setSearch(''), [mode.account.id, open]);

  const itemsByConnectorId = useMemo(() => {
    const items = new Map<string, typeof mode.accountItems>();
    mode.accountItems.forEach((item) => {
      const connectorId = String(item.connectorId);
      const current = items.get(connectorId) ?? [];
      current.push(item);
      items.set(connectorId, current);
    });
    return items;
  }, [mode.accountItems]);

  const rowsByConnectorId = useMemo(
    () => new Map(mode.connectorRows.map((row) => [row.connectorId, row])),
    [mode.connectorRows],
  );

  const options = useMemo<MultiSelectOption<string>[]>(() => {
    const byConnectorId = new Map<string, MultiSelectOption<string>>();

    mode.connectorRows
      .filter((row) => !mode.platformId || row.platformId === mode.platformId)
      .filter((row) => {
        const validTargets = row.targets.filter((target) => (target.access ?? []).length > 0);
        return validTargets.length > 0;
      })
      .forEach((row) => {
        const validTargets = row.targets.filter((target) => (target.access ?? []).length > 0);
        byConnectorId.set(row.connectorId, {
          value: row.connectorId,
          label: row.connectorCode ? `${row.connectorName} (${row.connectorCode})` : row.connectorName,
          description: Array.from(new Set(
            validTargets.map((target) => target.applicationName).filter(Boolean),
          )).join(' · '),
          badge: 'Requerido',
        });
      });

    itemsByConnectorId.forEach((items, connectorId) => {
      const firstItem = items[0];
      byConnectorId.set(connectorId, {
        value: connectorId,
        label: firstItem.connectorCode
          ? `${firstItem.connectorName} (${firstItem.connectorCode})`
          : firstItem.connectorName,
        description: Array.from(new Set(
          items.map((item) => item.applicationName).filter(Boolean),
        )).join(' · '),
        badge: 'Asignado',
      });
    });

    return Array.from(byConnectorId.values());
  }, [itemsByConnectorId, mode.connectorRows, mode.platformId]);

  const connectorNames = useMemo(
    () => new Map(options.map((option) => [option.value, option.label])),
    [options],
  );

  const getDerivedGroups = (selectedConnectorIds: string[]): DerivedAccessGroup[] => (
    selectedConnectorIds.map((connectorId) => {
      const targets = new Map<string, DerivedAccessGroup['targets'][number]>();
      (itemsByConnectorId.get(connectorId) ?? []).forEach((item) => {
        const id = String(item.businessApplicationId);
        targets.set(id, {
          id,
          applicationName: item.applicationName,
          accessNames: (item.access ?? []).map((access) => access.name).filter(Boolean),
        });
      });

      const row = rowsByConnectorId.get(connectorId);
      row?.targets.forEach((target) => {
        const id = String(target.businessApplicationId);
        if (!targets.has(id)) {
          targets.set(id, {
            id,
            applicationName: target.applicationName,
            accessNames: (target.access ?? []).map((access) => access.name).filter(Boolean),
          });
        }
      });

      return {
        connectorId,
        connectorName: row?.connectorName
          ?? itemsByConnectorId.get(connectorId)?.[0]?.connectorName
          ?? connectorNames.get(connectorId)
          ?? connectorId,
        targets: Array.from(targets.values()),
      };
    })
  );

  const availableConnectors = useMemo(() => (
    options.map((opt) => ({
      connectorId: opt.value,
      connectorName: opt.label.replace(/\s*\([^)]*\)$/, '').trim() || opt.label,
      connectorCode: (opt.label.match(/\(([^)]+)\)$/) || [])[1],
      description: opt.description,
      badge: opt.badge,
      tone: opt.tone,
    }))
  ), [options]);

  return {
    search,
    setSearch,
    options,
    availableConnectors,
    connectorNames,
    getDerivedGroups,
  };
}
