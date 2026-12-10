import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { Pill, type PillSize, type PillVariant } from '@/shared/ui/Pill/Pill';
import { cn } from '@/lib/utils';

export interface TechnicalAccessCellProps {
  /** Cantidad de roles técnicos */
  rolesCount?: number;
  /** Cantidad de permisos técnicos */
  permissionsCount?: number;
  /** Array de IDs de roles (alternativa a rolesCount) */
  roleIds?: unknown[];
  /** Array de IDs de permisos (alternativa a permissionsCount) */
  permissionIds?: unknown[];
  /** Etiqueta cuando no hay roles ni permisos (default 'Ninguno') */
  emptyLabel?: string;
  /** Modo de presentación: 'combined' o 'badges' (para asPill=true) */
  mode?: 'combined' | 'badges';
  /** Renderizar dentro de un Pill (default false) */
  asPill?: boolean;
  /** Tamaño del Pill si se usa asPill (default 'sm') */
  size?: PillSize;
  /** Variante del Pill si se usa asPill (default 'slate') */
  variant?: PillVariant;
  className?: string;
}

const countClassName = 'text-sm font-normal text-primary-color';

export function formatTechnicalAccessText(
  roles: number,
  permissions: number,
  emptyLabel = 'Ninguno',
): string {
  if (roles <= 0 && permissions <= 0) {
    return emptyLabel;
  }

  const roleText = roles > 0 ? `${roles} ${roles === 1 ? 'rol' : 'roles'}` : '';
  const permissionText = permissions > 0 ? `${permissions} ${permissions === 1 ? 'permiso' : 'permisos'}` : '';

  if (roleText && permissionText) {
    return `${roleText} · ${permissionText}`;
  }

  return roleText || permissionText;
}

export function TechnicalAccessCell({
  rolesCount,
  permissionsCount,
  roleIds,
  permissionIds,
  emptyLabel = 'Ninguno',
  mode = 'combined',
  asPill = false,
  size = 'sm',
  variant = 'slate',
  className = '',
}: TechnicalAccessCellProps) {
  const roles = typeof rolesCount === 'number'
    ? rolesCount
    : (Array.isArray(roleIds) ? roleIds.length : 0);

  const permissions = typeof permissionsCount === 'number'
    ? permissionsCount
    : (Array.isArray(permissionIds) ? permissionIds.length : 0);

  if (asPill) {
    if (roles <= 0 && permissions <= 0) {
      return (
        <Pill size={size} variant={variant} className={className}>
          {emptyLabel}
        </Pill>
      );
    }

    const roleText = roles > 0 ? `${roles} ${roles === 1 ? 'rol' : 'roles'}` : '';
    const permissionText = permissions > 0 ? `${permissions} ${permissions === 1 ? 'permiso' : 'permisos'}` : '';

    if (mode === 'badges') {
      return (
        <div className={cn('flex items-center gap-1.5 flex-wrap', className)}>
          {roleText && (
            <Pill size={size} variant={variant}>
              {roleText}
            </Pill>
          )}
          {permissionText && (
            <Pill size={size} variant={variant}>
              {permissionText}
            </Pill>
          )}
        </div>
      );
    }

    const text = formatTechnicalAccessText(roles, permissions, emptyLabel);
    return (
      <Pill size={size} variant={variant} className={className}>
        {text}
      </Pill>
    );
  }

  if (roles <= 0 && permissions <= 0) {
    return (
      <CellTextStack
        primary={emptyLabel}
        className={className}
        primaryClassName={countClassName}
      />
    );
  }

  const roleText = roles > 0
    ? `${roles} ${roles === 1 ? 'rol' : 'roles'}`
    : (permissions > 0 ? 'Sin roles' : '');

  const permissionText = permissions > 0
    ? `${permissions} ${permissions === 1 ? 'permiso' : 'permisos'}`
    : undefined;

  return (
    <CellTextStack
      primary={roleText}
      secondary={permissionText}
      className={className}
      primaryClassName={countClassName}
      secondaryClassName={countClassName}
    />
  );
}

export default TechnicalAccessCell;
