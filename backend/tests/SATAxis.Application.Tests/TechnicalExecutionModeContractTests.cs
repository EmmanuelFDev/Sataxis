using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class TechnicalExecutionModeContractTests
{
    [Theory]
    [InlineData("SapRoles")]
    [InlineData("SapHana")]
    public void SapOverridesCannotEnableRetriesCommandsOrRollback(string connectorType)
    {
        var connector = new Connector();
        typeof(Connector).GetProperty(nameof(Connector.TechnicalConnection))!
            .SetValue(connector, new TechnicalConnection { Type = connectorType });
        foreach (var operation in new[] { "Grant", "Revoke", "Rollback" })
        {
            var permission = ConnectorOperationConfigurationService.Resolve(connector, null,
                new TechnicalPermissionOperation { OperationType = operation, ExecutionMode = "Automatic",
                    MaxRetries = 3, IdempotencyMode = "Executor", CommandTemplate = "No ejecutar" });
            var role = ConnectorOperationConfigurationService.Resolve(connector, null,
                new TechnicalRoleOperation { OperationType = operation, ConfigurationSource = "Override", ExecutionMode = "Automatic",
                    MaxRetries = 3, IdempotencyMode = "Executor", CommandTemplate = "No ejecutar" });
            foreach (var effective in new[] { permission, role })
            {
                Assert.Equal(operation == "Rollback" ? "Unavailable" : "Automatic", effective.ExecutionMode);
                Assert.Equal(0, effective.MaxRetries);
                Assert.Equal("None", effective.IdempotencyMode);
                Assert.Null(effective.CommandTemplate);
            }
        }
    }

    [Theory]
    [InlineData(typeof(PutConnectorOperationRequest))]
    [InlineData(typeof(ConnectorAccessMechanismOperation))]
    [InlineData(typeof(PutTechnicalPermissionOperationRequest))]
    [InlineData(typeof(PutTechnicalRoleOperationRequest))]
    public void OperationContractsRejectRetiredAndUnknownModes(Type contract)
    {
        var instance = Activator.CreateInstance(contract)!;
        var context = new ValidationContext(instance) { MemberName = "ExecutionMode" };
        foreach (var mode in new[] { "TaskOnly", "Manual", "Unknown" })
            Assert.False(Validator.TryValidateProperty(mode, context, []));
        Assert.True(Validator.TryValidateProperty("Automatic", context, []));
        Assert.Equal(contract != typeof(PutTechnicalRoleOperationRequest),
            Validator.TryValidateProperty("Unavailable", context, []));
        Assert.Equal(contract == typeof(PutTechnicalPermissionOperationRequest),
            Validator.TryValidateProperty("InheritConnector", context, []));
    }

    [Theory]
    [InlineData("ActiveDirectoryLdap", "Automatic", "Unavailable")]
    [InlineData("SqlServer", "Automatic", "Automatic")]
    [InlineData("PowerShell", "Unavailable", "Unavailable")]
    [InlineData("CommandLine", "Unavailable", "Unavailable")]
    [InlineData("SapRoles", "Automatic", "Unavailable")]
    [InlineData("SapHana", "Automatic", "Unavailable")]
    [InlineData("AS400Adapter", "Unavailable", "Unavailable")]
    public void InheritedOperationsUseOnlyImplementedDefaults(string connectorType, string expectedMode, string expectedRollbackMode)
    {
        var connector = new Connector();
        typeof(Connector).GetProperty(nameof(Connector.TechnicalConnection))!
            .SetValue(connector, new TechnicalConnection { Type = connectorType });
        foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" })
        {
            var permission = ConnectorOperationConfigurationService.Resolve(connector, null,
                new TechnicalPermissionOperation { OperationType = operation, ExecutionMode = "InheritConnector" });
            var role = ConnectorOperationConfigurationService.Resolve(connector, null,
                new TechnicalRoleOperation { OperationType = operation, ConfigurationSource = "Inherited" });
            var expectedOperationMode = operation == "Rollback" ? expectedRollbackMode : expectedMode;
            Assert.Equal(expectedOperationMode, permission.ExecutionMode);
            Assert.Equal(expectedOperationMode, role.ExecutionMode);
            if (expectedOperationMode == "Unavailable")
            {
                Assert.Equal(0, permission.MaxRetries);
                Assert.Equal(0, role.MaxRetries);
            }
        }
    }
}
