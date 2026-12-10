# Sets de datos de prueba

Cada carpeta contiene un set ejecutable e identificable. Están registrados
**default**, visible como **Default (Prueba 1 - PR1)**, en [Default](Default),
**Demo**, en [Demo](Demo), y **PR2**, visible como **Prueba 2 - PR2**, en [Pr2](Pr2).
La política y descriptor del default están en
[`Application/TestData/Sets/Default`](../../../SATAxis.Application/TestData/Sets/Default).
El contenido se define en C# y en recursos incluidos en el ensamblado. Requiere
la compilación normal del producto luego de editarlo. La API no importa archivos
arbitrarios desde una ruta enviada por el usuario.

## Correos de las Personas de prueba

Mauro Dimare indicó aplicar a **todos los sets (Default y Demo)** estas
direcciones en `Person.Email`:

| Persona | Identificador | Email |
| --- | --- | --- |
| Ana Acosta | `aacosta` | `mdimare@novasys.com.ar` |
| Juan García | `jgarcia` | `mauro.dimare@gmail.com` |
| María Acosta | `macosta` | `m_dimare@yahoo.com.ar` |

Los demás titulares conservan su dirección generada. No se cambian
identificadores, cantidades ni la revisión 1 del escenario.

El cambio se incorpora al cargar el set con la versión recompilada. Modificar
estas definiciones no actualiza por sí solo una base ya instalada.

## Organización Agile en ambos sets

[AgileAccessScenario.json](Shared/AgileAccessScenario.json) define los siete
Roles Agile y las 43 parejas Rol–estructura. Las cuatro Tribes, ocho Squads y
dos Chapters tienen tres roles cada uno. El Guild de Identidades tiene un rol.
Cada pareja aporta un Permiso Técnico propio de Banca Operativa por `AD_NOVA`.
Las 64 asignaciones de Personas conservan su pareja original. La carga calcula
el acceso esperado por ese origen y selecciona la Cuenta principal AD como
receptora de Banca Operativa. La observación proviene del Conector.

El script `Sync-SATAxisAgileAdGroups.ps1` usa la misma definición para leer o
preparar los grupos globales de seguridad en `Grupos/Agile` de cada set. La
referencia física lleva `_PR1` en Default y carece de sufijo en Demo. El script
consulta la Cuenta principal y la asignación de cada legajo en la BD instalada
y verifica que coincidan con el escenario antes de vincular las cuentas de
cada OU. Sin parámetros hace lecturas. Con `-Apply` crea los grupos faltantes
y agrega las membresías previstas.

## Set Demo

La copia tiene su política, descriptor y generador de PublicId en
[`Application/TestData/Sets/Demo`](../../../SATAxis.Application/TestData/Sets/Demo),
y sus catorce archivos de contenido/lógica en `Demo/`. Conserva el modelo y las
cantidades del default y elimina los marcadores `_pr1`, `_PR1` y `PR1_` de sus
definiciones, fórmulas y referencias. Tiene PublicId, manifiesto y checkpoints
propios; no copia SID ni evidencia de identidad/observación física.

Mauro indicó quitar el marcador también de los destinos:

| Conector | Destino de Demo |
| --- | --- |
| Windows AD | `OU=SATAxis,DC=nova,DC=com,DC=ar` |
| SoftwareSecurity | `SoftwareSecurity` |
| SAT Control Stage | `SATCS` |
| Gestión Comercial | `BancoFederalGestionComercial` |

Enviar `"setIdentifier": "Demo"` o elegir Demo en el selector. Debe retirarse el
set administrado antes de cambiar. La carga define datos internos esperados;
no crea ni renombra los objetos físicos externos.

Demo conserva autenticación en parámetros protegidos `TestData.Demo.*` y puede
tomar autenticación protegida del default en su primera carga; no traslada su
destino, filtros ni ámbito. No modifica el perfil del default. Sus rutas de
perfil se configuran bajo `TestData:Demo:*ConnectionProfilePath` y variables
`SATAXIS_DEMO_*_PROFILE_PATH`. La recarga conserva autenticación y define los
destinos desde Demo. Nunca transformar el contenido de una contraseña.

`Invoke-SATAxisTestPhysicalDrift.ps1` sigue siendo un escenario físico específico
de PR1 y valida esos destinos antes de operar. No ejecutarlo para Demo; adaptar
o crear un escenario físico distinto requiere una petición y validación propias.

## Set PR2 y copia física de PR1

Autor: Mauro Dimare. Origen y alcance confirmados: **Default/PR1**.
PR2 conserva la definición lógica de Default, con los marcadores `PR1`/`pr1`
convertidos a `PR2`/`pr2`, revisión 1, 194 Personas y 517 Cuentas. Default conserva
su identificador `default`, PublicId y contenido; sólo cambia su nombre visible.
Demo conserva su definición. PR2 tiene sus propios PublicId, manifiesto,
checkpoints y perfiles AD/SQL `TestData.PR2.*`. La autenticación puede heredarse
protegida de Default; los destinos y el ámbito los define PR2. SAP usa el mismo
destino y perfil protegido operativo, con Cuentas de Gerentes terminadas en `_PR2`.

