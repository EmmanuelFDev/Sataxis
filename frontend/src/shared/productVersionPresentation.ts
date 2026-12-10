import type { ProductBuildInfo } from '@/services/api';

export function formatProductVersion(version: string, build: ProductBuildInfo | null) {
  return build?.channel === 'qa'
    ? build.rcTag ?? `v${version}-qa.${build.qaSequence}`
    : `v${version}`;
}
