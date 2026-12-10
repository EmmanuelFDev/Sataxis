export const technicalAccessResourceTypeOptions = [
  { value: 'Function', label: 'Función' },
  { value: 'Screen', label: 'Pantalla' },
  { value: 'Transaction', label: 'Transacción' },
  { value: 'Menu', label: 'Menú' },
  { value: 'Folder', label: 'Carpeta' },
  { value: 'License', label: 'Licencia' },
  { value: 'Object', label: 'Objeto' },
  { value: 'PlatformRole', label: 'Rol de plataforma' },
  { value: 'ActiveDirectoryGroup', label: 'Grupo de Active Directory' },
] as const;

export type TechnicalAccessResourceType = typeof technicalAccessResourceTypeOptions[number]['value'];

export function isTechnicalAccessResourceType(value: string): value is TechnicalAccessResourceType {
  return technicalAccessResourceTypeOptions.some(option => option.value === value);
}

export function defaultTechnicalAccessResourceType(action?: string): TechnicalAccessResourceType {
  if (action === 'AdGroupMembership') return 'ActiveDirectoryGroup';
  if (action === 'SqlDatabaseRole' || action === 'SapRoleProfile') return 'PlatformRole';
  if (action === 'SqlEntitlementTable' || action === 'SqlObjectGrant' || action === 'SqlCustomCommand' || action === 'IbmIObjectAuthority') return 'Object';
  return 'Function';
}
