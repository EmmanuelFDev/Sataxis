import type { PersonAccessDetailItem, PersonCurrentAccountAccess } from '../technical-access/components/PersonAccessDetailDrawer';

function accessRequiresAttention(access: PersonCurrentAccountAccess): boolean {
  return access.classification === 'Missing' || access.classification === 'Excess';
}

export function hasPersonAccessAttention(items: readonly PersonAccessDetailItem[]): boolean {
  return items.some(item =>
    item.currentAccountAccesses?.some(accessRequiresAttention)
    || item.physicalTargets?.some(target => target.currentAccountAccesses?.some(accessRequiresAttention)));
}
