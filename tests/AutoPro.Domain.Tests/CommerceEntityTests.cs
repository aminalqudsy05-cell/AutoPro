using AutoPro.Domain.Commerce;
using Xunit;

namespace AutoPro.Domain.Tests;

public sealed class CommerceEntityTests
{
    [Fact]
    public void Sale_CannotBeConfirmedTwice()
    {
        var sale = new Sale(Guid.NewGuid(), 125000m);
        sale.Confirm();
        Assert.Equal(SaleStatus.Confirmed, sale.Status);
        Assert.Throws<InvalidOperationException>(() => sale.Confirm());
    }

    [Fact]
    public void Invoice_TracksPartialAndFullPayments()
    {
        var invoice = new Invoice(Guid.NewGuid(), 100000m, "INV-TEST-0001");
        invoice.RegisterPayment(25000m);
        Assert.Equal(InvoiceStatus.PartiallyPaid, invoice.Status);
        Assert.Equal(25000m, invoice.PaidAmount);
        invoice.RegisterPayment(75000m);
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);
        Assert.Equal(100000m, invoice.PaidAmount);
    }

    [Fact]
    public void Invoice_RejectsPaymentAboveBalance()
    {
        var invoice = new Invoice(Guid.NewGuid(), 100m, "INV-TEST-0002");
        Assert.Throws<InvalidOperationException>(() => invoice.RegisterPayment(101m));
    }

    [Fact]
    public void Purchase_CanOnlyBeReceivedOnce()
    {
        var purchase = new Purchase(Guid.NewGuid(), Guid.NewGuid(), 50000m);
        purchase.MarkReceived();
        Assert.Equal(PurchaseStatus.Received, purchase.Status);
        Assert.Throws<InvalidOperationException>(() => purchase.MarkReceived());
    }

    [Fact]
    public void ReceivingPurchase_UpdatesVehicleAcquisitionCost()
    {
        var vehicle = new AutoPro.Domain.Inventory.Vehicle("Toyota", "Camry", DateTime.UtcNow.Year,
            AutoPro.Domain.Inventory.VehicleCondition.Used, 1000m, 1500m);
        vehicle.RecordPurchasePrice(1200m);
        Assert.Equal(1200m, vehicle.PurchasePrice);
    }

    [Fact]
    public void Customer_RequiresName()
    {
        Assert.Throws<ArgumentException>(() => new Customer(" "));
    }

    [Fact]
    public void Payment_RequiresPositiveAmount()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Payment(Guid.NewGuid(), 0m, "Cash"));
    }
}
