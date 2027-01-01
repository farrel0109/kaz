using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services;

namespace KaZ.Tests;

public class ResponseMappingTests
{
    [Fact]
    public void Sisa_invoice_dikurangi_yang_sudah_dibayar()
    {
        var response = InvoiceService.ToResponse(
            new InvoiceWithCustomer(new Invoice { Amount = 7_000_000m, PaidAmount = 2_500_000m }, "Toko X"));

        Assert.Equal(4_500_000m, response.RemainingAmount);
        Assert.Equal("Toko X", response.CustomerName);
    }

    [Theory]
    [InlineData(false, PurchaseOrderStatus.Open, false, true)]
    [InlineData(true, PurchaseOrderStatus.Open, false, false)]
    [InlineData(false, PurchaseOrderStatus.Paid, false, false)]
    [InlineData(false, PurchaseOrderStatus.Open, true, false)]
    public void Po_hanya_bisa_ditunda_jika_belum_dikirim_dan_belum_dibayar(
        bool isShipped, PurchaseOrderStatus status, bool isAgreed, bool expected)
    {
        var response = PurchaseOrderService.ToResponse(
            new PurchaseOrderWithSupplier(new PurchaseOrder { IsShipped = isShipped, Status = status, IsScheduleAgreed = isAgreed }, "Supplier A", Request: null), null);

        Assert.Equal(expected, response.CanPostpone);
    }
}
