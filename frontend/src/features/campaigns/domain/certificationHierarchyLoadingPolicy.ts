export type CertificationHierarchyLoadingPolicy = {
  maxAutoExpandDepth: number;
  observerSettleMs: number;
} & (
  | { mode: 'viewport' }
  | {
    mode: 'paged';
    pageSize: number;
    paginationDepth: number;
  }
);
