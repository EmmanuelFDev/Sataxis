const labels: Record<string, string> = {
  Complete: 'Completo', Incomplete: 'Incompleto', KnownAccountsOnly: 'Sólo cuentas conocidas',
  Preparing: 'Preparando', Reading: 'Leyendo identidades', Unavailable: 'No disponible',
  Unique: 'Titular único', Ambiguous: 'Titularidad ambigua', Applied: 'Titularidad aplicada',
  Uncatalogued: 'Cuenta externa no catalogada',
  ResolvedOutsideScope: 'Titular fuera de la campaña', DependencyChanged: 'Cambió una dependencia',
  ExternalIdentityChanged: 'Cambió la identidad externa', IdentityConflict: 'Conflicto de identidad',
  OwnerConflict: 'Conflicto de titularidad', PendingAccountChange: 'Cambio de Cuenta pendiente',
  PendingOwnershipApproval: 'Aceptación de titularidad pendiente',
  IdentityNotRepresentable: 'Identidad no representable', EvaluationIncomplete: 'Comparación incompleta',
  MissingMainAccount: 'Sin Cuenta principal', PendingMainAccountChange: 'Cambio de principal pendiente',
  MainAccountIdentityConflict: 'Principal con conflicto de identidad', MissingPolicyInput: 'Falta una variable',
  InvalidPolicy: 'Política inválida', AmbiguousMainAccount: 'Cuenta principal ambigua', PersonUnavailable: 'Identidad no disponible',
  MissingExternalAccount: 'Cuenta externa ausente',
};
export const accountDiscoveryStatus = (status: string) => labels[status] ?? 'Requiere atención';
export const accountPolicySource = (source: string) => ({ Global: 'Global', Custom: 'Personalizada', Disabled: 'Inferencia desactivada', GlobalAbsent: 'Global no definida', Invalid: 'Configuración inválida' })[source] ?? 'Origen no disponible';
