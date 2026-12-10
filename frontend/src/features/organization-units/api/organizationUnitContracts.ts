import type {
  OrganizationUnitCompanyOption,
  OrganizationUnitDto,
  OrganizationUnitPersonOption,
  OrganizationUnitTypeOption,
  SaveOrganizationUnitRequest as SaveRequest,
} from './organizationUnitSchemas';

export type OrganizationUnitStatus = OrganizationUnitDto['status'];
export type OrganizationUnit = OrganizationUnitDto;
export type OrganizationUnitType = OrganizationUnitTypeOption;
export type CompanyOption = OrganizationUnitCompanyOption;
export type PersonOption = OrganizationUnitPersonOption;
export type SaveOrganizationUnitRequest = SaveRequest;
