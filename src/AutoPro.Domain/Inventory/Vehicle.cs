namespace AutoPro.Domain.Inventory;

public enum VehicleStatus
{
    Available = 1,
    Reserved = 2,
    Sold = 3,
    Maintenance = 4
}

public enum VehicleCondition
{
    New = 1,
    Used = 2
}

/// <summary>Vehicle stock item. Monetary values are stored as decimal in the database.</summary>
public sealed class Vehicle
{
    public Guid Id { get; private set; }
    public string Make { get; private set; } = string.Empty;
    public string Model { get; private set; } = string.Empty;
    public int ModelYear { get; private set; }
    public string? Vin { get; private set; }
    public string? PlateNumber { get; private set; }
    public string? Color { get; private set; }
    public int MileageKm { get; private set; }
    public VehicleCondition Condition { get; private set; }
    public VehicleStatus Status { get; private set; }
    public decimal PurchasePrice { get; private set; }
    public decimal AskingPrice { get; private set; }
    public string? Notes { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    private Vehicle() { }

    public Vehicle(
        string make,
        string model,
        int modelYear,
        VehicleCondition condition,
        decimal purchasePrice,
        decimal askingPrice,
        string? vin = null,
        string? plateNumber = null,
        string? color = null,
        int mileageKm = 0,
        string? notes = null)
    {
        Id = Guid.NewGuid();
        UpdateDetails(make, model, modelYear, condition, purchasePrice, askingPrice,
            vin, plateNumber, color, mileageKm, notes);
        Status = VehicleStatus.Available;
        CreatedAtUtc = DateTime.UtcNow;
        UpdatedAtUtc = CreatedAtUtc;
    }

    public void UpdateDetails(
        string make,
        string model,
        int modelYear,
        VehicleCondition condition,
        decimal purchasePrice,
        decimal askingPrice,
        string? vin,
        string? plateNumber,
        string? color,
        int mileageKm,
        string? notes)
    {
        if (string.IsNullOrWhiteSpace(make)) throw new ArgumentException("Vehicle make is required.", nameof(make));
        if (string.IsNullOrWhiteSpace(model)) throw new ArgumentException("Vehicle model is required.", nameof(model));
        if (make.Trim().Length > 100) throw new ArgumentException("Vehicle make cannot exceed 100 characters.", nameof(make));
        if (model.Trim().Length > 100) throw new ArgumentException("Vehicle model cannot exceed 100 characters.", nameof(model));
        if (modelYear < 1886 || modelYear > DateTime.UtcNow.Year + 1)
            throw new ArgumentOutOfRangeException(nameof(modelYear), "Model year is outside the supported range.");
        if (!Enum.IsDefined(condition)) throw new ArgumentOutOfRangeException(nameof(condition));
        if (purchasePrice < 0) throw new ArgumentOutOfRangeException(nameof(purchasePrice));
        if (askingPrice < 0) throw new ArgumentOutOfRangeException(nameof(askingPrice));
        if (mileageKm < 0) throw new ArgumentOutOfRangeException(nameof(mileageKm));
        var normalizedVin = string.IsNullOrWhiteSpace(vin) ? null : vin.Trim().ToUpperInvariant();
        if (normalizedVin?.Length > 17) throw new ArgumentException("VIN cannot exceed 17 characters.", nameof(vin));
        if (plateNumber?.Length > 30) throw new ArgumentException("Plate number cannot exceed 30 characters.", nameof(plateNumber));
        if (color?.Length > 60) throw new ArgumentException("Color cannot exceed 60 characters.", nameof(color));
        if (notes?.Length > 2000) throw new ArgumentException("Notes cannot exceed 2000 characters.", nameof(notes));

        var normalizedPurchasePrice = decimal.Round(purchasePrice, 2, MidpointRounding.AwayFromZero);
        var normalizedAskingPrice = decimal.Round(askingPrice, 2, MidpointRounding.AwayFromZero);
        if (purchasePrice > 0 && normalizedPurchasePrice <= 0)
            throw new ArgumentOutOfRangeException(nameof(purchasePrice), "Purchase price must be at least 0.01.");
        if (askingPrice > 0 && normalizedAskingPrice <= 0)
            throw new ArgumentOutOfRangeException(nameof(askingPrice), "Asking price must be at least 0.01.");

        Make = make.Trim();
        Model = model.Trim();
        ModelYear = modelYear;
        Condition = condition;
        PurchasePrice = normalizedPurchasePrice;
        AskingPrice = normalizedAskingPrice;
        Vin = normalizedVin;
        PlateNumber = string.IsNullOrWhiteSpace(plateNumber) ? null : plateNumber.Trim();
        Color = string.IsNullOrWhiteSpace(color) ? null : color.Trim();
        MileageKm = mileageKm;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void RecordPurchasePrice(decimal purchasePrice)
    {
        var normalizedPrice = decimal.Round(purchasePrice, 2, MidpointRounding.AwayFromZero);
        if (normalizedPrice <= 0) throw new ArgumentOutOfRangeException(nameof(purchasePrice), "Purchase price must be at least 0.01.");
        if (Status != VehicleStatus.Available) throw new InvalidOperationException("Only available vehicles can have a new purchase recorded.");
        PurchasePrice = normalizedPrice;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void ChangeStatus(VehicleStatus status)
    {
        if (!Enum.IsDefined(status)) throw new ArgumentOutOfRangeException(nameof(status));
        if (Status == status) return;

        var allowed = Status switch
        {
            VehicleStatus.Available => status is VehicleStatus.Reserved or VehicleStatus.Sold or VehicleStatus.Maintenance,
            VehicleStatus.Reserved => status is VehicleStatus.Available or VehicleStatus.Sold or VehicleStatus.Maintenance,
            VehicleStatus.Sold => status == VehicleStatus.Maintenance,
            VehicleStatus.Maintenance => status == VehicleStatus.Available,
            _ => false
        };
        if (!allowed)
            throw new InvalidOperationException($"Vehicle status transition from '{Status}' to '{status}' is not allowed.");

        Status = status;
        UpdatedAtUtc = DateTime.UtcNow;
    }
}