| Destino | PR2 |
| --- | --- |
| AD y ámbito del Conector | `OU=SATAxis_PR2,DC=nova,DC=com,DC=ar` |
| Gestión Comercial | `BancoFederalGestionComercial_PR2` |
| SoftwareSecurity | `SoftwareSecurity_PR2` |
| SAT Control Stage | `SATCS_PR2` |
| SAP | `JGARCIA_PR2`, `LSOSA_PR2`, `CSUAREZ_PR2`, `FALVAREZ_PR2` |

La preparación física **copia el estado real actual de PR1, incluidos sus desvíos**.
No ejecuta los generadores de desvíos fijos ni corrige las ausencias del origen.
Es una operación de desarrollo separada de cargar el set en SATAxis:

- `Copy-SATAxisPr1AdToPr2.ps1`: copia jerarquía, usuarios, grupos, atributos y
  membresías. Recibe la contraseña nueva como `SecureString` o por entrada oculta;
  no la incluye en archivos ni argumentos. Sólo reutiliza Cuentas/grupos cuyo
  GUID acredita su manifiesto de creación; rechaza objetos ajenos y membresías
  que salgan del ámbito acordado. Compara atributos y membresías al terminar.
- `Copy-SATAxisPr1SqlToPr2.ps1`: usa backup `COPY_ONLY` con checksum y restore
  sin `REPLACE`. Conserva objetos y datos, transforma texto de PR1 a PR2 sin
  alterar campos de secretos y verifica cada fila mediante hash por columna,
  cantidades y multiplicidad. Los rowversion se excluyen de esa comparación.
  Conserva los módulos cifrados por backup; no puede inspeccionar su texto.
- `Copy-SATAxisPr1SapToPr2.ps1`: copia las cuatro Cuentas desde sus orígenes
  `_PR1`, con roles directos, vigencias y bloqueo reales. La credencial
  administrativa de preparación viaja por entrada estándar privada y no cambia
  la Conexión técnica. Los destinos llevan una marca de propiedad para evitar
  adoptar Cuentas preexistentes ajenas. La contraseña SAP inicial se genera en
  memoria; no se copia ni registra la del origen.

Los tres scripts hacen **sólo lectura sin `-Apply`**. La preparación conserva
evidencia y manifiestos sin secretos bajo `artifacts/tests/pr2/physical`.
Una falla puede dejar una copia parcial aislada en PR2; no borra destinos para
repararla ni toca los objetos PR1. Revisar el resultado antes de repetir.
Los backups de copia quedan en la carpeta de backups del SQL Server de prueba.
Enviar `setIdentifier: "PR2"` para cargarlo una vez instalada la versión nueva;
continúa la regla de un único set administrado cargado por vez.

## Usuarios iniciales de las conexiones

Alcance indicado por Mauro Dimare para default y Demo. Las cinco conexiones de
cada set declaran sus usuarios iniciales con el sufijo `_ejemplo`.

| Conexión | Usuario inicial |
| --- | --- |
| Active Directory NOVA | `administrador_ejemplo` |
| Gestión Comercial, SoftwareSecurity y SAT Control Stage | `sa_ejemplo` |
| SAP | `SVC_SATAXIS_ejemplo` |

Cuando existe un perfil protegido configurado, la carga recupera la autenticación
de ese perfil.

## Cuentas de Cajeros

Mauro confirmó aplicar la corrección a Default y Demo. La definición termina
con 517 Cuentas por set: se retiran 46 Cuentas de Gestión Comercial sin
receptor, acceso esperado ni asignaciones. Se conserva la Cuenta principal y
cualquier Cuenta con necesidad justificada. Una asignación futura impide
retirar preventivamente sus Cuentas. El cálculo usa Aplicación y Conector
exactos, sin seleccionar Cuentas por Plataforma.

La depuración se limita a las Cuentas administradas por el manifiesto del set,
retira también sus identidades de Conector y actualiza el manifiesto. No toca
Cuentas de las plataformas externas ni incrementa la revisión 1. El cambio
aplica al cargar nuevamente el set con la versión actualizada; no modifica una
base ya instalada. Ver la [lista por Identidad, Posición y Cuenta](../../../../../docs/evidencias/192-cuentas-cajeros-retiradas-20261118.md).

## SAP en ambos sets

El escenario SAP elegido el 28/10/2026 agrega cuatro Cuentas para Juan García,
Laura Sosa, Carolina Suárez y Federico Álvarez, conservando su Cuenta principal
AD. Usa la política `{{Upper(MainAccountName)}}` y declara
`SVC_SATAXIS_ejemplo` como usuario inicial de la Conexión. La autenticación
operativa de `SVC_SATAXIS` se recupera del perfil protegido cuando está configurado.
Default conserva `_PR1`; Demo no usa ese sufijo.

