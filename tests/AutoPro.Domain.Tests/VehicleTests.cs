using AutoPro.Domain.Inventory;
using Xunit;

namespace AutoPro.Domain.Tests;

public sealed class VehicleTests
{
    [Fact]
    public void Constructor_NormalizesVinAndStartsAsAvailable()
    {
        var vehicle = new Vehicle(" Toyota ", " Camry ", 2022, VehicleCondition.Used,
            12000m, 15000m, " 1abc2345678901234 ");

        Assert.Equal("Toyota", vehicle.Make);
        Assert.Equal("Camry", vehicle.Model);
        Assert.Equal("1ABC2345678901234", vehicle.Vin);
        Assert.Equal(VehicleStatus.Available, vehicle.Status);
    }

    [Fact]
    public void ChangeStatus_UpdatesVehicleStatus()
    {
        var vehicle = CreateVehicle();

        vehicle.ChangeStatus(VehicleStatus.Reserved);

        Assert.Equal(VehicleStatus.Reserved, vehicle.Status);
    }

    [Theory]
    [InlineData("", "Camry", 2020, 1000, 1200)]
    [InlineData("Toyota", "", 2020, 1000, 1200)]
    [InlineData("Toyota", "Camry", 1800, 1000, 1200)]
    [InlineData("Toyota", "Camry", 2020, -1, 1200)]
    [InlineData("Toyota", "Camry", 2020, 1000, -1)]
    public void Constructor_RejectsInvalidVehicleData(string make, string model, int year, decimal cost, decimal price)
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            new Vehicle(make, model, year, VehicleCondition.Used, cost, price));
    }

    [Fact]
    public void SoldVehicle_CannotBeReturnedToAvailableWithoutReturnWorkflow()
    {
        var vehicle = CreateVehicle();
        vehicle.ChangeStatus(VehicleStatus.Sold);

        Assert.Throws<InvalidOperationException>(() => vehicle.ChangeStatus(VehicleStatus.Available));
        Assert.Equal(VehicleStatus.Sold, vehicle.Status);
    }

    [Fact]
    public void SoldVehicle_MustPassThroughMaintenanceBeforeReturningToStock()
    {
        var vehicle = CreateVehicle();
        vehicle.ChangeStatus(VehicleStatus.Sold);

        vehicle.ChangeStatus(VehicleStatus.Maintenance);
        vehicle.ChangeStatus(VehicleStatus.Available);

        Assert.Equal(VehicleStatus.Available, vehicle.Status);
    }

    private static Vehicle CreateVehicle() =>
        new("Toyota", "Camry", 2022, VehicleCondition.Used, 10000m, 13000m);
}
