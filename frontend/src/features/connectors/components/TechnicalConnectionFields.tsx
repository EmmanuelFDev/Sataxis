import { FormGrid, FormItem } from '@/shared/ui/FormLayout/FormLayout';
import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { normalizeKind } from '../connectorModel';
import type { TechnicalConnectionForm } from '../connectorTypes';
import type { TechnicalConnectionValidationErrors } from '../technicalConnectionValidation';

type UpdateForm = <K extends keyof TechnicalConnectionForm>(key: K, value: TechnicalConnectionForm[K]) => void;

export function TechnicalConnectionFields({ form, update, errors = {} }: {
  form: TechnicalConnectionForm;
  update: UpdateForm;
  errors?: TechnicalConnectionValidationErrors;
}) {
  const kind = normalizeKind(form.type);
  const text = (key: keyof TechnicalConnectionForm, label: string, hint?: string, required = false) => <FormItem key={key} label={label} htmlFor={`connection-${key}`} hint={hint} required={required} error={errors[key]}><Input id={`connection-${key}`} required={required} aria-invalid={Boolean(errors[key])} value={String(form[key])} onChange={event => update(key, event.target.value)} /></FormItem>;
  const choice = (key: keyof TechnicalConnectionForm, label: string, choices: Array<[string, string]>, required = false) => <FormItem label={label} required={required} error={errors[key]}><Select value={String(form[key])} onValueChange={value => { update(key, typeof form[key] === 'boolean' ? value === 'true' : value); if (key === 'useSsl' && ['389', '636'].includes(form.port)) update('port', value === 'true' ? '636' : '389'); }}><SelectTrigger aria-label={label} aria-invalid={Boolean(errors[key])}><SelectValue /></SelectTrigger><SelectContent>{choices.map(([value, caption]) => <SelectItem key={value} value={value}>{caption}</SelectItem>)}</SelectContent></Select></FormItem>;
  if (kind === 'ActiveDirectoryLdap') return <FormGrid cols={2}>
    {text('host', 'Servidor LDAP / controlador de dominio')}
    {choice('useSsl', 'Transporte LDAP', [['false', 'LDAP'], ['true', 'LDAPS (SSL)']])}
    {text('port', 'Puerto LDAP', undefined, true)}
    {text('requestTimeoutSeconds', 'Tiempo máximo LDAP (segundos)', 'Entre 5 y 60 segundos; predeterminado: 30.', true)}
    {choice('ldapAuthentication', 'Autenticación LDAP', [['Negotiate', 'Negotiate'], ['Kerberos', 'Kerberos'], ['Ntlm', 'NTLM'], ['Basic', 'Basic (requiere LDAPS)'], ['Anonymous', 'Anónimo']])}
    {form.ldapAuthentication === 'Kerberos' && text('domainDns', 'Dominio DNS / realm Kerberos', 'Opcional si el usuario ya incluye su dominio.')}
    {form.ldapAuthentication === 'Ntlm' && text('domainNetbios', 'Dominio NetBIOS', 'Opcional si el usuario ya incluye DOMINIO\\usuario.')}
    {form.ldapAuthentication === 'Negotiate' && (form.domainDns || form.domainNetbios) && <>{text('domainDns', 'Dominio DNS configurado')}{text('domainNetbios', 'Dominio NetBIOS configurado')}</>}
    {form.ldapAuthentication === 'Basic' && <p className="text-subtitle-color">Basic requiere LDAPS y un usuario de bind con DN, UPN o DOMINIO\usuario.</p>}
  </FormGrid>;
  if (kind === 'SqlServer') return <FormGrid cols={2}>
    {text('sqlServer', 'Servidor SQL', 'Servidor, instancia o servidor,puerto.')}{text('sqlDatabase', 'Base de datos')}
    {choice('sqlIntegratedSecurity', 'Autenticación SQL', [['true', 'Windows: identidad del servicio'], ['false', 'Usuario y contraseña SQL']])}
    {choice('sqlEncrypt', 'Cifrado de conexión', [['true', 'Cifrado habilitado'], ['false', 'Sin cifrado requerido']])}
    {form.sqlEncrypt && choice('sqlTrustServerCertificate', 'Certificado del servidor', [['false', 'Validar certificado'], ['true', 'Aceptar certificado sin validar']])}
    <p className="text-placeholder-color text-xs">Las cuentas, tablas de accesos y operaciones se configuran en cada Conector.</p>
  </FormGrid>;
  if (kind === 'GenericOdbc') return <FormItem label="Cadena de conexión ODBC" htmlFor="connection-connectionString"
      required={!form.odbcDestinationConfigured} error={errors.connectionString}
      hint={form.odbcDestinationConfigured ? 'Dejala vacía para conservar el destino guardado.'
        : 'Las variables se completan con los valores de Credenciales.'}>
      <Input id="connection-connectionString" type="password" autoComplete="new-password" required={!form.odbcDestinationConfigured}
        placeholder="DSN=MiOrigen;UID={{username}};PWD={{password}};"
        aria-invalid={Boolean(errors.connectionString)} value={form.connectionString}
        onChange={event => update('connectionString', event.target.value)} />
    </FormItem>;
  if (kind === 'SapRoles' || kind === 'SapHana') return <FormGrid cols={2}>
    {choice('sapConnectionMode', 'Modo de conexión SAP', [['Direct', 'Directa (servidor de aplicaciones)'], ['LoadBalanced', 'Balanceada (grupo de acceso)']], true)}
    {form.sapConnectionMode === 'Direct' ? <>
      {text('sapDestination', 'Servidor SAP (RFC clásico)', 'Nombre o dirección del servidor de aplicaciones.', true)}
      {text('sapSystemNumber', 'Número de sistema', 'Número de instancia de dos dígitos; por ejemplo, 00.', true)}
    </> : <>
      {text('sapMessageServer', 'Servidor de mensajes SAP', 'Nombre o dirección del servidor que selecciona la instancia del grupo.', true)}
      {text('sapMessageServerService', 'Servicio o puerto de mensajes SAP', 'Opcional. Vacío usa sapms seguido del SID. El puerto debe ser el informado por SAP.')}
      {text('sapSystemId', 'Identificador del sistema SAP (SID)', 'Tres caracteres; por ejemplo, R01.', true)}
      {text('sapLogonGroup', 'Grupo de acceso SAP', 'Grupo de logon configurado en SAP; por ejemplo, PUBLIC.', true)}
    </>}
    {text('sapClient', 'Mandante', 'Tres dígitos; conservar los ceros iniciales.', true)}
    {text('sapLanguage', 'Idioma', 'Código SAP de una o dos letras; por ejemplo, ES.', true)}
    <p className="text-subtitle-color">Roles ABAP sobre usuarios existentes, también en SAP sobre HANA. Asignar y revocar requiere los permisos de la cuenta técnica; una prueba de conexión correcta no valida esas operaciones.</p>
  </FormGrid>;
  if (kind === 'AS400Adapter') return <FormGrid cols={2}>
    {text('host', 'Servidor IBM i / AS400')}{text('port', 'Puerto', undefined, true)}{text('as400Library', 'Biblioteca predeterminada (opcional)')}
    <FormItem label="DSN ODBC (opcional)"><Input aria-label="DSN ODBC" type="password" autoComplete="new-password" value={form.as400Dsn} onChange={event => update('as400Dsn', event.target.value)} /></FormItem>
    <p className="text-subtitle-color">El adaptador productivo no está habilitado. Grupos, listas de autorización y objetos se definen en el Conector y sus accesos.</p>
  </FormGrid>;
  if (kind === 'PowerShell' || kind === 'CommandLine') return <p className="text-subtitle-color">El proceso se ejecuta en el equipo del Worker. Los comandos y su tiempo máximo se definen en el Conector; la cuenta técnica se configura aquí sólo si el adaptador la necesita.</p>;
  if (kind === 'GenericRestApi') return <FormGrid cols={2}>
    {text('host', 'URL base del API')}{choice('restAuthentication', 'Autenticación', [['None', 'Sin autenticación'], ['Basic', 'Usuario y contraseña'], ['Bearer', 'Bearer token'], ['ApiKey', 'API key']])}{text('requestTimeoutSeconds', 'Tiempo máximo (segundos)', undefined, true)}
    {form.restAuthentication === 'Bearer' && <FormItem label="Bearer token"><Input aria-label="Bearer token" type="password" autoComplete="new-password" value={form.accessToken} onChange={event => update('accessToken', event.target.value)} /></FormItem>}
    {form.restAuthentication === 'ApiKey' && <>{text('apiKeyHeader', 'Cabecera de API key')}<FormItem label="API key"><Input aria-label="API key" type="password" autoComplete="new-password" value={form.apiKey} onChange={event => update('apiKey', event.target.value)} /></FormItem></>}
  </FormGrid>;
  return <FormGrid cols={2}>{text('host', 'Servidor o endpoint')}<FormItem label="Cadena de conexión"><Textarea aria-label="Cadena de conexión" value={form.connectionString} onChange={event => update('connectionString', event.target.value)} /></FormItem></FormGrid>;
}
