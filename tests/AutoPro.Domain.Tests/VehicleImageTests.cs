using AutoPro.Domain.Inventory;
using Xunit;

namespace AutoPro.Domain.Tests;

public sealed class VehicleImageTests
{
    [Fact]
    public void Constructor_CreatesImageMetadataForSupportedImage()
    {
        var image = new VehicleImage(Guid.NewGuid(), " front.jpg ", "image/jpeg", "a1b2c3.jpg", 2048);

        Assert.Equal("front.jpg", image.FileName);
        Assert.Equal("image/jpeg", image.ContentType);
        Assert.Equal(2048, image.SizeBytes);
    }

    [Fact]
    public void Constructor_RejectsUnsupportedContentType()
    {
        Assert.Throws<ArgumentException>(() =>
            new VehicleImage(Guid.NewGuid(), "payload.svg", "image/svg+xml", "image.svg", 100));
    }

    [Fact]
    public void Constructor_RejectsStoragePathTraversal()
    {
        Assert.Throws<ArgumentException>(() =>
            new VehicleImage(Guid.NewGuid(), "front.png", "image/png", "../front.png", 100));
    }
}
