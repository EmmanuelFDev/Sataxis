import type { AgileStructureDetailBase, AgileStructureSummaryBase } from '../../../shared/domain/agileCommon.types';
import type { AgileStructureDetailDto, AgileStructureSummaryDto } from './agileStructure.contracts';

export function mapAgileStructureSummaryBase(
  dto: AgileStructureSummaryDto,
): AgileStructureSummaryBase {
  return {
    id: dto.id,
    code: dto.code,
    name: dto.name,
    parentName: dto.parentName,
    ownerName: dto.ownerName,
    status: dto.status,
    validFrom: dto.validFrom,
    validTo: dto.validTo,
    memberCount: dto.memberCount,
    structureRoleConfigurationCount: dto.structureRoleConfigurationCount,
    pendingChangeCount: dto.pendingChangeCount,
    governedOperations: dto.governedOperations,
    pendingOperations: dto.pendingOperations ?? dto.governedOperations ?? [],
  };
}

export function mapAgileStructureDetailBase(
  dto: AgileStructureDetailDto,
): AgileStructureDetailBase {
  return {
    ...mapAgileStructureSummaryBase(dto),
    rowVersion: dto.rowVersion,
  };
}

export function assertAgileStructureContract(
  condition: boolean,
  message: string,
): asserts condition {
  if (!condition) throw new Error(message);
}
