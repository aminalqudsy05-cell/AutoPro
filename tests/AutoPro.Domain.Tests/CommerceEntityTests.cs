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
    public void Invoice_TracksApprovedRefundsAgainstCollectedAmount()
    {
        var invoice = new Invoice(Guid.NewGuid(), 1000m, "INV-REFUND-01");
        invoice.RegisterPayment(800m);
        var retained = invoice.VoidForReturn(300m);
        Assert.Equal(500m, retained);
        Assert.Equal(1000m, invoice.TotalAmount);
        Assert.Equal(800m, invoice.PaidAmount);
        Assert.Equal(InvoiceStatus.Refunded, invoice.Status);
        Assert.Throws<InvalidOperationException>(() => invoice.VoidForReturn(1m));
        Assert.Throws<InvalidOperationException>(() => invoice.RegisterPayment(1m));
    }

    [Fact]
    public void Reservation_MustBeConfirmedBeforeCompletion()
    {
        var reservation = new VehicleReservation(Guid.NewGuid(), Guid.NewGuid(), DateTime.UtcNow.AddDays(2));
        Assert.Throws<InvalidOperationException>(() => reservation.Complete());
        reservation.Confirm();
        reservation.Complete();
        Assert.Equal(ReservationStatus.Completed, reservation.Status);
    }

    [Fact]
    public void Reservation_CannotHaveExpiryBeyondNinetyDays()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new VehicleReservation(Guid.NewGuid(), Guid.NewGuid(), DateTime.UtcNow.AddDays(91)));
    }

    [Fact]
    public void Contract_CanOnlyBeSignedOnce()
    {
        var contract = new VehicleContract(Guid.NewGuid(), "CTR-0001", "Terms and conditions");
        contract.Sign();
        Assert.Equal(ContractStatus.Signed, contract.Status);
        Assert.Throws<InvalidOperationException>(() => contract.Sign());
    }

    [Fact]
    public void Return_CanOnlyBeResolvedOnce()
    {
        var vehicleReturn = new VehicleReturn(Guid.NewGuid(), 500m, "Customer return request");
        vehicleReturn.Approve("Inspected", 125m);
        Assert.Equal(VehicleReturnStatus.Approved, vehicleReturn.Status);
        Assert.Equal(125m, vehicleReturn.RetainedAmount);
        Assert.Throws<InvalidOperationException>(() => vehicleReturn.Reject());
    }

    [Fact]
    public void Invoice_RejectsPaymentsThatRoundToZeroWithoutChangingState()
    {
        var invoice = new Invoice(Guid.NewGuid(), 100m, "INV-SUBCENT-01");

        Assert.Throws<ArgumentOutOfRangeException>(() => invoice.RegisterPayment(0.004m));
        Assert.Equal(0m, invoice.PaidAmount);
        Assert.Equal(InvoiceStatus.Issued, invoice.Status);
    }

    [Fact]
    public void Reservation_RejectsDepositsThatRoundToZero()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new VehicleReservation(Guid.NewGuid(), Guid.NewGuid(), DateTime.UtcNow.AddDays(2), 0.004m));
    }

    [Fact]
    public void PurchaseAndSale_RejectAmountsBelowTheSmallestCurrencyUnit()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Purchase(Guid.NewGuid(), Guid.NewGuid(), 0.004m));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Sale(Guid.NewGuid(), 0.004m));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Payment(Guid.NewGuid(), 0.004m, "Cash"));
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

    [Fact]
    public void SupplierPayment_NormalizesMoneyAndTrimsDetails()
    {
        var supplierId = Guid.NewGuid();
        var payment = new SupplierPayment(supplierId, 12.345m, " Cash ", " REF-1 ");
        Assert.Equal(supplierId, payment.SupplierId);
        Assert.Equal(12.35m, payment.Amount);
        Assert.Equal("Cash", payment.Method);
        Assert.Equal("REF-1", payment.Reference);
    }

    [Fact]
    public void SupplierPayment_RejectsInvalidValues()
    {
        Assert.Throws<ArgumentException>(() => new SupplierPayment(Guid.Empty, 10m, "Cash"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SupplierPayment(Guid.NewGuid(), 0.004m, "Cash"));
        Assert.Throws<ArgumentException>(() => new SupplierPayment(Guid.NewGuid(), 10m, " "));
        Assert.Throws<ArgumentException>(() => new SupplierPayment(Guid.NewGuid(), 10m, new string('x', 41)));
    }

}
