import { useQueryClient } from '@tanstack/react-query';
import { useCallback } from 'react';
import {
  DOMAIN_DEPENDENCY_GRAPH,
  DOMAIN_PRIMARY_QUERY_KEY,
  DOMAIN_ORGANIZATION_CATALOGS,
  type DomainEntity,
} from '../utils/domainDependencyGraph';
import { organizationCatalogQueryKeys, queryKeyHasPrefix } from '../utils/invalidateOrganizationCatalogs';

/**
 * Hook centralizado para despachar invalidaciones reactivas de caché en SATAxis.
 *
 * Modo de uso (1 sola línea en cualquier guardado/mutación):
 * `await invalidateDomain('persons');`
 * `await invalidateDomain(['persons', 'responsibles']);`
 *
 * El despachador consulta el grafo de dependencias (`DOMAIN_DEPENDENCY_GRAPH`) e invalida
 * todas las consultas, catálogos y grillas relacionadas. Vuelve a consultar el dominio
 * mutado y las tablas/contadores del Organigrama afectados; sus dependencias quedan marcadas como stale y se actualizan al volver a usarse.
 *
 * La invalidación total por entidad se conserva porque también marca sus dependencias.
 * Cuando una mutación conoce el PublicId y el resultado completo, puede usar el parche granular
 * de caché sin introducir una segunda identidad en el frontend.
 */
export function useInvalidateDomain() {
  const queryClient = useQueryClient();

  return useCallback(
    async (
      entity: DomainEntity | DomainEntity[],
      options: { refreshPrimary?: boolean } = {},
    ) => {
      const entities = Array.isArray(entity) ? entity : [entity];
      const staleKeys = new Map<string, readonly unknown[]>();
      const primaryKeys = new Map<string, readonly unknown[]>();

      for (const ent of entities) {
        const dependencies = DOMAIN_DEPENDENCY_GRAPH[ent] || [];
        for (const queryKey of dependencies) {
          const keySerialized = JSON.stringify(queryKey);
          staleKeys.set(keySerialized, queryKey);
        }

        const primaryKey = DOMAIN_PRIMARY_QUERY_KEY[ent];
        primaryKeys.set(JSON.stringify(primaryKey), primaryKey);
        for (const queryKey of organizationCatalogQueryKeys(DOMAIN_ORGANIZATION_CATALOGS[ent] ?? [])) {
          primaryKeys.set(JSON.stringify(queryKey), queryKey);
        }
      }

      // Primero se marca todo el dominio y sus dependencias sin despertar queries
      // ocultas, detalles abiertos durante el cierre ni pantallas no montadas.
      await Promise.all(Array.from(staleKeys.values(), (queryKey) =>
        queryClient.invalidateQueries({
          queryKey,
          exact: false,
          refetchType: 'none',
        })
      ));

      // Refrescar la tabla propietaria y sus scopes; evitar dos requests cuando
      // el prefijo de la tabla ya incluye una tabla del Organigrama.
      const refreshKeys = [...primaryKeys.values()].filter((key, index, keys) =>
        !keys.some((parent, parentIndex) => parentIndex !== index && queryKeyHasPrefix(key, parent))
      );
      if (options.refreshPrimary !== false) {
        await Promise.all(refreshKeys.map((queryKey) =>
          queryClient.invalidateQueries({
            queryKey,
            exact: false,
            refetchType: 'active',
          })
        ));
      }
    },
    [queryClient]
  );
}

export default useInvalidateDomain;
