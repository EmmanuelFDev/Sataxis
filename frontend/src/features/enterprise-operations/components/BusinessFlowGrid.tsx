import { Link } from "react-router-dom";
import { enterpriseFlow } from "../domain/enterpriseOperationsContent";

export function BusinessFlowGrid() {
  return (
    <section className="businessFlowGrid">
      {enterpriseFlow.map((step) => (
        <Link key={step.title} className="businessFlowCard" to={step.to}>
          <strong>{step.title}</strong>
          <span>{step.detail}</span>
        </Link>
      ))}
    </section>
  );
}
