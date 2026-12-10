import { normalizeKind } from './connectorModel';
import type { TechnicalConnectionForm } from './connectorTypes';

export type TechnicalConnectionValidationErrors = Partial<Record<keyof TechnicalConnectionForm, string>>;

export function odbcCredentialRequirements(form: TechnicalConnectionForm) {
  return {
    username: form.connectionString.includes('{{username}}'),
    password: form.connectionString.includes('{{password}}') && !form.odbcPasswordConfigured,
  };
}

export function validateTechnicalConnectionForm(
  form: TechnicalConnectionForm,
): TechnicalConnectionValidationErrors {
  const errors: TechnicalConnectionValidationErrors = {};
  const kind = normalizeKind(form.type);

  if (!form.name.trim()) errors.name = 'El nombre es obligatorio.';
  else if (form.name.trim().length > 180) errors.name = 'El nombre no puede superar los 180 caracteres.';

  if (!form.code.trim()) errors.code = 'El código es obligatorio.';
  else if (form.code.trim().length > 64) errors.code = 'El código no puede superar los 64 caracteres.';

  if (!form.type) errors.type = 'El tipo de Conexión Técnica es obligatorio.';
  if (!form.technicalPlatformId) errors.technicalPlatformId = 'Debe seleccionar una Plataforma Técnica.';
  if (!['Active', 'Inactive'].includes(form.status)) errors.status = 'El estado debe ser Activo o Inactivo.';
  if (form.description.length > 2000) errors.description = 'La descripción no puede superar los 2000 caracteres.';

  if (kind === 'ActiveDirectoryLdap' || kind === 'AS400Adapter') {
    const port = Number(form.port);
    if (!Number.isInteger(port) || port < 1 || port > 65535) {
      errors.port = 'El puerto debe ser un número entre 1 y 65535.';
    }
  }

  if (kind === 'GenericOdbc') {
    if (!form.odbcDestinationConfigured && !form.connectionString.trim())
      errors.connectionString = 'Ingresá la cadena de conexión ODBC.';
    const requirements = odbcCredentialRequirements(form);
    if (requirements.username && !form.username.trim()) errors.username = 'Ingresá el usuario técnico ODBC.';
    if (requirements.password && !form.password.trim()) errors.password = 'Ingresá la contraseña ODBC.';
  }

  if (kind === 'GenericRestApi') {
    const timeout = Number(form.requestTimeoutSeconds);
    if (!Number.isInteger(timeout) || timeout < 1 || timeout > 3600) {
      errors.requestTimeoutSeconds = 'El tiempo máximo debe ser un número entre 1 y 3600 segundos.';
    }
  }

  if (kind === 'SapRoles' || kind === 'SapHana') {
    if (!/^[0-9]{3}$/.test(form.sapClient.trim())) errors.sapClient = 'El mandante SAP debe contener exactamente tres dígitos.';
    if (!/^[a-zA-Z]{1,2}$/.test(form.sapLanguage.trim())) errors.sapLanguage = 'El idioma SAP debe contener una o dos letras.';
    if (form.sapConnectionMode === 'Direct') {
      if (!form.sapDestination.trim()) errors.sapDestination = 'El servidor de aplicaciones SAP es obligatorio.';
      if (!/^[0-9]{2}$/.test(form.sapSystemNumber.trim())) errors.sapSystemNumber = 'El número de sistema SAP debe contener exactamente dos dígitos.';
    } else if (form.sapConnectionMode === 'LoadBalanced') {
      if (!form.sapMessageServer.trim()) errors.sapMessageServer = 'El servidor de mensajes SAP es obligatorio.';
      const service = form.sapMessageServerService.trim();
      if (service && !(/^[0-9]{1,5}$/.test(service) && Number(service) >= 1 && Number(service) <= 65535)
          && !/^[A-Za-z][A-Za-z0-9_-]{0,63}$/.test(service))
        errors.sapMessageServerService = 'El servicio de mensajes SAP debe ser un puerto entre 1 y 65535 o un nombre de hasta 64 caracteres, comenzando con una letra y usando letras, números, guion o guion bajo.';
      if (!/^[a-zA-Z][a-zA-Z0-9]{2}$/.test(form.sapSystemId.trim())) errors.sapSystemId = 'El identificador del sistema SAP debe tener tres caracteres alfanuméricos y comenzar con una letra.';
      if (!form.sapLogonGroup.trim()) errors.sapLogonGroup = 'El grupo de acceso SAP es obligatorio.';
    } else errors.sapConnectionMode = 'Seleccione un modo RFC SAP válido.';
    if (form.credentialSource !== 'Manual') errors.credentialSource = 'La conexión SAP requiere una cuenta técnica con credencial protegida; PAM no está habilitado para RFC.';
  }

  if (kind === 'ActiveDirectoryLdap') {
    const timeout = Number(form.requestTimeoutSeconds);
    if (!Number.isInteger(timeout) || timeout < 5 || timeout > 60) {
      errors.requestTimeoutSeconds = 'El tiempo máximo LDAP debe ser un número entre 5 y 60 segundos.';
    }
    if (form.ldapAuthentication === 'Basic' && !form.useSsl) {
      errors.useSsl = 'La autenticación LDAP Basic requiere LDAPS/SSL.';
    }
    if (form.ldapAuthentication === 'Basic'
      && form.credentialSource !== 'PamWebService'
      && !form.username.trim()) {
      errors.username = 'La autenticación LDAP Basic requiere un usuario de bind.';
    }
    const usernameIncludesDomain = form.username.includes('\\') || form.username.includes('@');
    if (form.username.trim() && !usernameIncludesDomain
      && form.ldapAuthentication === 'Kerberos' && !form.domainDns.trim()) {
      errors.domainDns = 'Kerberos requiere el dominio DNS del usuario.';
    }
    if (form.username.trim() && !usernameIncludesDomain
      && form.ldapAuthentication === 'Ntlm' && !form.domainNetbios.trim()) {
      errors.domainNetbios = 'NTLM requiere el dominio NetBIOS del usuario.';
    }
  }

  return errors;
}
