using System.Reflection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;

namespace SATAxis.Application.Tests;

public sealed class EntitySpecificDtoArchitectureTests
{
    [Fact]
    public void ConcretePutContractsInheritOnlyTechnicalMetadata()
    {
        var putTypes = typeof(PutRequest).Assembly.GetTypes()
            .Where(type => type is { IsAbstract: false, IsClass: true }
                           && type != typeof(PutRequest)
                           && typeof(PutRequest).IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(putTypes);
        Assert.All(putTypes, type =>
        {
            Assert.Equal(typeof(PutRequest), type.BaseType);
            Assert.True(type.IsSealed, $"{type.FullName} debe ser sellado para no convertirse en una base de campos de negocio.");
        });
    }

    [Fact]
    public void SharedDtoBasesContainOnlyRequestAndTechnicalMetadata()
    {
        Assert.Equal(
            new[] { nameof(PutRequest.OperationReason), nameof(PutRequest.RequestedProperties), nameof(PutRequest.RowVersion) },
            DeclaredPublicProperties(typeof(PutRequest)));
        Assert.Equal(
            new[] { "CreatedAt", "DeletedAt", "Id", "IsDeleted", "RowVersion", "UpdatedAt" },
            DeclaredPublicProperties(typeof(DynamicPublicEntityDto)));
        Assert.Equal(
            new[] { "CreatedAt", "DeletedAt", "IsDeleted", "RowVersion", "UpdatedAt" },
            DeclaredPublicProperties(typeof(DynamicRelatedEntityDto)));
    }

    [Fact]
    public void PersonAndAgileImpactEndpointsUseDifferentPublicContracts()
    {
        var personRequest = new PersonAccessImpactRequest(false, true, "Persona", true, "person-key");
        var agileRequest = new AgileAssignmentAccessImpactRequest(false, true, "Agile", true, "agile-key");

        Assert.NotEqual(personRequest.GetType(), agileRequest.GetType());
        Assert.Equal("Persona", personRequest.ToCommand().Reason);
        Assert.Equal("Agile", agileRequest.ToCommand().Reason);
    }

    private static string[] DeclaredPublicProperties(Type type) => type
        .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
        .Select(property => property.Name)
        .Order(StringComparer.Ordinal)
        .ToArray();
}
