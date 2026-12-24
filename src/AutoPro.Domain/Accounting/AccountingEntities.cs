namespace AutoPro.Domain.Accounting;

public enum LedgerAccountType { Asset = 1, Liability = 2, Equity = 3, Revenue = 4, Expense = 5 }
public enum JournalEntryStatus { Draft = 1, Posted = 2, Reversed = 3 }
public enum InstallmentPlanStatus { Active = 1, Completed = 2, Cancelled = 3 }
public enum InstallmentStatus { Pending = 1, PartiallyPaid = 2, Paid = 3 }

public sealed class LedgerAccount
{
    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public LedgerAccountType Type { get; private set; }
    public bool IsActive { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    private LedgerAccount() { }

    public LedgerAccount(string code, string name, LedgerAccountType type)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 20) throw new ArgumentException("Account code is required and must not exceed 20 characters.", nameof(code));
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 150) throw new ArgumentException("Account name is required and must not exceed 150 characters.", nameof(name));
        if (!Enum.IsDefined(type)) throw new ArgumentOutOfRangeException(nameof(type));
        Id = Guid.NewGuid(); Code = code.Trim(); Name = name.Trim(); Type = type; IsActive = true; CreatedAtUtc = DateTime.UtcNow;
    }

    public void Deactivate() => IsActive = false;
    public void Activate() => IsActive = true;
}

public sealed class Cashbox
{
    public Guid Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public Guid LedgerAccountId { get; private set; }
    public string CurrencyCode { get; private set; } = "YER";
    public bool IsActive { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    private Cashbox() { }

    public Cashbox(string name, Guid ledgerAccountId, string currencyCode = "YER")
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100) throw new ArgumentException("Cashbox name is required.", nameof(name));
        if (ledgerAccountId == Guid.Empty) throw new ArgumentException("A ledger account is required.", nameof(ledgerAccountId));
        if (string.IsNullOrWhiteSpace(currencyCode) || currencyCode.Trim().Length != 3) throw new ArgumentException("Currency code must be a three-letter code.", nameof(currencyCode));
        Id = Guid.NewGuid(); Name = name.Trim(); LedgerAccountId = ledgerAccountId;
        CurrencyCode = currencyCode.Trim().ToUpperInvariant(); IsActive = true; CreatedAtUtc = DateTime.UtcNow;
    }

    public void Deactivate() => IsActive = false;
}

