using AutoPro.Domain.Inventory;

namespace AutoPro.Domain.Commerce;

public enum PurchaseStatus { Draft = 1, Received = 2, Cancelled = 3 }
public enum SaleStatus { Draft = 1, Confirmed = 2, Cancelled = 3 }
public enum InvoiceStatus { Issued = 1, PartiallyPaid = 2, Paid = 3, PartiallyRefunded = 4, Refunded = 5 }

public sealed class Customer
{
    public Guid Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Phone { get; private set; }
    public string? Email { get; private set; }
    public string? Address { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    private Customer() { }
    public Customer(string name, string? phone = null, string? email = null, string? address = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Customer name is required.", nameof(name));
        if (name.Trim().Length > 150) throw new ArgumentException("Customer name is too long.", nameof(name));
        if (phone?.Length > 30 || email?.Length > 254 || address?.Length > 500) throw new ArgumentException("Customer contact details are too long.");
        Id = Guid.NewGuid(); Name = name.Trim(); Phone = Clean(phone); Email = Clean(email); Address = Clean(address); CreatedAtUtc = DateTime.UtcNow;
    }
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class Supplier
{
    public Guid Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Phone { get; private set; }
    public string? Email { get; private set; }
    public string? Address { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    private Supplier() { }
    public Supplier(string name, string? phone = null, string? email = null, string? address = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Supplier name is required.", nameof(name));
        if (name.Trim().Length > 150) throw new ArgumentException("Supplier name is too long.", nameof(name));
        if (phone?.Length > 30 || email?.Length > 254 || address?.Length > 500) throw new ArgumentException("Supplier contact details are too long.");
        Id = Guid.NewGuid(); Name = name.Trim(); Phone = Clean(phone); Email = Clean(email); Address = Clean(address); CreatedAtUtc = DateTime.UtcNow;
    }
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class Purchase
{
    public Guid Id { get; private set; }
    public Guid SupplierId { get; private set; }
    public Guid VehicleId { get; private set; }
    public decimal Amount { get; private set; }
    public string? Reference { get; private set; }
    public PurchaseStatus Status { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? ReceivedAtUtc { get; private set; }
    private Purchase() { }
    public Purchase(Guid supplierId, Guid vehicleId, decimal amount, string? reference = null)
    {
        if (supplierId == Guid.Empty || vehicleId == Guid.Empty) throw new ArgumentException("Supplier and vehicle are required.");
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
        if (reference?.Length > 100) throw new ArgumentException("Reference is too long.", nameof(reference));
        var normalizedAmount = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
        if (normalizedAmount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "Purchase amount must be at least 0.01.");
        Id = Guid.NewGuid(); SupplierId = supplierId; VehicleId = vehicleId; Amount = normalizedAmount;
        Reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim(); Status = PurchaseStatus.Draft; CreatedAtUtc = DateTime.UtcNow;
    }
    public void MarkReceived()
    {
        if (Status != PurchaseStatus.Draft) throw new InvalidOperationException("Only draft purchases can be received.");
        Status = PurchaseStatus.Received; ReceivedAtUtc = DateTime.UtcNow;
    }
    public void Cancel()
    {
        if (Status != PurchaseStatus.Draft) throw new InvalidOperationException("Only draft purchases can be cancelled.");
        Status = PurchaseStatus.Cancelled;
    }
}

public sealed class Sale
{
    public Guid Id { get; private set; }
    public Guid? CustomerId { get; private set; }
    public Guid VehicleId { get; private set; }
    public decimal Amount { get; private set; }
    public string? Notes { get; private set; }
    public SaleStatus Status { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? ConfirmedAtUtc { get; private set; }
    private Sale() { }
    public Sale(Guid vehicleId, decimal amount, Guid? customerId = null, string? notes = null)
    {
        if (vehicleId == Guid.Empty) throw new ArgumentException("Vehicle is required.", nameof(vehicleId));
        if (customerId == Guid.Empty) throw new ArgumentException("Customer ID is invalid.", nameof(customerId));
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
        if (notes?.Length > 1000) throw new ArgumentException("Notes are too long.", nameof(notes));
        var normalizedAmount = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
        if (normalizedAmount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "Sale amount must be at least 0.01.");
        Id = Guid.NewGuid(); VehicleId = vehicleId; CustomerId = customerId; Amount = normalizedAmount;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(); Status = SaleStatus.Draft; CreatedAtUtc = DateTime.UtcNow;
    }
    public void Confirm()
    {
        if (Status != SaleStatus.Draft) throw new InvalidOperationException("Only draft sales can be confirmed.");
        Status = SaleStatus.Confirmed; ConfirmedAtUtc = DateTime.UtcNow;
    }
    public void Cancel()
    {
        if (Status != SaleStatus.Draft) throw new InvalidOperationException("Only draft sales can be cancelled.");
        Status = SaleStatus.Cancelled;
    }
}

public sealed class Invoice
{
    public Guid Id { get; private set; }
    public Guid SaleId { get; private set; }
    public string Number { get; private set; } = string.Empty;
    public decimal TotalAmount { get; private set; }
    public decimal PaidAmount { get; private set; }
    public InvoiceStatus Status { get; private set; }
    public DateTime IssuedAtUtc { get; private set; }
    private Invoice() { }
    public Invoice(Guid saleId, decimal totalAmount, string number)
    {
        if (saleId == Guid.Empty) throw new ArgumentException("Sale is required.", nameof(saleId));
        if (totalAmount <= 0) throw new ArgumentOutOfRangeException(nameof(totalAmount));
        if (string.IsNullOrWhiteSpace(number) || number.Length > 40) throw new ArgumentException("Invoice number is invalid.", nameof(number));
        var normalizedAmount = decimal.Round(totalAmount, 2, MidpointRounding.AwayFromZero);
        if (normalizedAmount <= 0) throw new ArgumentOutOfRangeException(nameof(totalAmount), "Invoice total must be at least 0.01.");
        Id = Guid.NewGuid(); SaleId = saleId; TotalAmount = normalizedAmount; Number = number;
        PaidAmount = 0; Status = InvoiceStatus.Issued; IssuedAtUtc = DateTime.UtcNow;
    }
    public void RegisterPayment(decimal amount)
    {
        if (Status == InvoiceStatus.Refunded)
            throw new InvalidOperationException("A refunded invoice cannot accept further payments.");
        var normalizedAmount = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
        if (normalizedAmount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "Payment must be at least 0.01.");
        if (normalizedAmount > TotalAmount - PaidAmount) throw new InvalidOperationException("Payment exceeds the invoice balance.");
        PaidAmount = decimal.Round(PaidAmount + normalizedAmount, 2, MidpointRounding.AwayFromZero);
        Status = PaidAmount == TotalAmount ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;
    }

    public decimal VoidForReturn(decimal refundAmount)
    {
        if (Status == InvoiceStatus.Refunded)
            throw new InvalidOperationException("Invoice has already been refunded.");
        var normalizedRefund = decimal.Round(refundAmount, 2, MidpointRounding.AwayFromZero);
        if (normalizedRefund <= 0) throw new ArgumentOutOfRangeException(nameof(refundAmount));
        if (normalizedRefund > PaidAmount) throw new InvalidOperationException("Refund exceeds the amount collected.");
        var retainedAmount = decimal.Round(PaidAmount - normalizedRefund, 2, MidpointRounding.AwayFromZero);
        // Preserve original invoice and collection values for the audit trail.
        Status = InvoiceStatus.Refunded;
        return retainedAmount;
    }
}

public sealed class Payment
{
    public Guid Id { get; private set; }
    public Guid InvoiceId { get; private set; }
    public decimal Amount { get; private set; }
    public string Method { get; private set; } = string.Empty;
    public string? Reference { get; private set; }
    public DateTime PaidAtUtc { get; private set; }
    private Payment() { }
    public Payment(Guid invoiceId, decimal amount, string method, string? reference = null)
    {
        if (invoiceId == Guid.Empty) throw new ArgumentException("Invoice is required.", nameof(invoiceId));
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
        if (string.IsNullOrWhiteSpace(method) || method.Trim().Length > 40) throw new ArgumentException("Payment method is required.", nameof(method));
        if (reference?.Length > 100) throw new ArgumentException("Payment reference is too long.", nameof(reference));
        var normalizedAmount = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
        if (normalizedAmount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "Payment amount must be at least 0.01.");
        Id = Guid.NewGuid(); InvoiceId = invoiceId; Amount = normalizedAmount; Method = method.Trim();
        Reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim(); PaidAtUtc = DateTime.UtcNow;
    }
}


public sealed class SupplierPayment
{
    public Guid Id { get; private set; }
    public Guid SupplierId { get; private set; }
    public decimal Amount { get; private set; }
    public string Method { get; private set; } = string.Empty;
    public string? Reference { get; private set; }
    public DateTime PaidAtUtc { get; private set; }

    private SupplierPayment() { }

    public SupplierPayment(Guid supplierId, decimal amount, string method, string? reference = null)
    {
        if (supplierId == Guid.Empty) throw new ArgumentException("Supplier is required.", nameof(supplierId));
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
        if (string.IsNullOrWhiteSpace(method) || method.Trim().Length > 40)
            throw new ArgumentException("Payment method is required.", nameof(method));
        if (reference?.Length > 100) throw new ArgumentException("Payment reference is too long.", nameof(reference));
        var normalizedAmount = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
        if (normalizedAmount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "Payment must be at least 0.01.");
        Id = Guid.NewGuid();
        SupplierId = supplierId;
        Amount = normalizedAmount;
        Method = method.Trim();
        Reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
        PaidAtUtc = DateTime.UtcNow;
    }
}
