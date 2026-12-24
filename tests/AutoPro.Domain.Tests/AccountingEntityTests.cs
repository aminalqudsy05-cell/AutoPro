using AutoPro.Domain.Accounting;
using Xunit;

namespace AutoPro.Domain.Tests;

public sealed class AccountingEntityTests
{
    [Fact]
    public void JournalEntry_RequiresBalancedDebitsAndCredits()
    {
        var cash = new LedgerAccount("1000", "Cash", LedgerAccountType.Asset);
        var revenue = new LedgerAccount("4000", "Sales", LedgerAccountType.Revenue);
        var entry = new JournalEntry("JE-0001", "Vehicle sale receipt", DateTime.UtcNow);
        entry.AddLine(cash.Id, 1000m, 0m);
        entry.AddLine(revenue.Id, 0m, 1000m);
        entry.Post();
        Assert.Equal(JournalEntryStatus.Posted, entry.Status);
        Assert.Equal(entry.Lines.Sum(x => x.Debit), entry.Lines.Sum(x => x.Credit));
        Assert.Throws<InvalidOperationException>(() => entry.AddLine(cash.Id, 1m, 0m));
    }

    [Fact]
    public void JournalEntry_RejectsUnbalancedPost()
    {
        var account = Guid.NewGuid();
        var entry = new JournalEntry("JE-0002", "Unbalanced", DateTime.UtcNow);
        entry.AddLine(account, 100m, 0m);
        entry.AddLine(Guid.NewGuid(), 0m, 90m);
        Assert.Throws<InvalidOperationException>(() => entry.Post());
    }

    [Fact]
    public void JournalEntryLine_CannotHaveDebitAndCreditTogether()
    {
        var entry = new JournalEntry("JE-0003", "Invalid line", DateTime.UtcNow);
        Assert.Throws<ArgumentException>(() => entry.AddLine(Guid.NewGuid(), 10m, 10m));
    }

    [Fact]
    public void InstallmentPlan_DistributesRoundingRemainderAndPayments()
    {
        var plan = new InstallmentPlan(Guid.NewGuid(), 100m, 3, DateTime.UtcNow.AddDays(30));
        Assert.Equal(33.33m, plan.Installments.ElementAt(0).Amount);
        Assert.Equal(33.33m, plan.Installments.ElementAt(1).Amount);
        Assert.Equal(33.34m, plan.Installments.ElementAt(2).Amount);
        plan.RegisterPayment(50m);
        Assert.Equal(50m, plan.PaidAmount);
        Assert.Equal(50m, plan.Balance);
        plan.RegisterPayment(50m);
        Assert.Equal(InstallmentPlanStatus.Completed, plan.Status);
        Assert.Equal(0m, plan.Balance);
    }

    [Fact]
    public void InstallmentPlan_RejectsPaymentAboveBalance()
    {
        var plan = new InstallmentPlan(Guid.NewGuid(), 100m, 2, DateTime.UtcNow.AddDays(30));
        Assert.Throws<ArgumentOutOfRangeException>(() => plan.RegisterPayment(101m));
    }

    [Fact]
    public void InstallmentPlan_RejectsPlansThatWouldCreateZeroValueInstallments()
    {
        Assert.Throws<ArgumentException>(() =>
            new InstallmentPlan(Guid.NewGuid(), 0.02m, 3, DateTime.UtcNow.AddDays(30)));
    }

    [Fact]
    public void JournalEntry_RejectsLinesThatRoundToZero()
    {
        var entry = new JournalEntry("JE-SUBCENT", "Sub-cent amount", DateTime.UtcNow);
        Assert.Throws<ArgumentException>(() => entry.AddLine(Guid.NewGuid(), 0.004m, 0m));
    }

    [Fact]
    public void Cashbox_RequiresAssetAccountIdentifier()
    {
        Assert.Throws<ArgumentException>(() => new Cashbox("Main", Guid.Empty));
    }
}
