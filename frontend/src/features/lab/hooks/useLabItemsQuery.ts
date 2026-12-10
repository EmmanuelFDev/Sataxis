import { useState, useMemo, useCallback } from 'react';
import { normalizeSearchText } from '@/shared/utils/textSearch';

export interface LabItem {
  id: number;
  title: string;
  subtitle: string;
  badge: string;
  description: string;
  tags: string[];
  priority: 'Alta' | 'Media' | 'Baja';
  status: 'Active' | 'Inactive';
  selectedPeopleIds?: string[];
  selectedOrgIds?: string[];
  selectedDualIds?: string[];
  children?: LabItem[];
}

const INITIAL_DEMO_ITEMS: LabItem[] = [
  {
    id: 1,
    title: 'Tarea ENG-100 (Épica de Autenticación)',
    subtitle: 'Módulo central de autenticación y sesiones',
    badge: 'Feature',
    description: 'Descripción detallada de la épica ENG-100 con subtareas asignadas.',
    tags: ['Auth', 'SATAxis-Lab'],
    priority: 'Alta',
    status: 'Active',
    selectedPeopleIds: [],
    selectedOrgIds: [],
    selectedDualIds: [],
    children: [
      {
        id: 101,
        title: 'Subtarea ENG-101: Integración OAuth2',
        subtitle: 'Soporte para Google y Microsoft SSO',
        badge: 'Feature',
        description: 'Implementar el handshake y callbacks OAuth2.',
        tags: ['OAuth', 'Backend'],
        priority: 'Alta',
        status: 'Active',
        selectedPeopleIds: [],
        selectedOrgIds: [],
        selectedDualIds: [],
        children: [
          {
            id: 1011,
            title: 'ENG-101.1: Configuración de claves secretas DPAPI',
            subtitle: 'Almacenamiento seguro por usuario',
            badge: 'Security',
            description: 'Guardar secrets en Windows DPAPI de forma encriptada.',
            tags: ['Security', 'DPAPI'],
            priority: 'Alta',
            status: 'Active',
          }
        ]
      },
      {
        id: 102,
        title: 'Subtarea ENG-102: Renovación de Tokens JWT',
        subtitle: 'Mecanismo de refresh token silencioso',
        badge: 'Security',
        description: 'Manejo automático del ciclo de expiración y rotación.',
        tags: ['JWT', 'Security'],
        priority: 'Media',
        status: 'Active',
      }
    ]
  },
  {
    id: 2,
    title: 'Tarea ENG-101 (Refactor UI SplitLayout)',
    subtitle: 'Estandarización de tablas y paneles',
    badge: 'Feature',
    description: 'Mejoras visuales y soporte para tablas recursivas / jerárquicas.',
    tags: ['UI', 'Frontend'],
    priority: 'Media',
    status: 'Active',
    selectedPeopleIds: [],
    selectedOrgIds: [],
    selectedDualIds: [],
    children: [
      {
        id: 201,
        title: 'Subtarea ENG-201: Soporte de childKey en SplitLayout',
        subtitle: 'Alternancia automática entre DataGrid y RecursiveFlexTable',
        badge: 'Feature',
        description: 'Capacidad de mostrar jerarquías anidadas con toggle buttons.',
        tags: ['Recursive', 'UI'],
        priority: 'Alta',
        status: 'Active',
      }
    ]
  },
  ...Array.from({ length: 28 }, (_, i) => ({
    id: i + 3,
    title: `Tarea ENG-${102 + i}`,
    subtitle: `Subtítulo para tarea ${102 + i}`,
    badge: (i % 3 === 0 ? 'Bug' : i % 3 === 1 ? 'Feature' : 'Security') as 'Bug' | 'Feature' | 'Security',
    description: `Descripción detallada de la tarea ENG-${102 + i}. Este elemento demuestra la edición en vivo dentro del panel lateral estandarizado.`,
    tags: [`Tag-${i + 3}`, 'SATAxis-Lab'],
    priority: (i % 3 === 0 ? 'Alta' : i % 3 === 1 ? 'Media' : 'Baja') as 'Alta' | 'Media' | 'Baja',
    status: (i % 4 === 0 ? 'Inactive' : 'Active') as 'Active' | 'Inactive',
    selectedPeopleIds: [],
    selectedOrgIds: [],
    selectedDualIds: [],
  }))
];

export interface UseLabItemsQueryOptions {
  initialPageSize?: number;
}

export function useLabItemsQuery(options: UseLabItemsQueryOptions = {}) {
  const [pageSize, setPageSize] = useState(options.initialPageSize ?? 10);
  const [itemsList, setItemsList] = useState<LabItem[]>(INITIAL_DEMO_ITEMS);
  const [page, setPage] = useState(1);
  const [statusFilter, setStatusFilter] = useState<'all' | 'Active' | 'Inactive'>('Active');
  const [search, setSearch] = useState('');
  const [loading, setLoading] = useState(false);

  // Reset page when search or status filter changes
  const handleSetSearch = useCallback((newSearch: string) => {
    setSearch(newSearch);
    setPage(1);
  }, []);

  const handleSetStatusFilter = useCallback((filter: 'all' | 'Active' | 'Inactive') => {
    setStatusFilter(filter);
    setPage(1);
  }, []);

  // Filter items based on statusFilter and search query
  const filteredItems = useMemo(() => {
    return itemsList.filter((item) => {
      if (statusFilter !== 'all' && item.status !== statusFilter) return false;
      if (search) {
        const query = normalizeSearchText(search);
        return (
          normalizeSearchText(item.title).includes(query) ||
          normalizeSearchText(item.subtitle).includes(query) ||
          normalizeSearchText(item.description).includes(query)
        );
      }
      return true;
    });
  }, [itemsList, statusFilter, search]);

  const handleSetPage = useCallback((newPage: number | ((prev: number) => number), newPageSize?: number) => {
    setLoading(true);
    setPage(newPage);
    if (typeof newPageSize === 'number' && newPageSize > 0) {
      setPageSize(newPageSize);
    }
    setTimeout(() => {
      setLoading(false);
    }, 150);
  }, []);

  const displayedItems = useMemo(() => {
    const start = (page - 1) * pageSize;
    return filteredItems.slice(start, start + pageSize);
  }, [filteredItems, page, pageSize]);

  const totalResults = filteredItems.length;
  const totalPages = Math.max(1, Math.ceil(totalResults / pageSize));

  const refresh = useCallback(() => {
    setLoading(true);
    const timer = setTimeout(() => setLoading(false), 200);
    return () => clearTimeout(timer);
  }, []);

  const addItem = useCallback((newItem: Omit<LabItem, 'id'>) => {
    const created: LabItem = {
      id: Date.now(),
      ...newItem,
    };
    setItemsList((prev) => [created, ...prev]);
    return created;
  }, []);

  const removeItem = useCallback((id: number) => {
    setItemsList((prev) => prev.filter((item) => item.id !== id));
  }, []);

  const removeAllItems = useCallback(() => {
    setItemsList([]);
  }, []);

  return {
    items: displayedItems,
    allItems: itemsList,
    total: totalResults,
    totalPages,
    page,
    pageSize,
    setPage: handleSetPage,
    setPageSize,
    search,
    setSearch: handleSetSearch,
    statusFilter,
    setStatusFilter: handleSetStatusFilter,
    totalCount: itemsList.length,
    hasActiveFilters: Boolean(search.trim().length > 0 || statusFilter !== 'Active'),
    onClearFilters: () => {
      setStatusFilter('Active');
      setSearch('');
      setPage(1);
    },
    loading,
    refresh,
    addItem,
    removeItem,
    removeAllItems,
  };
}
