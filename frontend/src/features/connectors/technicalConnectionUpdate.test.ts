import { describe, expect, it } from 'vitest';
import { buildTechnicalConnectionEdits } from './technicalConnectionUpdate';
import { validateTechnicalConnectionForm } from './technicalConnectionValidation';
import { emptyTechnicalConnectionForm, defaultsForTechnicalConnectionType, formFromTechnicalConnection } from './technicalConnectionModel';

describe('Edición parcial de Conexión Técnica', () => {
  it('no reenvía servidor, dominio ni credenciales al cambiar sólo el tiempo de espera', () => {
    const before = { ...emptyTechnicalConnectionForm, id: 'conexion', code: 'AD', name: 'Directorio',
      technicalPlatformId: 'plataforma', host: 'ldap.invalid', domainDns: 'example.invalid', requestTimeoutSeconds: '20',
      configurationJson: '{"ldapServer":"ldap.invalid","domainDns":"example.invalid","timeoutSeconds":20}' };
    const result = buildTechnicalConnectionEdits(before, { ...before, requestTimeoutSeconds: '30' }, 'version');
    expect(result.patch?.changes).toEqual({ configuration: { timeoutSeconds: '30' } });
    expect(result.credentials).toEqual({});
  });

  it('representa las bajas de opciones con null, también al cambiar de tecnología', () => {
    const before = { ...emptyTechnicalConnectionForm, id: 'conexion', code: 'AD', name: 'Directorio',
      technicalPlatformId: 'plataforma', host: 'ldap.invalid', username: 'dominio\\usuario',
      configurationJson: '{"ldapServer":"ldap.invalid"}' };
    const clear = buildTechnicalConnectionEdits(before, { ...before, username: '' }, 'version');
    expect(clear.patch?.changes.configuration?.username).toBeNull();
    const after = { ...defaultsForTechnicalConnectionType(before, 'SqlServer'), sqlServer: 'sql.invalid' };
    const change = buildTechnicalConnectionEdits(before, after, 'version');
    expect(change.patch?.changes.type).toBe('SqlServer');
    expect(change.patch?.changes.configuration?.ldapServer).toBeNull();
    expect(change.patch?.changes.configuration?.sqlServer).toBe('sql.invalid');
    expect(change.credentials).toEqual({});
  });

  it('retira los alias anteriores al editar la opción y los conserva si no se editó', () => {
    const before = { ...emptyTechnicalConnectionForm, id: 'conexion', code: 'AD', name: 'Directorio',
      technicalPlatformId: 'plataforma', host: 'ldap.invalid', ldapAuthentication: 'Negotiate' as const,
      configurationJson: '{"ldapServer":"ldap.invalid","authenticationType":"Negotiate"}' };
    const unchanged = buildTechnicalConnectionEdits(before, { ...before, name: 'Otro nombre' }, 'version');
    expect(unchanged.patch?.changes.configuration).toBeUndefined();
    const changed = buildTechnicalConnectionEdits(before, { ...before, ldapAuthentication: 'Kerberos' }, 'version');
    expect(changed.patch?.changes.configuration?.authenticationType).toBeNull();
    expect(changed.patch?.changes.configuration?.ldapAuthentication).toBe('Kerberos');
  });
  it('separa la cadena ODBC del PATCH y conserva la credencial al editar otros campos', () => {
    const before = { ...emptyTechnicalConnectionForm, id: 'odbc', type: 'GenericOdbc' as const, name: 'ODBC' };
    const rename = buildTechnicalConnectionEdits(before, { ...before, name: 'ODBC Aplicación' }, 'version');
    expect(rename.patch?.changes).toEqual({ name: 'ODBC Aplicación' });
    expect(rename.credentials).toEqual({});

    const connectionString = 'Driver={ODBC Driver 17 for SQL Server};Server=sql.invalid;Database=app;Trusted_Connection=Yes';
    const rotate = buildTechnicalConnectionEdits(before, { ...before, connectionString }, 'version');
    expect(rotate.patch).toBeNull();
    expect(rotate.credentials).toEqual({ odbcConnectionString: connectionString });
  });
  it('guarda la cuenta técnica ODBC con el usuario en configuración y la contraseña protegida', () => {
    const before = { ...emptyTechnicalConnectionForm, id: 'odbc', type: 'GenericOdbc' as const };
    const split = { ...before, username: ' cuenta ', password: 'secreto;ficticio' };
    const credentials = buildTechnicalConnectionEdits(before, split, 'version');
    expect(credentials.patch?.changes).toEqual({ configuration: { username: 'cuenta' } });
    expect(credentials.credentials).toEqual({ password: 'secreto;ficticio' });
    const returnToChain = buildTechnicalConnectionEdits(split, { ...split, username: '', password: '' }, 'version');
    expect(returnToChain.patch?.changes).toEqual({ configuration: { username: null } });
    expect(returnToChain.credentials).toEqual({});
  });
  it('usa el mismo canal protegido al pasar de campos ODBC a una cadena con variables', () => {
    const before = formFromTechnicalConnection({
      id: 'odbc', type: 'GenericOdbc', configuration: {
        odbcConnectionMode: 'Fields', odbcDsn: 'OrigenLocal', odbcAuthentication: 'UserPassword', username: 'cuenta',
      },
      secretState: { keys: ['password'] },
    });
    const rename = buildTechnicalConnectionEdits(before, { ...before, name: 'Nombre nuevo' }, 'version');
    expect(rename.patch?.changes).toEqual({ name: 'Nombre nuevo' });
    expect(validateTechnicalConnectionForm(before).connectionString).toBeUndefined();

    const template = 'DSN=OrigenLocal;UserID={{username}};LoginSecret={{password}};';
    const after = { ...before, connectionString: template };
    const edit = buildTechnicalConnectionEdits(before, after, 'version');
    expect(edit.patch?.changes).toEqual({ configuration: { odbcConnectionMode: 'ConnectionString', odbcDsn: null, odbcAuthentication: null } });
    expect(edit.credentials).toEqual({ odbcConnectionString: template });
    expect(validateTechnicalConnectionForm(after).password).toBeUndefined();
  });
  it('requiere una cadena manual al crear ODBC y permite conservar la guardada al editar', () => {
    const create = defaultsForTechnicalConnectionType(emptyTechnicalConnectionForm, 'GenericOdbc');
    expect(validateTechnicalConnectionForm(create).connectionString).toBeDefined();
    expect(validateTechnicalConnectionForm({ ...create, connectionString: 'DSN=MiOrigen;' }).connectionString).toBeUndefined();
    expect(validateTechnicalConnectionForm({ ...create, connectionString: 'DSN=MiOrigen;' }).password).toBeUndefined();
    const template = { ...create, connectionString: 'DSN=MiOrigen;UID=cuenta;PWD={{password}};' };
    expect(validateTechnicalConnectionForm(template).username).toBeUndefined();
    expect(validateTechnicalConnectionForm(template).password).toBeDefined();
    expect(validateTechnicalConnectionForm({ ...template, password: 'prueba' }).password).toBeUndefined();
    const existing = formFromTechnicalConnection({
      id: 'odbc', type: 'GenericOdbc', configuration: {},
      secretState: { keys: ['odbcConnectionString'] },
    });
    expect(validateTechnicalConnectionForm(existing).connectionString).toBeUndefined();
  });

  it('transporta el Motivo fuera de la configuración de la Conexión Técnica', () => {
    const before = { ...emptyTechnicalConnectionForm, id: 'conexion', code: 'TC', name: 'Conexión' };
    const result = buildTechnicalConnectionEdits(before, { ...before, description: 'Descripción nueva',
      operationReason: 'Actualizar la descripción' }, 'version');
    expect(result.patch).toEqual({ rowVersion: 'version', operationReason: 'Actualizar la descripción',
      changes: { description: 'Descripción nueva' } });
    expect(result.credentials).toEqual({});
  });
});
