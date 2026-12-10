import { BusinessFlowGrid } from "../components/BusinessFlowGrid";
import { DataLineagePanel } from "../components/DataLineagePanel";
import { EnterpriseOperationsHeader } from "../components/EnterpriseOperationsHeader";
import { OperationsModulesGrid } from "../components/OperationsModulesGrid";

export function EnterpriseOperationsPage() {
  return (
    <div className="operationsExperience">
      <EnterpriseOperationsHeader />
      <BusinessFlowGrid />
      <OperationsModulesGrid />
      <DataLineagePanel />
    </div>
  );
}
