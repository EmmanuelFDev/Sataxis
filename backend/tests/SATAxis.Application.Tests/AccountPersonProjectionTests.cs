using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class AccountPersonProjectionTests
{
    [Fact]
    public void AccountPlanIgnoresNotesButRetainsIdentityRevisionsAndEmployment()
    {
        var person = new Person { EmployeeNumber = "P1", FirstName = "Ana", LastName = "Test", Notes = "A", RowVersion = [1] };
        var original = ApplicationConnectorAccountRecipientAccessService.AccountPersonInputsHash(person);
        person.Notes = "B";
        person.RowVersion = [2];
        Assert.Equal(original, ApplicationConnectorAccountRecipientAccessService.AccountPersonInputsHash(person));
        person.FirstName = "Otra";
        Assert.NotEqual(original, ApplicationConnectorAccountRecipientAccessService.AccountPersonInputsHash(person));
        person.FirstName = "Ana";
        person.EmploymentStatus = "Inactive";
        Assert.NotEqual(original, ApplicationConnectorAccountRecipientAccessService.AccountPersonInputsHash(person));
        Assert.False(PersonUpdateSnapshot.ChangesUserProfile(new UpdateIntent(["notes"], ["notes"])));
        Assert.True(PersonUpdateSnapshot.ChangesUserProfile(new UpdateIntent(["email", "notes"], ["notes", "email"])));
        Assert.False(ApplicationConnectorAccountRecipientAccessService.AllowsIndependentNotes("{}", new(["notes"], ["notes"])));
    }
}
