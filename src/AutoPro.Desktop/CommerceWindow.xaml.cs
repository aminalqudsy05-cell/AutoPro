using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;

namespace AutoPro.Desktop;

public partial class CommerceWindow : Window
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private readonly Uri _apiUri;
    private List<CustomerDto> _customers = [];
    private List<SupplierDto> _suppliers = [];
    private List<VehicleDto> _vehicles = [];

    public CommerceWindow(Uri apiUri, string accessToken)
    {
        InitializeComponent();
        _apiUri = apiUri;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
    }

    private async void CommerceWindow_Loaded(object sender, RoutedEventArgs e) => await RefreshAllAsync();

    private async Task RefreshAllAsync()
    {
        CommerceStatusText.Text = "جارٍ تحميل بيانات المبيعات والمشتريات...";
        try
        {
            _customers = await _http.GetFromJsonAsync<List<CustomerDto>>(new Uri(_apiUri, "/api/customers")) ?? [];
            _suppliers = await _http.GetFromJsonAsync<List<SupplierDto>>(new Uri(_apiUri, "/api/suppliers")) ?? [];
            var vehicleResponse = await _http.GetFromJsonAsync<VehicleListDto>(new Uri(_apiUri, "/api/vehicles?page=1&pageSize=100"));
            _vehicles = vehicleResponse?.Items ?? [];
            CustomersGrid.ItemsSource = _customers;
            SuppliersGrid.ItemsSource = _suppliers;
            SupplierSettlementBox.ItemsSource = _suppliers.Select(x => new SupplierChoiceDto(x.Id, x.Name)).ToList();
            await RefreshSupplierBalancesAsync();
            var availableVehicles = _vehicles.Where(x => x.Status == 1).ToList();
            PurchaseSupplierBox.ItemsSource = _suppliers;
            PurchaseVehicleBox.ItemsSource = availableVehicles;
            SaleVehicleBox.ItemsSource = availableVehicles;
            SaleCustomerBox.ItemsSource = _customers;
            await RefreshDocumentsAsync();
            CommerceStatusText.Text = $"تم تحميل {_customers.Count} عميل و{_suppliers.Count} مورد و{_vehicles.Count} سيارة.";
        }
        catch (HttpRequestException)
        {
            CommerceStatusText.Text = "تعذر الاتصال بالخادم. تحقق من الاتصال وصلاحية تسجيل الدخول.";
        }
        catch (TaskCanceledException)
        {
            CommerceStatusText.Text = "انتهت مهلة تحميل بيانات التجارة.";
        }
        catch (JsonException)
        {
            CommerceStatusText.Text = "استجابة الخادم غير متوافقة مع إصدار التطبيق.";
        }
    }

    private async Task RefreshDocumentsAsync()
    {
        var vehicleNames = _vehicles.ToDictionary(x => x.Id, x => x.DisplayName);
        var purchases = await _http.GetFromJsonAsync<List<PurchaseDto>>(new Uri(_apiUri, "/api/purchases")) ?? [];
        PurchasesGrid.ItemsSource = purchases.Select(x => new PurchaseRow(x.Id,
            vehicleNames.GetValueOrDefault(x.VehicleId, x.VehicleId.ToString()), x.Amount,
            PurchaseStatusText(x.Status), x.CreatedAtUtc)).ToList();

        var sales = await _http.GetFromJsonAsync<List<SaleDto>>(new Uri(_apiUri, "/api/sales")) ?? [];
        SalesGrid.ItemsSource = sales.Select(x => new SaleRow(x.Id,
            vehicleNames.GetValueOrDefault(x.VehicleId, x.VehicleId.ToString()), x.Amount,
            SaleStatusText(x.Status))).ToList();

        var invoices = await _http.GetFromJsonAsync<List<InvoiceDto>>(new Uri(_apiUri, "/api/invoices")) ?? [];
        InvoicesGrid.ItemsSource = invoices.Select(x => new InvoiceRow(x.Id, x.SaleId, x.Number,
            x.TotalAmount, x.PaidAmount, x.Balance, InvoiceStatusText(x.Status))).ToList();
    }

    private async void AddCustomer_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(CustomerNameBox.Text)) { SetStatus("أدخل اسم العميل."); return; }
        await SendWriteAsync("/api/customers", new ContactRequest(CustomerNameBox.Text.Trim(), EmptyToNull(CustomerPhoneBox.Text), null, null),
            "تم حفظ العميل.", async () => { CustomerNameBox.Clear(); CustomerPhoneBox.Clear(); await RefreshAllAsync(); });
    }

    private async void AddSupplier_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(SupplierNameBox.Text)) { SetStatus("أدخل اسم المورد."); return; }
        await SendWriteAsync("/api/suppliers", new ContactRequest(SupplierNameBox.Text.Trim(), EmptyToNull(SupplierPhoneBox.Text), null, null),
            "تم حفظ المورد.", async () => { SupplierNameBox.Clear(); SupplierPhoneBox.Clear(); await RefreshAllAsync(); });
    }


    private async Task RefreshSupplierBalancesAsync()
    {
        var balances = await _http.GetFromJsonAsync<List<SupplierBalanceDto>>(new Uri(_apiUri, "/api/suppliers/balances")) ?? [];
        SupplierBalancesGrid.ItemsSource = balances.Select(x =>
            new SupplierBalanceRow(x.Id, x.Name, x.TotalPurchases, x.TotalPaid, x.Balance)).ToList();
    }

    private async void RefreshSupplierBalances_Click(object sender, RoutedEventArgs e)
    {
        try { await RefreshSupplierBalancesAsync(); SetStatus("تم تحديث أرصدة الموردين."); }
        catch (HttpRequestException) { SetStatus("تعذر تحميل أرصدة الموردين."); }
    }

    private async void RegisterSupplierPayment_Click(object sender, RoutedEventArgs e)
    {
        if (SupplierSettlementBox.SelectedItem is not SupplierChoiceDto supplier ||
            !TryMoney(SupplierPaymentAmountBox.Text, out var amount) || amount <= 0 ||
            string.IsNullOrWhiteSpace(SupplierPaymentMethodBox.Text))
        { SetStatus("اختر المورد وأدخل مبلغ السداد وطريقته."); return; }

        await SendWriteAsync($"/api/suppliers/{supplier.Id}/payments",
            new SupplierPaymentRequest(amount, SupplierPaymentMethodBox.Text.Trim(), null),
            "تم تسجيل سداد المورد وتحديث رصيده والقيد المحاسبي.",
            async () => { SupplierPaymentAmountBox.Clear(); await RefreshSupplierBalancesAsync(); });
    }

    private async void CreatePurchase_Click(object sender, RoutedEventArgs e)
    {
        if (PurchaseSupplierBox.SelectedItem is not SupplierDto supplier ||
            PurchaseVehicleBox.SelectedItem is not VehicleDto vehicle ||
            !TryMoney(PurchaseAmountBox.Text, out var amount) || amount <= 0)
        { SetStatus("اختر المورد والسيارة وأدخل تكلفة شراء صحيحة."); return; }
        await SendWriteAsync("/api/purchases", new PurchaseRequest(supplier.Id, vehicle.Id, amount, null),
            "تم إنشاء مسودة الشراء.", async () => { PurchaseAmountBox.Clear(); await RefreshAllAsync(); });
    }

    private async void ReceivePurchase_Click(object sender, RoutedEventArgs e)
    {
        if (PurchasesGrid.SelectedItem is not PurchaseRow selected) { SetStatus("حدد عملية شراء أولاً."); return; }
        await SendActionAsync($"/api/purchases/{selected.Id}/receive", "تم استلام الشراء وتحديث تكلفة السيارة.");
    }

    private async void CancelPurchase_Click(object sender, RoutedEventArgs e)
    {
        if (PurchasesGrid.SelectedItem is not PurchaseRow selected) { SetStatus("حدد مسودة شراء أولاً."); return; }
        await SendActionAsync($"/api/purchases/{selected.Id}/cancel", "تم إلغاء مسودة الشراء.");
    }

    private async void CreateSale_Click(object sender, RoutedEventArgs e)
    {
        if (SaleVehicleBox.SelectedItem is not VehicleDto vehicle ||
            !TryMoney(SaleAmountBox.Text, out var amount) || amount <= 0)
        { SetStatus("اختر سيارة متاحة وأدخل سعر بيع صحيحاً."); return; }
        var customer = SaleCustomerBox.SelectedItem as CustomerDto;
        await SendWriteAsync("/api/sales", new SaleRequest(vehicle.Id, amount, customer?.Id, null),
            "تم إنشاء مسودة البيع.", async () => { SaleAmountBox.Clear(); SaleVehicleBox.SelectedIndex = -1; await RefreshAllAsync(); });
    }

    private async void ConfirmSale_Click(object sender, RoutedEventArgs e)
    {
        if (SalesGrid.SelectedItem is not SaleRow selected) { SetStatus("حدد مسودة بيع أولاً."); return; }
        await SendActionAsync($"/api/sales/{selected.Id}/confirm", "تم تأكيد البيع وإصدار الفاتورة.");
    }

    private async void CancelSale_Click(object sender, RoutedEventArgs e)
    {
        if (SalesGrid.SelectedItem is not SaleRow selected) { SetStatus("حدد مسودة بيع أولاً."); return; }
        await SendActionAsync($"/api/sales/{selected.Id}/cancel", "تم إلغاء مسودة البيع.");
    }

    private async void RefreshInvoices_Click(object sender, RoutedEventArgs e)
    {
        try { await RefreshDocumentsAsync(); SetStatus("تم تحديث الفواتير."); }
        catch (HttpRequestException) { SetStatus("تعذر تحديث الفواتير."); }
    }

    private async void RegisterPayment_Click(object sender, RoutedEventArgs e)
    {
        if (InvoicesGrid.SelectedItem is not InvoiceRow invoice ||
            !TryMoney(PaymentAmountBox.Text, out var amount) || amount <= 0 ||
            string.IsNullOrWhiteSpace(PaymentMethodBox.Text))
        { SetStatus("حدد فاتورة وأدخل مبلغ الدفعة وطريقتها."); return; }
        await SendWriteAsync($"/api/invoices/{invoice.Id}/payments",
            new PaymentRequest(amount, PaymentMethodBox.Text.Trim(), null),
            "تم تسجيل الدفعة وتحديث رصيد الفاتورة.", async () => { PaymentAmountBox.Clear(); await RefreshDocumentsAsync(); });
    }

    private async Task SendActionAsync(string path, string successMessage)
    {
        try
        {
            using var response = await _http.PostAsync(new Uri(_apiUri, path), content: null);
            if (!response.IsSuccessStatusCode)
            {
                SetStatus(await ReadErrorAsync(response));
                return;
            }
            await RefreshAllAsync();
            SetStatus(successMessage);
        }
        catch (HttpRequestException) { SetStatus("تعذر الاتصال بالخادم لتنفيذ العملية."); }
        catch (TaskCanceledException) { SetStatus("انتهت مهلة تنفيذ العملية."); }
    }

    private async Task SendWriteAsync<T>(string path, T payload, string successMessage, Func<Task> afterSuccess)
    {
        try
        {
            using var response = await _http.PostAsJsonAsync(new Uri(_apiUri, path), payload);
            if (!response.IsSuccessStatusCode)
            {
                SetStatus(await ReadErrorAsync(response));
                return;
            }
            await afterSuccess();
            SetStatus(successMessage);
        }
        catch (HttpRequestException) { SetStatus("تعذر الاتصال بالخادم أثناء الحفظ."); }
        catch (TaskCanceledException) { SetStatus("انتهت مهلة حفظ البيانات."); }
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden) return "ليس لديك صلاحية لتنفيذ هذه العملية؛ يلزم دور مدير النظام أو مدير المخزون.";
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) return "انتهت صلاحية الجلسة. سجل الدخول مرة أخرى.";
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict) return "تعذر تنفيذ العملية بسبب تعارض في حالة المستند أو السيارة أو الرصيد.";
        return $"تعذر تنفيذ العملية (HTTP {(int)response.StatusCode}). {body}";
    }

    private void SetStatus(string message) => CommerceStatusText.Text = message;
    private static bool TryMoney(string value, out decimal amount) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out amount) ||
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out amount);
    private static string? EmptyToNull(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static string PurchaseStatusText(int status) => status switch { 1 => "مسودة", 2 => "مستلمة", 3 => "ملغاة", _ => "غير معروفة" };
    private static string SaleStatusText(int status) => status switch { 1 => "مسودة", 2 => "مؤكدة", 3 => "ملغاة", _ => "غير معروفة" };
    private static string InvoiceStatusText(int status) => status switch
    {
        1 => "مستحقة",
        2 => "مدفوعة جزئياً",
        3 => "مدفوعة",
        4 => "مرتجعة جزئياً",
        5 => "مرتجعة",
        _ => "غير معروفة"
    };

    private sealed record ContactRequest(string Name, string? Phone, string? Email, string? Address);
    private sealed record PurchaseRequest(Guid SupplierId, Guid VehicleId, decimal Amount, string? Reference);
    private sealed record SaleRequest(Guid VehicleId, decimal Amount, Guid? CustomerId, string? Notes);
    private sealed record PaymentRequest(decimal Amount, string Method, string? Reference);
    private sealed record SupplierPaymentRequest(decimal Amount, string Method, string? Reference);
    private sealed record SupplierChoiceDto(Guid Id, string Name)
    {
        public string DisplayName => Name;
    }
    private sealed record SupplierBalanceDto(Guid Id, string Name, string? Phone, decimal TotalPurchases, decimal TotalPaid, decimal Balance);
    private sealed record SupplierBalanceRow(Guid Id, string Name, decimal TotalPurchases, decimal TotalPaid, decimal Balance);
    private sealed record VehicleListDto(List<VehicleDto> Items, int Page, int PageSize, int TotalCount);
    private sealed record CustomerDto(Guid Id, string Name, string? Phone, string? Email, string? Address);
    private sealed record SupplierDto(Guid Id, string Name, string? Phone, string? Email, string? Address);
    private sealed record VehicleDto(Guid Id, string Make, string Model, int ModelYear, int Status)
    {
        public string DisplayName => $"{Make} {Model} ({ModelYear})";
    }
    private sealed record PurchaseDto(Guid Id, Guid SupplierId, Guid VehicleId, decimal Amount, string? Reference, int Status, DateTime CreatedAtUtc, DateTime? ReceivedAtUtc);
    private sealed record SaleDto(Guid Id, Guid? CustomerId, Guid VehicleId, decimal Amount, string? Notes, int Status, DateTime CreatedAtUtc, DateTime? ConfirmedAtUtc);
    private sealed record InvoiceDto(Guid Id, Guid SaleId, string Number, decimal TotalAmount, decimal PaidAmount, decimal Balance, int Status, DateTime IssuedAtUtc);
    private sealed record PurchaseRow(Guid Id, string VehicleName, decimal Amount, string StatusText, DateTime CreatedAtUtc);
    private sealed record SaleRow(Guid Id, string VehicleName, decimal Amount, string StatusText);
    private sealed record InvoiceRow(Guid Id, Guid SaleId, string Number, decimal TotalAmount, decimal PaidAmount, decimal Balance, string StatusText);
}
