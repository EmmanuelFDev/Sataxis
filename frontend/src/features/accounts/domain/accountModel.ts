import type { Account } from "../api/accountContracts";

export type AccountStatusFilter = "All" | "Active" | "Inactive";
export type AccountSortColumn = "username" | "technicalPlatform" | "person" | "personEmployeeNumber" | "accountType" | "domain" | "status" | "isPrivileged" | "isOrphan" | "lastLoginAt" | "expiresAt" | "createdOnPlatformAt" | "createdAt" | "updatedAt";

export function accountTypeLabel(value: string) {
  const labels: Record<string, string> = { Named: 'Personal', Technical: 'Técnica', Service: 'Servicio', Privileged: 'Privilegiada', Shared: 'Compartida' };
  return labels[value] ?? (value?.trim() || 'Sin dato');
}

export function accountStatusLabel(value: string) {
  const labels: Record<string, string> = { Active: 'Activo', Inactive: 'Inactivo', Disabled: 'Deshabilitado', Blocked: 'Bloqueado' };
  return labels[value] ?? (value?.trim() || 'Sin dato');
}

export function accountPlatformLabel(account: Pick<Account, 'technicalPlatformName'> | { technicalPlatformName?: string | null; technicalPlatform?: string | null }) {
  return account.technicalPlatformName || ('technicalPlatform' in account ? account.technicalPlatform : null);
}

export function accountPersonLabel(account: Account) {
  if (!account.personId) return "Sin asociar";
  return [account.personName, account.personEmployeeNumber].filter(Boolean).join(" · ") || "Sin dato";
}
