using AutoPro.Domain.Common;
using Xunit;

namespace AutoPro.Domain.Tests;

public sealed class AuditEntryTests
{
    [Fact]
    public void Constructor_StoresRequiredAuditInformation()
    {
        var entry = new AuditEntry("admin", "Create", "Vehicle", "42");

        Assert.Equal("admin", entry.Actor);
        Assert.Equal("Create", entry.Action);
        Assert.Equal("Vehicle", entry.EntityName);
        Assert.Equal("42", entry.EntityId);
        Assert.True(entry.OccurredAtUtc <= DateTime.UtcNow);
    }

    [Theory]
    [InlineData("", "Create", "Vehicle")]
    [InlineData("admin", "", "Vehicle")]
    [InlineData("admin", "Create", "")]
    public void Constructor_RejectsMissingRequiredValues(string actor, string action, string entity)
    {
        Assert.Throws<ArgumentException>(() => new AuditEntry(actor, action, entity));
    }
}