public sealed class JournalEntry
{
    private readonly List<JournalEntryLine> _lines = [];
    public Guid Id { get; private set; }
    public string Number { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public DateTime EntryDateUtc { get; private set; }
    public JournalEntryStatus Status { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? PostedAtUtc { get; private set; }
    public IReadOnlyCollection<JournalEntryLine> Lines => _lines;

    private JournalEntry() { }

    public JournalEntry(string number, string description, DateTime entryDateUtc)
    {
        if (string.IsNullOrWhiteSpace(number) || number.Trim().Length > 40) throw new ArgumentException("Journal entry number is required.", nameof(number));
        if (string.IsNullOrWhiteSpace(description) || description.Trim().Length > 500) throw new ArgumentException("Journal entry description is required.", nameof(description));
        Id = Guid.NewGuid(); Number = number.Trim(); Description = description.Trim();
        if (entryDateUtc == default) throw new ArgumentException("Journal entry date is required.", nameof(entryDateUtc));
        EntryDateUtc = entryDateUtc.Kind == DateTimeKind.Utc ? entryDateUtc : entryDateUtc.ToUniversalTime();
        Status = JournalEntryStatus.Draft; CreatedAtUtc = DateTime.UtcNow;
    }

    public void AddLine(Guid accountId, decimal debit, decimal credit, string? memo = null)
    {
        if (Status != JournalEntryStatus.Draft) throw new InvalidOperationException("Posted journal entries cannot be changed.");
        if (accountId == Guid.Empty) throw new ArgumentException("Ledger account is required.", nameof(accountId));
        var normalizedDebit = decimal.Round(debit, 2, MidpointRounding.AwayFromZero);
        var normalizedCredit = decimal.Round(credit, 2, MidpointRounding.AwayFromZero);
        if (normalizedDebit < 0 || normalizedCredit < 0 ||
            (normalizedDebit == 0 && normalizedCredit == 0) ||
            (normalizedDebit > 0 && normalizedCredit > 0))
            throw new ArgumentException("Each journal line must contain either a positive debit or a positive credit of at least 0.01.");
        if (memo?.Length > 250) throw new ArgumentException("Journal line memo is too long.", nameof(memo));
        _lines.Add(new JournalEntryLine(Id, accountId, normalizedDebit, normalizedCredit, memo));
    }

    public void Post()
    {
        if (Status != JournalEntryStatus.Draft) throw new InvalidOperationException("Only draft journal entries can be posted.");
        if (_lines.Count < 2) throw new InvalidOperationException("A journal entry must contain at least two lines.");
        var debits = _lines.Sum(x => x.Debit);
        var credits = _lines.Sum(x => x.Credit);
        if (debits <= 0 || debits != credits) throw new InvalidOperationException("Journal entry debits and credits must be equal and greater than zero.");
        Status = JournalEntryStatus.Posted; PostedAtUtc = DateTime.UtcNow;
    }
}

public sealed class JournalEntryLine
{
    public Guid Id { get; private set; }
    public Guid JournalEntryId { get; private set; }
    public Guid LedgerAccountId { get; private set; }
    public decimal Debit { get; private set; }
    public decimal Credit { get; private set; }
    public string? Memo { get; private set; }

    private JournalEntryLine() { }

    internal JournalEntryLine(Guid journalEntryId, Guid ledgerAccountId, decimal debit, decimal credit, string? memo)
    {
        Id = Guid.NewGuid(); JournalEntryId = journalEntryId; LedgerAccountId = ledgerAccountId;
        Debit = decimal.Round(debit, 2); Credit = decimal.Round(credit, 2);
        Memo = string.IsNullOrWhiteSpace(memo) ? null : memo.Trim();
    }
}

public sealed class InstallmentPlan
{
    public Guid Id { get; private set; }
    public Guid InvoiceId { get; private set; }
    public decimal TotalAmount { get; private set; }
    public InstallmentPlanStatus Status { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public ICollection<Installment> Installments { get; private set; } = new List<Installment>();

    private InstallmentPlan() { }

    public InstallmentPlan(Guid invoiceId, decimal totalAmount, int installmentCount, DateTime firstDueAtUtc)
    {
        if (invoiceId == Guid.Empty) throw new ArgumentException("Invoice is required.", nameof(invoiceId));
        if (totalAmount <= 0) throw new ArgumentOutOfRangeException(nameof(totalAmount));
        if (installmentCount is < 1 or > 60) throw new ArgumentOutOfRangeException(nameof(installmentCount));
        var normalizedTotal = decimal.Round(totalAmount, 2, MidpointRounding.AwayFromZero);
        if (normalizedTotal < installmentCount * 0.01m)
            throw new ArgumentException("The total must provide at least 0.01 for every installment.", nameof(totalAmount));
        Id = Guid.NewGuid(); InvoiceId = invoiceId; TotalAmount = normalizedTotal;
        Status = InstallmentPlanStatus.Active; CreatedAtUtc = DateTime.UtcNow;
        var baseAmount = decimal.Round(TotalAmount / installmentCount, 2, MidpointRounding.ToZero);
        var allocated = 0m;
        for (var i = 1; i <= installmentCount; i++)
        {
            var amount = i == installmentCount ? TotalAmount - allocated : baseAmount;
            allocated += amount;
            Installments.Add(new Installment(Id, i, firstDueAtUtc.AddMonths(i - 1), amount));
        }
    }

    public decimal PaidAmount => Installments.Sum(x => x.PaidAmount);
    public decimal Balance => TotalAmount - PaidAmount;

    public void RegisterPayment(decimal amount)
    {
        if (Status != InstallmentPlanStatus.Active) throw new InvalidOperationException("Only active installment plans accept payments.");
        if (amount <= 0 || amount > Balance) throw new ArgumentOutOfRangeException(nameof(amount), "Payment must be positive and cannot exceed the installment balance.");
        var remaining = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
        if (remaining <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "Payment must be at least 0.01.");
        foreach (var installment in Installments.OrderBy(x => x.Sequence))
        {
            if (remaining == 0) break;
            var due = installment.Amount - installment.PaidAmount;
            if (due <= 0) continue;
            var applied = Math.Min(due, remaining);
            installment.ApplyPayment(applied);
            remaining -= applied;
        }
        if (Balance == 0) Status = InstallmentPlanStatus.Completed;
    }

    public void Cancel()
    {
        if (Status != InstallmentPlanStatus.Active) throw new InvalidOperationException("Only active installment plans can be cancelled.");
        Status = InstallmentPlanStatus.Cancelled;
    }
}

public sealed class Installment
{
    public Guid Id { get; private set; }
    public Guid PlanId { get; private set; }
    public int Sequence { get; private set; }
    public DateTime DueAtUtc { get; private set; }
    public decimal Amount { get; private set; }
    public decimal PaidAmount { get; private set; }
    public InstallmentStatus Status { get; private set; }

    private Installment() { }

    internal Installment(Guid planId, int sequence, DateTime dueAtUtc, decimal amount)
    {
        Id = Guid.NewGuid(); PlanId = planId; Sequence = sequence;
        DueAtUtc = dueAtUtc.Kind == DateTimeKind.Utc ? dueAtUtc : dueAtUtc.ToUniversalTime();
        Amount = decimal.Round(amount, 2); Status = InstallmentStatus.Pending;
    }

    internal void ApplyPayment(decimal amount)
    {
        if (amount <= 0 || amount > Amount - PaidAmount) throw new ArgumentOutOfRangeException(nameof(amount));
        PaidAmount = decimal.Round(PaidAmount + amount, 2, MidpointRounding.AwayFromZero);
        Status = PaidAmount == Amount ? InstallmentStatus.Paid : InstallmentStatus.PartiallyPaid;
    }
}
