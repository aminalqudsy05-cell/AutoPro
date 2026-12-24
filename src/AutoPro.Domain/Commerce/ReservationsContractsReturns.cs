using AutoPro.Domain.Inventory;

namespace AutoPro.Domain.Commerce;

public enum ReservationStatus { Pending = 1, Confirmed = 2, Completed = 3, Cancelled = 4, Expired = 5 }
public enum ContractStatus { Draft = 1, Signed = 2, Cancelled = 3 }
public enum VehicleReturnStatus { Requested = 1, Approved = 2, Rejected = 3 }

public sealed class VehicleReservation
{
    public Guid Id { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid VehicleId { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public decimal DepositAmount { get; private set; }
    public string? Notes { get; private set; }
    public ReservationStatus Status { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? ConfirmedAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }

    private VehicleReservation() { }

    public VehicleReservation(Guid customerId, Guid vehicleId, DateTime expiresAtUtc, decimal depositAmount = 0, string? notes = null)
    {
        if (customerId == Guid.Empty || vehicleId == Guid.Empty) throw new ArgumentException("Customer and vehicle are required.");
        if (expiresAtUtc <= DateTime.UtcNow || expiresAtUtc > DateTime.UtcNow.AddDays(90))
            throw new ArgumentOutOfRangeException(nameof(expiresAtUtc), "Reservation expiry must be within the next 90 days.");
        if (depositAmount < 0) throw new ArgumentOutOfRangeException(nameof(depositAmount));
        if (notes?.Length > 1000) throw new ArgumentException("Reservation notes are too long.", nameof(notes));
        Id = Guid.NewGuid(); CustomerId = customerId; VehicleId = vehicleId; ExpiresAtUtc = expiresAtUtc;
        var normalizedDeposit = decimal.Round(depositAmount, 2, MidpointRounding.AwayFromZero);
        if (depositAmount > 0 && normalizedDeposit <= 0)
            throw new ArgumentOutOfRangeException(nameof(depositAmount), "Deposit must be at least 0.01.");
        DepositAmount = normalizedDeposit; Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        Status = ReservationStatus.Pending; CreatedAtUtc = DateTime.UtcNow;
    }

    public void Confirm()
    {
        if (Status != ReservationStatus.Pending || ExpiresAtUtc <= DateTime.UtcNow)
            throw new InvalidOperationException("Only active pending reservations can be confirmed.");
        Status = ReservationStatus.Confirmed; ConfirmedAtUtc = DateTime.UtcNow;
    }

    public void Complete()
    {
        if (Status != ReservationStatus.Confirmed) throw new InvalidOperationException("Only confirmed reservations can be completed.");
        Status = ReservationStatus.Completed; CompletedAtUtc = DateTime.UtcNow;
    }

    public void Cancel()
    {
        if (Status is not (ReservationStatus.Pending or ReservationStatus.Confirmed))
            throw new InvalidOperationException("Only active reservations can be cancelled.");
        Status = ReservationStatus.Cancelled;
    }

    public void Expire()
    {
        if (Status is not (ReservationStatus.Pending or ReservationStatus.Confirmed) || ExpiresAtUtc > DateTime.UtcNow)
            throw new InvalidOperationException("Only elapsed active reservations can expire.");
        Status = ReservationStatus.Expired;
    }
}

public sealed class VehicleContract
{
    public Guid Id { get; private set; }
    public Guid SaleId { get; private set; }
    public string Number { get; private set; } = string.Empty;
    public string Terms { get; private set; } = string.Empty;
    public ContractStatus Status { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? SignedAtUtc { get; private set; }

    private VehicleContract() { }

    public VehicleContract(Guid saleId, string number, string terms)
    {
        if (saleId == Guid.Empty) throw new ArgumentException("Sale is required.", nameof(saleId));
        if (string.IsNullOrWhiteSpace(number) || number.Trim().Length > 50) throw new ArgumentException("Contract number is invalid.", nameof(number));
        if (string.IsNullOrWhiteSpace(terms) || terms.Trim().Length > 10000) throw new ArgumentException("Contract terms are required and must not exceed 10000 characters.", nameof(terms));
        Id = Guid.NewGuid(); SaleId = saleId; Number = number.Trim(); Terms = terms.Trim();
        Status = ContractStatus.Draft; CreatedAtUtc = DateTime.UtcNow;
    }

    public void Sign()
    {
        if (Status != ContractStatus.Draft) throw new InvalidOperationException("Only draft contracts can be signed.");
        Status = ContractStatus.Signed; SignedAtUtc = DateTime.UtcNow;
    }

    public void Cancel()
    {
        if (Status != ContractStatus.Draft) throw new InvalidOperationException("Only draft contracts can be cancelled.");
        Status = ContractStatus.Cancelled;
    }
}

public sealed class VehicleReturn
{
    public Guid Id { get; private set; }
    public Guid SaleId { get; private set; }
    public decimal RefundAmount { get; private set; }
    public decimal RetainedAmount { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public VehicleReturnStatus Status { get; private set; }
    public DateTime RequestedAtUtc { get; private set; }
    public DateTime? ResolvedAtUtc { get; private set; }
    public string? ResolutionNotes { get; private set; }

    private VehicleReturn() { }

    public VehicleReturn(Guid saleId, decimal refundAmount, string reason)
    {
        if (saleId == Guid.Empty) throw new ArgumentException("Sale is required.", nameof(saleId));
        if (refundAmount <= 0) throw new ArgumentOutOfRangeException(nameof(refundAmount));
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 2000) throw new ArgumentException("A return reason is required.", nameof(reason));
        var normalizedRefund = decimal.Round(refundAmount, 2, MidpointRounding.AwayFromZero);
        if (normalizedRefund <= 0) throw new ArgumentOutOfRangeException(nameof(refundAmount), "Refund amount must be at least 0.01.");
        Id = Guid.NewGuid(); SaleId = saleId; RefundAmount = normalizedRefund;
        Reason = reason.Trim(); Status = VehicleReturnStatus.Requested; RequestedAtUtc = DateTime.UtcNow;
    }

    public void Approve(string? notes = null, decimal retainedAmount = 0)
    {
        if (Status != VehicleReturnStatus.Requested) throw new InvalidOperationException("Only requested returns can be approved.");
        if (notes?.Length > 1000) throw new ArgumentException("Resolution notes are too long.", nameof(notes));
        if (retainedAmount < 0) throw new ArgumentOutOfRangeException(nameof(retainedAmount));
        RetainedAmount = decimal.Round(retainedAmount, 2, MidpointRounding.AwayFromZero);
        Status = VehicleReturnStatus.Approved; ResolvedAtUtc = DateTime.UtcNow;
        ResolutionNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
    }

    public void Reject(string? notes = null)
    {
        if (Status != VehicleReturnStatus.Requested) throw new InvalidOperationException("Only requested returns can be rejected.");
        if (notes?.Length > 1000) throw new ArgumentException("Resolution notes are too long.", nameof(notes));
        Status = VehicleReturnStatus.Rejected; ResolvedAtUtc = DateTime.UtcNow;
        ResolutionNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
    }
}
