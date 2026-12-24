namespace AutoPro.Domain.Inventory;

public sealed class VehicleImage
{
    public Guid Id { get; private set; }
    public Guid VehicleId { get; private set; }
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public string StorageKey { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    private VehicleImage() { }

    public VehicleImage(Guid vehicleId, string fileName, string contentType, string storageKey, long sizeBytes)
    {
        if (vehicleId == Guid.Empty) throw new ArgumentException("Vehicle is required.", nameof(vehicleId));
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Length > 255)
            throw new ArgumentException("A valid image file name is required.", nameof(fileName));
        if (contentType is not ("image/jpeg" or "image/png" or "image/webp"))
            throw new ArgumentException("Only JPEG, PNG, and WebP images are supported.", nameof(contentType));
        if (string.IsNullOrWhiteSpace(storageKey) || storageKey.Length > 120 ||
            storageKey.Contains('/') || storageKey.Contains('\\'))
            throw new ArgumentException("Invalid image storage key.", nameof(storageKey));
        if (sizeBytes <= 0 || sizeBytes > 10 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(sizeBytes), "Image size must be between 1 byte and 10 MB.");

        Id = Guid.NewGuid();
        VehicleId = vehicleId;
        FileName = Path.GetFileName(fileName.Trim());
        ContentType = contentType;
        StorageKey = storageKey;
        SizeBytes = sizeBytes;
        CreatedAtUtc = DateTime.UtcNow;
    }
}