Gestión Comercial incorpora los Permisos Técnicos SAP `SAP_BC_ENDUSER`,
`SAP_BC_SRV_USER` y `SAP_BC_BATCH_ADMIN`, requeridos por Gerente Zonal. Además,
`SAP_BC_SPOOL_ADMIN` queda catalogado sin requisito para generar excesos en Juan
y Laura. Cada set
mantiene revisión 1 y 27 Aplicaciones. La incorporación original de SAP llevó de 559 a 563 Cuentas; la depuración de Cajeros deja actualmente 517. No contiene
Roles Técnicos SAP compuestos ni precarga observaciones o resultados.

Los dos generadores físicos añaden dos faltantes, dos excesos SPOOL_ADMIN y
diez permisos esperados presentes. Federico queda totalmente conforme. Se puede ejecutar sólo SAP con `-SoloSap`; `-SoloValidar` sigue
siendo de lectura. La preparación física está separada de la carga del set y
exige el modelo actualizado antes de operar. Ver la [guía de SAP](../../../../../tools/SapTestDataSetup/README.md).

## Cargar y administrar

En Configuración → Datos de referencia, elegir una opción del catálogo y pulsar
**Cargar datos de prueba**. Sólo puede haber un set administrado por vez. Retirar
el actual antes de elegir otro; una carga parcial fallida también debe retirarse.
Desactivar conserva registros y no habilita coexistencia de sets.

Los endpoints administrativos `/api/configuration/demo/load`, `activate`,
`deactivate` y `remove` reciben `setIdentifier`. Omitirlo, enviar `null`, `""` o
sólo espacios elige default. Ejemplo de cuerpo para la carga predeterminada:

```json
{ "setIdentifier": "", "comment": "Carga del set default" }
```

Para un set registrado, enviar su identificador textual. Se normaliza Unicode
y se quitan espacios exteriores; se compara sin distinguir mayúsculas. El
catálogo se consulta en `/api/configuration/demo/sets`. Un identificador
desconocido se rechaza: no crea un set ni cambia nombres de Cuentas físicas.
El retiro exige una confirmación explícita en el diálogo de Configuración, sin transcribir una frase adicional.

## Editar el default

- `DefaultTestDataSet.EnterpriseScenario.cs`: núcleo empresarial e identidades.
- `DefaultTestDataSet.FormalOrganization.cs`: puestos y estructura formal.
- `DefaultTestDataSet.BranchTechnicalCatalog.cs` e
  `ImportedLocalTechnicalCatalog.cs`: catálogos y composiciones técnicas.
- `DefaultTestDataSet.DocumentedLocalScenario.cs`: definiciones documentadas.
- `DefaultTestDataSet.SoftwareSecurity*.cs`, `SatControlStage*.cs`,
  `DirectoryConnection.cs`, `AccountDiscovery.cs` y `AccountRecipients.cs`:
  conexiones, identidades, identificación y receptores.
- `DefaultTestDataSet.BusinessProcesses.cs`: procesos empresariales.
- `DefaultTestDataSet.cs`: checkpoints, activación, retiro acotado y manifiesto.

Mantener la revisión 1, los PublicId y las referencias externas actuales. Las
13 Cuentas AD reales no pueden cargar observación física sintética ni secretos
en archivos. El identificador del set es independiente del prefijo/sufijo de su
contenido: default conserva `SATAXIS-TEST-`, `_pr1` y las referencias existentes.

## Agregar otro set

1. Crear una carpeta con nombre reconocible y una implementación de `ITestDataSet`.
   Declarar `TestDataSetDefinition` con ID único, nombre, descripción, revisión y
   cantidades finales propias; `IsDefault=false`. Reservar `default` al actual.
2. Implementar todas las operaciones: estado, carga idempotente, activación,
   desactivación y retiro. Incluir manifiesto/checkpoints que registren también
   cargas parciales. Usar claves propias para su estado; nunca reclamar como
   propios registros retenidos de otro set ni retirar filas sólo por prefijo.
3. Definir sus datos y relaciones completos. Conservar datos ajenos, historia no
   purgable y credenciales protegidas. Elegir explícitamente las conexiones y
   nombres físicos; no renombrar ni crear automáticamente identidades externas.
4. Generar PublicId propios con `TestDataPublicIds.ForSet<TEntity>(identifier,
   clavesFuncionales)`. El default conserva el algoritmo anterior sin cambios.
   Validar también códigos únicos frente a registros retenidos después del retiro.
5. Registrar la implementación en `DependencyInjection.cs` como
   `AddScoped<ITestDataSet, NombreDelSet>()`, junto al default. El catálogo, la API,
   el selector y el Worker consumen ese registro; no duplicar switches por ID.
6. Probar ciclo completo, propiedad parcial, retiro, recarga, IDs, cantidades,
   ambigüedades, concurrencia y progreso en SQL aislado. Medir cada prueba backend
   y excluir del flujo rápido las que alcancen diez segundos.

Antes de cada nueva solicitud de cambiar datos, preguntar **default, todos u
otro identificador**. Las adaptaciones necesarias por un desarrollo se aplican
a todos los sets salvo indicación expresa. Para el desarrollo inicial del
catálogo, Mauro indicó trabajar sólo sobre default.
